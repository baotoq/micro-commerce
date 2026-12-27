package biz

import (
	"errors"
	"strings"
	"testing"
	"time"
)

const (
	account  = "6f0c4f3e-2b1a-4d6e-9a51-0c8e1d7b2a10"
	checkout = "0b9a3c1e-5d2f-4e8a-9c7b-1a2b3c4d5e6f"
	head     = `"eventId":"e1","accountId":"` + account + `"`
)

func TestFromEventWritesWhatTheAccountIsTold(t *testing.T) {
	tests := []struct {
		kind              Kind
		data              string
		title, text, link string
		relevantUntil     string
	}{
		{CheckoutPaymentDue, `"checkoutId":"` + checkout + `","total":270000,"expiresAt":"2027-01-01T10:15:00Z"`,
			"Your Checkout expires soon", "Pay 270,000 before the payment window closes, or its stock goes back on sale.", "/checkouts/" + checkout, "2027-01-01T10:15:00Z"},
		{CheckoutPaid, `"checkoutId":"` + checkout + `","total":1234567`,
			"Payment received", "Your Checkout of 1,234,567 is paid. Thank you.", "/checkouts/" + checkout, ""},
		{CheckoutExpired, `"checkoutId":"` + checkout + `"`,
			"Your Checkout expired", "It wasn't paid in time, so its stock was released.", "/checkouts/" + checkout, ""},
		{RefundCompleted, `"checkoutId":"` + checkout + `","amount":999`,
			"Refund complete", "999 was paid back to you.", "/checkouts/" + checkout, ""},
		{CartFlashSaleStarted, `"endsAt":"2027-01-01T12:00:00Z","productNames":["Mug"]`,
			"Flash Sale in your Cart", "“Mug” is at a lower price while the Flash Sale lasts.", "/cart", "2027-01-01T12:00:00Z"},
		{CartFlashSaleStarted, `"endsAt":"2027-01-01T12:00:00Z","productNames":["Mug","Bowl"]`,
			"Flash Sale in your Cart", "“Mug” and 1 more Product are at a lower price while the Flash Sale lasts.", "/cart", "2027-01-01T12:00:00Z"},
		{CartFlashSaleStarted, `"endsAt":"2027-01-01T12:00:00Z","productNames":["Mug","Bowl","Cup"]`,
			"Flash Sale in your Cart", "“Mug” and 2 more Products are at a lower price while the Flash Sale lasts.", "/cart", "2027-01-01T12:00:00Z"},
		{ProductRemoved, `"productId":"` + checkout + `","productName":"Knife"`,
			"One of your Products was removed", "A Platform Operator removed “Knife” from the Marketplace.", "/merchant/products/" + checkout, ""},
	}
	for _, tt := range tests {
		t.Run(string(tt.kind), func(t *testing.T) {
			d, err := FromEvent(tt.kind, []byte("{"+head+","+tt.data+"}"))
			if err != nil {
				t.Fatal(err)
			}
			if d.Title != tt.title || d.Text != tt.text || d.Link != tt.link {
				t.Errorf("got %q, %q, %q", d.Title, d.Text, d.Link)
			}
			if d.AccountID.String() != account || d.EventID != "e1" || d.Kind != tt.kind {
				t.Errorf("got account %s, event %q, kind %q", d.AccountID, d.EventID, d.Kind)
			}
			until := ""
			if d.RelevantUntil != nil {
				until = d.RelevantUntil.Format(time.RFC3339)
			}
			if until != tt.relevantUntil {
				t.Errorf("relevant until %q, want %q", until, tt.relevantUntil)
			}
		})
	}
}

func TestFromEventRefusesWhatItCannotUnderstand(t *testing.T) {
	for name, tt := range map[string]struct {
		kind Kind
		data string
	}{
		"not JSON":            {CheckoutPaid, `secret`},
		"no event ID":         {CheckoutPaid, `{"accountId":"` + account + `","checkoutId":"` + checkout + `"}`},
		"no Account":          {CheckoutPaid, `{"eventId":"e1","checkoutId":"` + checkout + `"}`},
		"no Checkout":         {CheckoutPaid, `{` + head + `}`},
		"no deadline":         {CheckoutPaymentDue, `{` + head + `,"checkoutId":"` + checkout + `"}`},
		"no Product names":    {CartFlashSaleStarted, `{` + head + `,"endsAt":"2027-01-01T12:00:00Z"}`},
		"no Product":          {ProductRemoved, `{` + head + `}`},
		"a kind nobody knows": {"order-shipped", `{` + head + `}`},
	} {
		t.Run(name, func(t *testing.T) {
			_, err := FromEvent(tt.kind, []byte(tt.data))
			if !errors.Is(err, ErrInvalidEvent) {
				t.Fatalf("got %v", err)
			}
			if strings.Contains(err.Error(), "secret") {
				t.Errorf("the error quotes the event: %v", err)
			}
		})
	}
}

// 019 FR-001: only what the table allows can be turned off, and only what is emailed.
func TestOnlyThePaymentReminderIsOptional(t *testing.T) {
	for _, r := range Rules {
		if r.Optional != (r.Kind == CheckoutPaymentDue) {
			t.Errorf("%s: optional is %v", r.Kind, r.Optional)
		}
		if r.Email != (r.Label != "") {
			t.Errorf("%s: only kinds that are emailed appear in the settings, and those need a label", r.Kind)
		}
	}
}
