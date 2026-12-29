package biz

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"time"

	"github.com/google/uuid"
)

// CartLine is what a Buyer wants of one Product.
type CartLine struct {
	ProductID uuid.UUID
	Quantity  int32
}

// Product is what Buyers see of one now.
type Product struct {
	Name  string
	Price int64
}

// Shortfall is a line that Inventory couldn't hold, and how many can still be bought.
type Shortfall struct {
	ProductID    uuid.UUID
	Availability int32
}

type (
	// Carts is what an Order needs of Cart (040).
	Carts interface {
		Lines(ctx context.Context, account uuid.UUID) ([]CartLine, error)
		// RemovePurchase takes what the Order bought out of the Cart. Repeating it changes nothing.
		RemovePurchase(ctx context.Context, o Order) error
	}

	// Catalog is what an Order needs of Catalog (038).
	Catalog interface {
		// Products leaves out those that Buyers can't see.
		Products(ctx context.Context, ids []uuid.UUID) (map[uuid.UUID]Product, error)
	}

	// Stock is what an Order needs of Inventory (041). Repeating a call changes nothing.
	Stock interface {
		// Reserve holds every line or none, and returns those that fell short.
		Reserve(ctx context.Context, o Order, until time.Time) ([]Shortfall, error)
		// Keep holds what was reserved for longer.
		Keep(ctx context.Context, order uuid.UUID, until time.Time) error
		Release(ctx context.Context, order uuid.UUID) error
		Consume(ctx context.Context, order uuid.UUID) error
	}

	// Payments is what an Order needs of Payment (043). Repeating a call changes nothing.
	Payments interface {
		// Open lets the Buyer pay until the payment window closes.
		Open(ctx context.Context, order, account uuid.UUID, amount int64, deadline time.Time) error
		// Close keeps the Order from being paid from now on, and returns nil. If it was paid already, it returns when.
		Close(ctx context.Context, order uuid.UUID) (*time.Time, error)
		// Refund returns the money of an Order that was paid, but can't be any more.
		Refund(ctx context.Context, order uuid.UUID) error
	}

	// Orders keeps the Orders. Each change of status happens once, whatever arrives at the same moment.
	Orders interface {
		// Add returns OrderOpenError when the Account has an Order that awaits payment.
		Add(ctx context.Context, o Order) error
		// Get returns ErrNotFound when there is none.
		Get(ctx context.Context, id uuid.UUID) (Order, error)
		List(ctx context.Context, f Filter, page, size int) ([]Order, int, error)
		// FindOpen returns uuid.Nil when none of the Account's Orders awaits payment.
		FindOpen(ctx context.Context, account uuid.UUID) (uuid.UUID, error)
		// Move changes the status if it is still from. It returns the status that the Order has then, and whether this call
		// changed it. ErrNotFound means that there is no such Order.
		Move(ctx context.Context, id uuid.UUID, from, to Status, at time.Time) (now Status, changed bool, err error)
	}

	// Sagas are the durable workflows that see an Order through.
	Sagas interface {
		// Start begins the payment window.
		Start(ctx context.Context, o Order) error
		// Abandon ends it, because the Order couldn't be saved. The workflow frees the stock.
		Abandon(ctx context.Context, order uuid.UUID) error
		// Paid says that the Order was saved as Paid.
		Paid(ctx context.Context, order uuid.UUID) error
		// Deliver marks the Order as Delivered and tells the Buyer. It returns once that is saved, or fails.
		Deliver(ctx context.Context, order uuid.UUID) error
	}
)

// Filter leaves out what doesn't match. A zero field matches everything.
type Filter struct {
	Account uuid.UUID
	Status  Status
}

// Reason is why a line of the Cart can't be bought.
type Reason string

const (
	// Unavailable is a Product that Buyers can't see now, or that no longer exists.
	Unavailable Reason = "Unavailable"
	// NotEnoughAvailable asks for more than there is.
	NotEnoughAvailable Reason = "NotEnoughAvailable"
	// TotalTooLarge would take the total past MaxAmount.
	TotalTooLarge Reason = "TotalTooLarge"
)

// Enum lists the values for openapi.yaml.
func (Reason) Enum() []any { return []any{Unavailable, NotEnoughAvailable, TotalTooLarge} }

// LineProblem is one line that keeps the Order from being placed.
type LineProblem struct {
	ProductID    uuid.UUID `json:"productId"`
	Reason       Reason    `json:"reason"`
	Availability *int32    `json:"availability"`
}

// NotBuyableError names each line that can't be bought.
type NotBuyableError struct{ Lines []LineProblem }

func (e *NotBuyableError) Error() string { return "some lines can't be bought" }

// OrderOpenError points to the Order that the Account has to pay first. The ID is uuid.Nil if that one has just ended.
type OrderOpenError struct{ ID uuid.UUID }

func (e *OrderOpenError) Error() string { return "the Account has an Order that awaits payment" }

var (
	ErrCartEmpty    = errors.New("the Cart is empty")
	ErrTotalChanged = errors.New("the total isn't the one that the Buyer confirmed")
	// ErrUnavailable means that a service that placing needs is away. Nothing changed.
	ErrUnavailable = errors.New("not possible right now")
	// ErrNotPaid means that only a Paid Order can be marked as Delivered.
	ErrNotPaid = errors.New("the Order isn't Paid")
)

// Terms are the same for every Order.
type Terms struct {
	PaymentWindow    time.Duration
	ReservationGrace time.Duration
	ShippingFee      int64
}

// Check refuses Terms that no Order could be placed with.
func (t Terms) Check() error {
	if t.PaymentWindow <= 0 || t.ReservationGrace < 0 || t.ShippingFee <= 0 || t.ShippingFee > MaxAmount {
		return errors.New("orders: payment_window and shipping_fee must be above 0, and reservation_grace 0 or more")
	}
	return nil
}

// Cleaning up must finish even when the Buyer has gone, but never hang.
const cleanupTimeout = 10 * time.Second

// Checkout places Orders and tells what became of them.
type Checkout struct {
	Carts    Carts
	Catalog  Catalog
	Stock    Stock
	Payments Payments
	Orders   Orders
	Sagas    Sagas
	Figures  *Figures
	Terms    Terms
	Now      func() time.Time
}

// Place turns the Account's Cart into an Order, all or nothing (042 FR-003). The order of the steps makes a crash between
// them safe: what was held is released by the workflow, or by its own deadline.
func (c *Checkout) Place(ctx context.Context, account uuid.UUID, address Address, expectedTotal int64) (Order, error) {
	// A friendly check first; the database settles races.
	switch open, err := c.Orders.FindOpen(ctx, account); {
	case err != nil:
		return Order{}, err
	case open != uuid.Nil:
		return Order{}, &OrderOpenError{ID: open}
	}

	order, err := c.draft(ctx, account, address)
	if err != nil {
		return Order{}, err
	}
	if order.Total != expectedTotal {
		return Order{}, ErrTotalChanged
	}
	if err := c.hold(ctx, order); err != nil {
		return Order{}, err
	}

	if err := c.Orders.Add(ctx, order); err != nil {
		c.cleanUp(ctx, "end the payment window", order.ID, c.Sagas.Abandon)
		var open *OrderOpenError
		if errors.As(err, &open) {
			open.ID, _ = c.Orders.FindOpen(ctx, account)
		}
		return Order{}, err
	}
	c.Figures.Reached(ctx, AwaitingPayment)
	slog.InfoContext(ctx, "Order placed", "order", order.ID, "account", account)

	// Now, so that the Buyer sees an empty Cart. If it doesn't work, the workflow does it later.
	if err := c.Carts.RemovePurchase(ctx, order); err != nil {
		slog.WarnContext(ctx, "The Cart is emptied later", "order", order.ID, "error", err)
	}
	return order, nil
}

// draft prices the Cart as it is now.
func (c *Checkout) draft(ctx context.Context, account uuid.UUID, address Address) (Order, error) {
	wanted, err := c.Carts.Lines(ctx, account)
	if err != nil {
		return Order{}, unavailable("read the Cart", err)
	}
	if len(wanted) == 0 {
		return Order{}, ErrCartEmpty
	}
	ids := make([]uuid.UUID, len(wanted))
	for i, w := range wanted {
		ids[i] = w.ProductID
	}
	products, err := c.Catalog.Products(ctx, ids)
	if err != nil {
		return Order{}, unavailable("read the prices", err)
	}

	lines, itemsTotal, problems := price(wanted, products, MaxAmount-c.Terms.ShippingFee)
	if len(problems) > 0 {
		return Order{}, &NotBuyableError{Lines: problems}
	}
	id, err := uuid.NewV7()
	if err != nil {
		return Order{}, err
	}
	// The database keeps microseconds.
	now := c.Now().UTC().Truncate(time.Microsecond)
	return Order{
		ID: id, AccountID: account, Status: AwaitingPayment, PlacedAt: now, ExpiresAt: now.Add(c.Terms.PaymentWindow), Address: address,
		ItemsTotal: itemsTotal, ShippingFee: c.Terms.ShippingFee, Total: itemsTotal + c.Terms.ShippingFee, Lines: lines,
	}, nil
}

// price adds up what the lines cost, or names those that can't be bought.
func price(wanted []CartLine, products map[uuid.UUID]Product, most int64) (lines []Line, total int64, problems []LineProblem) {
	for _, w := range wanted {
		product, found := products[w.ProductID]
		if !found {
			problems = append(problems, LineProblem{ProductID: w.ProductID, Reason: Unavailable})
			continue
		}
		// Compared by division, because the product of the two may not fit.
		if quantity := int64(w.Quantity); product.Price > (most-total)/quantity {
			problems = append(problems, LineProblem{ProductID: w.ProductID, Reason: TotalTooLarge})
			continue
		}
		total += product.Price * int64(w.Quantity)
		lines = append(lines, Line{ProductID: w.ProductID, Name: product.Name, UnitPrice: product.Price, Quantity: w.Quantity})
	}
	return lines, total, problems
}

// hold reserves the stock and starts the workflow that ends the payment window. Whatever fails, the stock comes back.
func (c *Checkout) hold(ctx context.Context, order Order) error {
	shortfalls, err := c.Stock.Reserve(ctx, order, order.ExpiresAt.Add(c.Terms.ReservationGrace))
	if err != nil {
		// It may have been held all the same.
		c.cleanUp(ctx, "release the stock", order.ID, c.Stock.Release)
		return unavailable("hold the stock", err)
	}
	if len(shortfalls) > 0 {
		problems := make([]LineProblem, len(shortfalls))
		for i, s := range shortfalls {
			problems[i] = LineProblem{ProductID: s.ProductID, Reason: NotEnoughAvailable, Availability: &s.Availability}
		}
		return &NotBuyableError{Lines: problems}
	}
	if err := c.Sagas.Start(ctx, order); err != nil {
		// It may have started all the same. Then it finds no Order, and there is nothing left to release.
		c.cleanUp(ctx, "release the stock", order.ID, c.Stock.Release)
		return unavailable("start the payment window", err)
	}
	return nil
}

func (c *Checkout) cleanUp(ctx context.Context, what string, order uuid.UUID, do func(context.Context, uuid.UUID) error) {
	ctx, cancel := context.WithTimeout(context.WithoutCancel(ctx), cleanupTimeout)
	defer cancel()
	if err := do(ctx, order); err != nil {
		slog.WarnContext(ctx, "Cleaning up failed; the stock comes back at its own deadline", "step", what, "order", order, "error", err)
	}
}

func unavailable(what string, err error) error {
	return fmt.Errorf("%w: %s: %w", ErrUnavailable, what, err)
}

// Paid takes the news that an Order's money arrived. It can come twice, and after the Order was cancelled: then the money
// goes back (042 FR-009).
func (c *Checkout) Paid(ctx context.Context, id uuid.UUID, at time.Time) error {
	paid, err := c.MarkPaid(ctx, id, at)
	if err != nil {
		return err
	}
	if paid {
		return c.Sagas.Paid(ctx, id)
	}
	slog.WarnContext(ctx, "The Order was paid but can't be any more, so its money goes back", "order", id)
	return c.Payments.Refund(ctx, id)
}

// MarkPaid returns false when the Order is Cancelled, or was never saved.
func (c *Checkout) MarkPaid(ctx context.Context, id uuid.UUID, at time.Time) (bool, error) {
	now, err := c.move(ctx, id, AwaitingPayment, Paid, at)
	if errors.Is(err, ErrNotFound) {
		return false, nil
	}
	return now == Paid || now == Delivered, err
}

// Cancel returns false when the Order was paid, so that its stock must not be released.
func (c *Checkout) Cancel(ctx context.Context, id uuid.UUID) (bool, error) {
	now, err := c.move(ctx, id, AwaitingPayment, Cancelled, c.Now())
	if errors.Is(err, ErrNotFound) {
		return true, nil
	}
	return now == Cancelled, err
}

// MarkDelivered returns ErrNotPaid when the Order isn't Paid. Repeating it changes nothing.
func (c *Checkout) MarkDelivered(ctx context.Context, id uuid.UUID) error {
	now, err := c.move(ctx, id, Paid, Delivered, c.Now())
	if err == nil && now != Delivered {
		return ErrNotPaid
	}
	return err
}

func (c *Checkout) move(ctx context.Context, id uuid.UUID, from, to Status, at time.Time) (Status, error) {
	now, changed, err := c.Orders.Move(ctx, id, from, to, at)
	if changed {
		c.Figures.Reached(ctx, to)
		slog.InfoContext(ctx, "The Order changed", "order", id, "status", to)
	}
	return now, err
}

// Deliver is an Admin saying that the Order reached the Buyer. It returns the Order as it is then.
func (c *Checkout) Deliver(ctx context.Context, id uuid.UUID) (Order, error) {
	order, err := c.Orders.Get(ctx, id)
	if err != nil || order.Status == Delivered {
		return order, err
	}
	if order.Status != Paid {
		return Order{}, ErrNotPaid
	}
	if err := c.Sagas.Deliver(ctx, id); err != nil {
		slog.WarnContext(ctx, "Marking the Order as Delivered takes longer, or couldn't be started", "order", id, "error", err)
	}
	if order, err = c.Orders.Get(ctx, id); err == nil && order.Status != Delivered {
		return Order{}, ErrUnavailable
	}
	return order, err
}
