// Package service turns requests into calls of the use cases, and their results into responses.
package service

import (
	"context"
	"encoding/json"
	"errors"
	"maps"
	nethttp "net/http"
	"strconv"
	"time"

	"github.com/go-kratos/kratos/v3/transport/http"
	"github.com/google/uuid"

	"github.com/baotoq/micro-commerce/chassis/signin"
	"github.com/baotoq/micro-commerce/chassis/web"
	"github.com/baotoq/micro-commerce/checkout/internal/biz"
)

const (
	// BuyerOperations and AdminOperations start the names of what each may do.
	BuyerOperations = "/checkout.Buyer/"
	AdminOperations = "/checkout.Admin/"

	defaultPageSize = 20
	maxPageSize     = 100
)

type address struct {
	Recipient string `json:"recipientName"`
	Phone     string `json:"phone"`
	Street    string `json:"street"`
	Ward      string `json:"ward"`
	Province  string `json:"province"`
}

type order struct {
	ID          uuid.UUID  `json:"id"`
	Status      biz.Status `json:"status"`
	PlacedAt    time.Time  `json:"placedAt"`
	ExpiresAt   time.Time  `json:"expiresAt"`
	PaidAt      *time.Time `json:"paidAt"`
	DeliveredAt *time.Time `json:"deliveredAt"`
	Address     address    `json:"deliveryAddress"`
	ItemsTotal  int64      `json:"itemsTotal"`
	ShippingFee int64      `json:"shippingFee"`
	Total       int64      `json:"total"`
	Lines       []biz.Line `json:"lines"`
}

func show(o biz.Order) order {
	return order{
		ID: o.ID, Status: o.Status, PlacedAt: o.PlacedAt, ExpiresAt: o.ExpiresAt, PaidAt: o.PaidAt, DeliveredAt: o.DeliveredAt,
		Address: address(o.Address), ItemsTotal: o.ItemsTotal, ShippingFee: o.ShippingFee, Total: o.Total, Lines: o.Lines,
	}
}

// placing is what a Buyer sends to place an Order.
type placing struct {
	Address       *address `json:"deliveryAddress"`
	ExpectedTotal int64    `json:"expectedTotal"`
}

type page struct {
	Items      []order `json:"items"`
	Page       int     `json:"page"`
	PageSize   int     `json:"pageSize"`
	TotalCount int     `json:"totalCount"`
}

// Orders serves Buyers their own Orders, and Admins all of them.
type Orders struct{ checkout *biz.Checkout }

// NewOrders takes the use cases.
func NewOrders(c *biz.Checkout) *Orders { return &Orders{checkout: c} }

// Register adds the calls below /api.
func (s *Orders) Register(r *http.Router) {
	r.POST("/orders", handle(BuyerOperations+"Place", nethttp.StatusCreated, s.place))
	r.GET("/orders", handle(BuyerOperations+"List", nethttp.StatusOK, s.listOwn))
	r.GET("/orders/{id}", handle(BuyerOperations+"Get", nethttp.StatusOK, s.getOwn))
	r.GET("/admin/orders", handle(AdminOperations+"List", nethttp.StatusOK, s.listAll))
	r.POST("/admin/orders/{id}/deliver", handle(AdminOperations+"Deliver", nethttp.StatusOK, s.deliver))
}

// handle runs a call behind the middleware that its name asks for. Kratos's own binding would write large numbers as text.
func handle[T any](operation string, status int, do func(ctx context.Context, r http.Context) (T, error)) http.HandlerFunc {
	return func(r http.Context) error {
		http.SetOperation(r, operation)
		result, err := r.Middleware(func(ctx context.Context, _ any) (any, error) { return do(ctx, r) })(r, nil)
		if err != nil {
			return problemOf(err)
		}
		return r.JSON(status, result)
	}
}

func (s *Orders) place(ctx context.Context, r http.Context) (order, error) {
	var body placing
	if err := json.NewDecoder(r.Request().Body).Decode(&body); err != nil {
		return order{}, &web.Problem{Status: nethttp.StatusBadRequest, Title: "The request body can't be read."}
	}
	wrong := map[string]string{}
	if body.ExpectedTotal <= 0 {
		wrong["expectedTotal"] = "expectedTotal must be above 0."
	}
	var to biz.Address
	if body.Address == nil {
		wrong["deliveryAddress"] = "deliveryAddress is required."
	} else {
		to = biz.Address(*body.Address).Trimmed()
		for part, what := range to.Wrong() {
			wrong["deliveryAddress."+part] = what
		}
	}
	if len(wrong) > 0 {
		return order{}, invalid(wrong)
	}
	placed, err := s.checkout.Place(ctx, signin.Of(ctx).Account, to, body.ExpectedTotal)
	if err != nil {
		return order{}, err
	}
	r.Response().Header().Set("Location", "/api/orders/"+placed.ID.String())
	return show(placed), nil
}

func (s *Orders) listOwn(ctx context.Context, r http.Context) (page, error) {
	return s.list(ctx, r, biz.Filter{Account: signin.Of(ctx).Account})
}

func (s *Orders) listAll(ctx context.Context, r http.Context) (page, error) {
	return s.list(ctx, r, biz.Filter{Status: biz.Status(r.Query().Get("status"))})
}

func (s *Orders) list(ctx context.Context, r http.Context, f biz.Filter) (page, error) {
	wrong := map[string]string{}
	if f.Status != "" && !biz.IsStatus(f.Status) {
		wrong["status"] = "status must be an Order status."
	}
	number := func(name string, otherwise int) int {
		text := r.Query().Get(name)
		if text == "" {
			return otherwise
		}
		n, err := strconv.ParseInt(text, 10, 32)
		if err != nil || n < 1 {
			wrong[name] = name + " must be 1 or more."
		}
		return int(n)
	}
	result := page{Page: number("page", 1), PageSize: min(number("pageSize", defaultPageSize), maxPageSize), Items: []order{}}
	if len(wrong) > 0 {
		return page{}, invalid(wrong)
	}
	found, total, err := s.checkout.Orders.List(ctx, f, result.Page, result.PageSize)
	if err != nil {
		return page{}, err
	}
	result.TotalCount = total
	for _, o := range found {
		result.Items = append(result.Items, show(o))
	}
	return result, nil
}

// getOwn doesn't tell another Account's Order from one that doesn't exist.
func (s *Orders) getOwn(ctx context.Context, r http.Context) (order, error) {
	id, err := idOf(r)
	if err != nil {
		return order{}, err
	}
	found, err := s.checkout.Orders.Get(ctx, id)
	if err == nil && found.AccountID != signin.Of(ctx).Account {
		err = biz.ErrNotFound
	}
	if err != nil {
		return order{}, err
	}
	return show(found), nil
}

func (s *Orders) deliver(ctx context.Context, r http.Context) (order, error) {
	id, err := idOf(r)
	if err != nil {
		return order{}, err
	}
	delivered, err := s.checkout.Deliver(ctx, id)
	if err != nil {
		return order{}, err
	}
	return show(delivered), nil
}

func idOf(r http.Context) (uuid.UUID, error) {
	id, err := uuid.Parse(r.Vars().Get("id"))
	if err != nil {
		return uuid.Nil, biz.ErrNotFound
	}
	return id, nil
}

func invalid(wrong map[string]string) error {
	errs := map[string][]string{}
	for field, what := range wrong {
		errs[field] = []string{what}
	}
	return &web.Problem{Status: nethttp.StatusBadRequest, Title: "One or more validation errors occurred.", More: map[string]any{"errors": errs}}
}

// problemOf tells the caller what the web app has to know. The types are what it tells conflicts apart by.
func problemOf(err error) error {
	conflict := func(kind, title string, more map[string]any) error {
		return &web.Problem{Status: nethttp.StatusConflict, Type: kind, Title: title, More: maps.Clone(more)}
	}
	var open *biz.OrderOpenError
	var notBuyable *biz.NotBuyableError
	switch {
	case errors.Is(err, biz.ErrNotFound):
		return &web.Problem{Status: nethttp.StatusNotFound, Title: "Not Found"}
	case errors.Is(err, biz.ErrCartEmpty):
		return conflict("cart-empty", "The Cart is empty.", nil)
	case errors.Is(err, biz.ErrTotalChanged):
		return conflict("order-total-changed", "The total changed. Review the Cart and try again.", nil)
	case errors.Is(err, biz.ErrNotPaid):
		return conflict("order-not-paid", "Only a Paid Order can be marked as Delivered.", nil)
	case errors.As(err, &open):
		more := map[string]any{}
		if open.ID != uuid.Nil {
			more["orderId"] = open.ID
		}
		return conflict("order-open", "This Account already has an Order awaiting payment.", more)
	case errors.As(err, &notBuyable):
		return conflict("cart-lines-not-buyable", "Some Cart lines can't be bought. Review the Cart and try again.", map[string]any{"lines": notBuyable.Lines})
	case errors.Is(err, biz.ErrUnavailable):
		return &web.Problem{Status: nethttp.StatusServiceUnavailable, Type: "order-unavailable", Title: "This can't be done right now. Try again in a moment."}
	default:
		return err
	}
}
