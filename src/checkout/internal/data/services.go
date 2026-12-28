package data

import (
	"context"
	"errors"
	"fmt"
	"time"

	"github.com/go-kratos/kratos/contrib/otel/v3/tracing"
	kgrpc "github.com/go-kratos/kratos/v3/transport/grpc"
	"github.com/google/uuid"
	"google.golang.org/grpc"
	"google.golang.org/grpc/backoff"
	"google.golang.org/grpc/codes"
	"google.golang.org/grpc/status"
	"google.golang.org/protobuf/types/known/timestamppb"

	"github.com/baotoq/micro-commerce/checkout/internal/biz"
	"github.com/baotoq/micro-commerce/checkout/internal/conf"
	cart "github.com/baotoq/micro-commerce/checkout/internal/contracts/cart/v1"
	catalog "github.com/baotoq/micro-commerce/checkout/internal/contracts/catalog/v1"
	inventory "github.com/baotoq/micro-commerce/checkout/internal/contracts/inventory/v1"
	payment "github.com/baotoq/micro-commerce/checkout/internal/contracts/payment/v1"
)

// A Buyer waits for these calls. They take a few milliseconds when all is well.
const callTimeout = 3 * time.Second

// reconnect is how soon a service that was away is found again. gRPC's own pause grows to two minutes, during which every call
// fails although the service is back. That is longer than the saga waits for Payment (042 FR-005).
var reconnect = grpc.ConnectParams{
	Backoff:           backoff.Config{BaseDelay: 500 * time.Millisecond, Multiplier: 1.6, Jitter: 0.2, MaxDelay: 2 * time.Second},
	MinConnectTimeout: callTimeout,
}

// token proves to another service that a call comes from one of the shop's own.
type token string

func (t token) GetRequestMetadata(context.Context, ...string) (map[string]string, error) {
	return map[string]string{"authorization": "Bearer " + string(t)}, nil
}

// RequireTransportSecurity is false because the calls stay inside the cluster.
func (token) RequireTransportSecurity() bool { return false }

// Services are the connections to the shop's other services. They connect when they are first used, and again after a break.
type Services struct {
	Carts    Carts
	Catalog  Catalog
	Stock    Stock
	Payments Payments
	open     []*grpc.ClientConn
}

// Dial prepares the connections.
func Dial(ctx context.Context, c *conf.Data) (*Services, error) {
	s := &Services{}
	var errs []error
	dial := func(c *conf.Data_Service) *grpc.ClientConn {
		conn, err := kgrpc.NewClient(ctx,
			kgrpc.WithEndpoint(c.Address),
			kgrpc.WithTimeout(callTimeout),
			kgrpc.WithMiddleware(tracing.Client()),
			// None of them offers gRPC's own health check.
			kgrpc.WithHealthCheck(false),
			kgrpc.WithOptions(grpc.WithPerRPCCredentials(token(c.Token)), grpc.WithConnectParams(reconnect)))
		if err != nil {
			errs = append(errs, fmt.Errorf("connect to %s: %w", c.Address, err))
			return nil
		}
		s.open = append(s.open, conn)
		return conn
	}
	s.Carts = Carts{cart.NewCartServiceClient(dial(c.Cart))}
	s.Catalog = Catalog{catalog.NewCatalogServiceClient(dial(c.Catalog))}
	s.Stock = Stock{inventory.NewInventoryServiceClient(dial(c.Inventory))}
	s.Payments = Payments{payment.NewPaymentServiceClient(dial(c.Payment))}
	if err := errors.Join(errs...); err != nil {
		s.Close()
		return nil, err
	}
	return s, nil
}

// Close ends the connections.
func (s *Services) Close() {
	for _, conn := range s.open {
		_ = conn.Close()
	}
}

// Carts asks Cart (040).
type Carts struct{ client cart.CartServiceClient }

func (c Carts) Lines(ctx context.Context, account uuid.UUID) ([]biz.CartLine, error) {
	got, err := c.client.GetCart(ctx, &cart.GetCartRequest{AccountId: account.String()})
	if err != nil {
		return nil, fmt.Errorf("cart: %w", err)
	}
	lines := make([]biz.CartLine, len(got.Lines))
	for i, l := range got.Lines {
		id, err := uuid.Parse(l.ProductId)
		if err != nil || l.Quantity < 1 {
			return nil, fmt.Errorf("cart: the line %q × %d makes no sense", l.ProductId, l.Quantity)
		}
		lines[i] = biz.CartLine{ProductID: id, Quantity: l.Quantity}
	}
	return lines, nil
}

func (c Carts) RemovePurchase(ctx context.Context, o biz.Order) error {
	request := &cart.RemovePurchaseRequest{OrderId: o.ID.String(), AccountId: o.AccountID.String()}
	for _, l := range o.Lines {
		request.Lines = append(request.Lines, &cart.CartLine{ProductId: l.ProductID.String(), Quantity: l.Quantity})
	}
	if _, err := c.client.RemovePurchase(ctx, request); err != nil {
		return fmt.Errorf("cart: %w", err)
	}
	return nil
}

// Catalog asks Catalog (038).
type Catalog struct {
	client catalog.CatalogServiceClient
}

func (c Catalog) Products(ctx context.Context, ids []uuid.UUID) (map[uuid.UUID]biz.Product, error) {
	request := &catalog.GetProductsRequest{}
	for _, id := range ids {
		request.ProductIds = append(request.ProductIds, id.String())
	}
	got, err := c.client.GetProducts(ctx, request)
	if err != nil {
		return nil, fmt.Errorf("catalog: %w", err)
	}
	products := make(map[uuid.UUID]biz.Product, len(got.Products))
	for _, p := range got.Products {
		id, err := uuid.Parse(p.Id)
		if err != nil || p.Price < 1 {
			return nil, fmt.Errorf("catalog: the Product %q makes no sense", p.Id)
		}
		products[id] = biz.Product{Name: p.Name, Price: p.Price}
	}
	return products, nil
}

// Stock asks Inventory (041).
type Stock struct {
	client inventory.InventoryServiceClient
}

func (s Stock) Reserve(ctx context.Context, o biz.Order, until time.Time) ([]biz.Shortfall, error) {
	request := &inventory.ReserveRequest{OrderId: o.ID.String(), HoldUntil: timestamppb.New(until)}
	for _, l := range o.Lines {
		request.Lines = append(request.Lines, &inventory.ReserveLine{ProductId: l.ProductID.String(), Quantity: l.Quantity})
	}
	got, err := s.client.Reserve(ctx, request)
	if err != nil {
		return nil, fmt.Errorf("inventory: %w", err)
	}
	shortfalls := make([]biz.Shortfall, len(got.Shortfalls))
	for i, short := range got.Shortfalls {
		id, err := uuid.Parse(short.ProductId)
		if err != nil {
			return nil, fmt.Errorf("inventory: %w", err)
		}
		shortfalls[i] = biz.Shortfall{ProductID: id, Availability: short.Availability}
	}
	return shortfalls, nil
}

func (s Stock) Keep(ctx context.Context, order uuid.UUID, until time.Time) error {
	if _, err := s.client.Keep(ctx, &inventory.KeepRequest{OrderId: order.String(), HoldUntil: timestamppb.New(until)}); err != nil {
		return fmt.Errorf("inventory: %w", err)
	}
	return nil
}

func (s Stock) Release(ctx context.Context, order uuid.UUID) error {
	if _, err := s.client.Release(ctx, &inventory.ReleaseRequest{OrderId: order.String()}); err != nil {
		return fmt.Errorf("inventory: %w", err)
	}
	return nil
}

func (s Stock) Consume(ctx context.Context, order uuid.UUID) error {
	if _, err := s.client.Consume(ctx, &inventory.ConsumeRequest{OrderId: order.String()}); err != nil {
		return fmt.Errorf("inventory: %w", err)
	}
	return nil
}

// Payments asks Payment (043).
type Payments struct{ client payment.PaymentServiceClient }

func (p Payments) Open(ctx context.Context, order, account uuid.UUID, amount int64, deadline time.Time) error {
	_, err := p.client.OpenPayment(ctx, &payment.OpenPaymentRequest{
		OrderId: order.String(), AccountId: account.String(), Amount: amount, Deadline: timestamppb.New(deadline),
	})
	if err != nil {
		return fmt.Errorf("payment: %w", err)
	}
	return nil
}

func (p Payments) Close(ctx context.Context, order uuid.UUID) (*time.Time, error) {
	closed, err := p.client.ClosePayment(ctx, &payment.ClosePaymentRequest{OrderId: order.String()})
	if status.Code(err) == codes.NotFound {
		// Payment was away until now, so nobody could pay.
		return nil, nil
	}
	if err != nil {
		return nil, fmt.Errorf("payment: %w", err)
	}
	if closed.PaidAt == nil {
		return nil, nil
	}
	at := closed.PaidAt.AsTime()
	return &at, nil
}

func (p Payments) Refund(ctx context.Context, order uuid.UUID) error {
	if _, err := p.client.RefundPayment(ctx, &payment.RefundPaymentRequest{OrderId: order.String()}); err != nil {
		return fmt.Errorf("payment: %w", err)
	}
	return nil
}
