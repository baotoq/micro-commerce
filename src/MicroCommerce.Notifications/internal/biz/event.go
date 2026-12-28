// Package biz holds the rules: what an Account is told, when it is emailed, and for how long it is kept. It knows no
// database, transport or workflow engine.
package biz

import (
	"encoding/json"
	"errors"
	"fmt"
	"slices"
	"strconv"
	"strings"
	"time"

	"github.com/google/uuid"
)

// Retention is how long a Notification is kept.
const Retention = 90 * 24 * time.Hour

// Kind says what a Notification is about. It is also the topic of the event behind it.
type Kind string

const (
	OrderPaymentDue Kind = "order-payment-due"
	OrderPaid       Kind = "order-paid"
	OrderCancelled  Kind = "order-cancelled"
	RefundCompleted Kind = "refund-completed"
	OrderDelivered  Kind = "order-delivered"
)

// Rule is one row of the table in 044.
type Rule struct {
	Kind Kind
	// Label names the kind in the Account's email settings.
	Label string
	// Email is whether it is also sent by email.
	Email bool
	// Optional is whether the Account can turn those emails off.
	Optional bool
}

// Rules lists every kind, in the order the settings show them.
var Rules = []Rule{
	{Kind: OrderPaymentDue, Label: "An Order is about to be cancelled", Email: true, Optional: true},
	{Kind: OrderPaid, Label: "An Order is paid", Email: true},
	{Kind: RefundCompleted, Label: "A Refund is complete", Email: true},
	{Kind: OrderDelivered, Label: "An Order is delivered", Email: true, Optional: true},
	{Kind: OrderCancelled},
}

// RuleOf finds the rule of a kind; false when there is no such kind.
func RuleOf(kind Kind) (Rule, bool) {
	i := slices.IndexFunc(Rules, func(r Rule) bool { return r.Kind == kind })
	if i < 0 {
		return Rule{}, false
	}
	return Rules[i], true
}

// Draft is a Notification that isn't saved yet.
type Draft struct {
	AccountID uuid.UUID
	// EventID names what happened. An Account gets at most one Notification for each.
	EventID string
	Kind    Kind
	Title   string
	Text    string
	// Link is the page of the web app it leads to.
	Link string
	// OrderID is the Order it is about.
	OrderID *uuid.UUID
	// RelevantUntil is when it is no longer worth telling; nil for never.
	RelevantUntil *time.Time
}

// ErrInvalidEvent means that an event will never be understood, however often it is delivered.
var ErrInvalidEvent = errors.New("invalid event")

type event struct {
	EventID   string    `json:"eventId"`
	AccountID uuid.UUID `json:"accountId"`
	OrderID   uuid.UUID `json:"orderId"`
	Total     int64     `json:"total"`
	ExpiresAt time.Time `json:"expiresAt"`
	Amount    int64     `json:"amount"`
}

// FromEvent writes the Notification for an event.
func FromEvent(kind Kind, data []byte) (Draft, error) {
	var e event
	if err := json.Unmarshal(data, &e); err != nil {
		// The error could quote the data.
		return Draft{}, fmt.Errorf("%w: not the JSON of a %s event", ErrInvalidEvent, kind)
	}
	missing := func(field string) (Draft, error) {
		return Draft{}, fmt.Errorf("%w: %s without %s", ErrInvalidEvent, kind, field)
	}
	if e.EventID == "" {
		return missing("eventId")
	}
	if e.AccountID == uuid.Nil {
		return missing("accountId")
	}

	if e.OrderID == uuid.Nil {
		return missing("orderId")
	}

	d := Draft{AccountID: e.AccountID, EventID: e.EventID, Kind: kind, OrderID: &e.OrderID, Link: "/orders/" + e.OrderID.String()}
	switch kind {
	case OrderPaymentDue:
		if e.ExpiresAt.IsZero() {
			return missing("expiresAt")
		}
		d.RelevantUntil = &e.ExpiresAt
		d.Title = "Your Order will be cancelled soon"
		d.Text = fmt.Sprintf("Pay %s before the payment window closes, or its stock goes back on sale.", money(e.Total))
	case OrderPaid:
		d.Title = "Payment received"
		d.Text = fmt.Sprintf("Your Order of %s is paid. Thank you.", money(e.Total))
	case OrderCancelled:
		d.Title = "Your Order was cancelled"
		d.Text = "It wasn't paid in time, so its stock was released."
	case RefundCompleted:
		d.Title = "Refund complete"
		d.Text = fmt.Sprintf("%s was paid back to you.", money(e.Amount))
	case OrderDelivered:
		d.Title = "Your Order was delivered"
		d.Text = "It should be with you now."
	default:
		return Draft{}, fmt.Errorf("%w: unknown kind", ErrInvalidEvent)
	}
	return d, nil
}

// money writes an amount as the web app does: 120,000.
func money(amount int64) string {
	digits := strconv.FormatInt(amount, 10)
	var b strings.Builder
	for i, digit := range digits {
		if i > 0 && (len(digits)-i)%3 == 0 {
			b.WriteByte(',')
		}
		b.WriteRune(digit)
	}
	return b.String()
}
