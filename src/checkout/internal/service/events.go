package service

import (
	"context"
	"encoding/json"
	"log/slog"
	nethttp "net/http"
	"time"

	"github.com/go-kratos/kratos/v3/transport/http"
	"github.com/google/uuid"

	"github.com/baotoq/micro-commerce/checkout/internal/biz"
)

const paymentSucceeded = "payment-succeeded"

// Events takes Payment's news from the Dapr sidecar. Dapr sets the shape of these calls.
type Events struct {
	checkout *biz.Checkout
	pubSub   string
}

// NewEvents takes the use cases and the name of the Dapr component.
func NewEvents(c *biz.Checkout, pubSub string) *Events { return &Events{checkout: c, pubSub: pubSub} }

// Register adds the calls below /dapr.
func (e *Events) Register(r *http.Router) {
	r.GET("/subscribe", handle("/dapr/Subscribe", nethttp.StatusOK, e.subscribe))
	r.POST("/events/"+paymentSucceeded, handle("/dapr/PaymentSucceeded", nethttp.StatusOK, e.paymentSucceeded))
}

type subscription struct {
	PubSub string `json:"pubsubname"`
	Topic  string `json:"topic"`
	Route  string `json:"route"`
}

func (e *Events) subscribe(context.Context, http.Context) ([]subscription, error) {
	return []subscription{{PubSub: e.pubSub, Topic: paymentSucceeded, Route: "/dapr/events/" + paymentSucceeded}}, nil
}

type verdict struct {
	Status string `json:"status"`
}

// paymentSucceeded answers with what Dapr should do with the event. After an error it delivers the event again.
func (e *Events) paymentSucceeded(ctx context.Context, r http.Context) (verdict, error) {
	var envelope struct {
		Data struct {
			OrderID uuid.UUID `json:"orderId"`
			PaidAt  time.Time `json:"paidAt"`
		} `json:"data"`
	}
	err := json.NewDecoder(r.Request().Body).Decode(&envelope)
	if err != nil || envelope.Data.OrderID == uuid.Nil || envelope.Data.PaidAt.IsZero() {
		// It would fail the same way every time.
		slog.ErrorContext(ctx, "Event dropped", "topic", paymentSucceeded, "error", err)
		return verdict{Status: "DROP"}, nil
	}
	if err := e.checkout.Paid(ctx, envelope.Data.OrderID, envelope.Data.PaidAt); err != nil {
		return verdict{}, err
	}
	return verdict{Status: "SUCCESS"}, nil
}
