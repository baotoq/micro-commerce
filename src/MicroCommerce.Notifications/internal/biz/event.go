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

// Retention is how long a Notification is kept (019 FR-011).
const Retention = 90 * 24 * time.Hour

// Kind says what a Notification is about. It is also the topic of the event behind it.
type Kind string

const (
	CheckoutPaymentDue   Kind = "checkout-payment-due"
	CheckoutPaid         Kind = "checkout-paid"
	CheckoutExpired      Kind = "checkout-expired"
	RefundCompleted      Kind = "refund-completed"
	CartFlashSaleStarted Kind = "cart-flash-sale-started"
	ProductRemoved       Kind = "product-removed"
)

// Rule is one row of the table in 019 FR-001.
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
	{Kind: CheckoutPaymentDue, Label: "A Checkout is about to expire", Email: true, Optional: true},
	{Kind: CheckoutPaid, Label: "A Checkout is paid", Email: true},
	{Kind: RefundCompleted, Label: "A Refund is complete", Email: true},
	{Kind: ProductRemoved, Label: "One of your Products is removed", Email: true},
	{Kind: CheckoutExpired},
	{Kind: CartFlashSaleStarted},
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
	// CheckoutID is set when it is about a Checkout.
	CheckoutID *uuid.UUID
	// RelevantUntil is when it is no longer worth telling; nil for never.
	RelevantUntil *time.Time
}

// ErrInvalidEvent means that an event will never be understood, however often it is delivered.
var ErrInvalidEvent = errors.New("invalid event")

type event struct {
	EventID      string    `json:"eventId"`
	AccountID    uuid.UUID `json:"accountId"`
	CheckoutID   uuid.UUID `json:"checkoutId"`
	Total        int64     `json:"total"`
	ExpiresAt    time.Time `json:"expiresAt"`
	Amount       int64     `json:"amount"`
	EndsAt       time.Time `json:"endsAt"`
	ProductNames []string  `json:"productNames"`
	ProductID    uuid.UUID `json:"productId"`
	ProductName  string    `json:"productName"`
}

// FromEvent writes the Notification for an event (contracts/events.md).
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

	d := Draft{AccountID: e.AccountID, EventID: e.EventID, Kind: kind}
	switch kind {
	case CheckoutPaymentDue, CheckoutPaid, CheckoutExpired, RefundCompleted:
		if e.CheckoutID == uuid.Nil {
			return missing("checkoutId")
		}
		d.CheckoutID = &e.CheckoutID
		d.Link = "/checkouts/" + e.CheckoutID.String()
	}

	switch kind {
	case CheckoutPaymentDue:
		if e.ExpiresAt.IsZero() {
			return missing("expiresAt")
		}
		d.RelevantUntil = &e.ExpiresAt
		d.Title = "Your Checkout expires soon"
		d.Text = fmt.Sprintf("Pay %s before the payment window closes, or its stock goes back on sale.", money(e.Total))
	case CheckoutPaid:
		d.Title = "Payment received"
		d.Text = fmt.Sprintf("Your Checkout of %s is paid. Thank you.", money(e.Total))
	case CheckoutExpired:
		d.Title = "Your Checkout expired"
		d.Text = "It wasn't paid in time, so its stock was released."
	case RefundCompleted:
		d.Title = "Refund complete"
		d.Text = fmt.Sprintf("%s was paid back to you.", money(e.Amount))
	case CartFlashSaleStarted:
		if e.EndsAt.IsZero() || len(e.ProductNames) == 0 {
			return missing("endsAt or productNames")
		}
		d.RelevantUntil = &e.EndsAt
		d.Link = "/cart"
		d.Title = "Flash Sale in your Cart"
		d.Text = products(e.ProductNames) + " at a lower price while the Flash Sale lasts."
	case ProductRemoved:
		if e.ProductID == uuid.Nil || e.ProductName == "" {
			return missing("productId or productName")
		}
		d.Link = "/merchant/products/" + e.ProductID.String()
		d.Title = "One of your Products was removed"
		d.Text = fmt.Sprintf("A Platform Operator removed “%s” from the Marketplace.", e.ProductName)
	default:
		return Draft{}, fmt.Errorf("%w: unknown kind", ErrInvalidEvent)
	}
	return d, nil
}

func products(names []string) string {
	switch n := len(names) - 1; n {
	case 0:
		return fmt.Sprintf("“%s” is", names[0])
	case 1:
		return fmt.Sprintf("“%s” and 1 more Product are", names[0])
	default:
		return fmt.Sprintf("“%s” and %d more Products are", names[0], n)
	}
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
