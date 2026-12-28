package biz

import (
	"context"
	"time"

	"github.com/google/uuid"
)

// Event is what other services are told about an Account's Order (042 FR-008). Its ID follows from what happened, so one
// that is sent twice carries the same. It has no address. Fields may be added; none may change its meaning or go.
type Event struct {
	ID        string     `json:"eventId"`
	AccountID uuid.UUID  `json:"accountId"`
	OrderID   uuid.UUID  `json:"orderId"`
	Total     int64      `json:"total,omitempty"`
	ExpiresAt *time.Time `json:"expiresAt,omitempty"`
	PaidAt    *time.Time `json:"paidAt,omitempty"`
}

// Topic is what an Event is about.
type Topic string

const (
	// OrderPaymentDue comes shortly before the payment window closes.
	OrderPaymentDue Topic = "order-payment-due"
	OrderPaid       Topic = "order-paid"
	OrderCancelled  Topic = "order-cancelled"
	OrderDelivered  Topic = "order-delivered"
)

// Publisher hands an Event to the message broker.
type Publisher interface {
	Publish(ctx context.Context, topic Topic, e Event) error
}

// Announce returns false when the news isn't true of the Order.
func (o Order) Announce(topic Topic) (Event, bool) {
	event := Event{ID: string(topic) + ":" + o.ID.String(), AccountID: o.AccountID, OrderID: o.ID}
	switch topic {
	case OrderPaymentDue:
		event.Total, event.ExpiresAt = o.Total, &o.ExpiresAt
		return event, o.Status == AwaitingPayment
	case OrderPaid:
		event.Total, event.PaidAt = o.Total, o.PaidAt
		return event, o.PaidAt != nil
	case OrderCancelled:
		return event, o.Status == Cancelled
	case OrderDelivered:
		return event, o.Status == Delivered
	default:
		return Event{}, false
	}
}
