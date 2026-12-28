package biz

import (
	"errors"
	"strings"
	"testing"
	"time"
)

const (
	account = "6f0c4f3e-2b1a-4d6e-9a51-0c8e1d7b2a10"
	order   = "0b9a3c1e-5d2f-4e8a-9c7b-1a2b3c4d5e6f"
	head    = `"eventId":"e1","accountId":"` + account + `"`
)

func TestFromEventWritesWhatTheAccountIsTold(t *testing.T) {
	tests := []struct {
		kind              Kind
		data              string
		title, text, link string
		relevantUntil     string
	}{
		{OrderPaymentDue, `"orderId":"` + order + `","total":270000,"expiresAt":"2027-01-01T10:15:00Z"`,
			"Your Order will be cancelled soon", "Pay 270,000 before the payment window closes, or its stock goes back on sale.", "/orders/" + order, "2027-01-01T10:15:00Z"},
		{OrderPaid, `"orderId":"` + order + `","total":1234567`,
			"Payment received", "Your Order of 1,234,567 is paid. Thank you.", "/orders/" + order, ""},
		{OrderCancelled, `"orderId":"` + order + `"`,
			"Your Order was cancelled", "It wasn't paid in time, so its stock was released.", "/orders/" + order, ""},
		{RefundCompleted, `"orderId":"` + order + `","amount":999`,
			"Refund complete", "999 was paid back to you.", "/orders/" + order, ""},
		{OrderDelivered, `"orderId":"` + order + `"`,
			"Your Order was delivered", "It should be with you now.", "/orders/" + order, ""},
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
		"not JSON":            {OrderPaid, `secret`},
		"no event ID":         {OrderPaid, `{"accountId":"` + account + `","orderId":"` + order + `"}`},
		"no Account":          {OrderPaid, `{"eventId":"e1","orderId":"` + order + `"}`},
		"no Order":            {OrderPaid, `{` + head + `}`},
		"no deadline":         {OrderPaymentDue, `{` + head + `,"orderId":"` + order + `"}`},
		"a kind nobody knows": {"order-shipped", `{` + head + `,"orderId":"` + order + `"}`},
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

// Only what the table allows can be turned off, and only what is emailed.
func TestOnlyTheReminderAndTheDeliveryAreOptional(t *testing.T) {
	for _, r := range Rules {
		if r.Optional != (r.Kind == OrderPaymentDue || r.Kind == OrderDelivered) {
			t.Errorf("%s: optional is %v", r.Kind, r.Optional)
		}
		if r.Email != (r.Label != "") {
			t.Errorf("%s: only kinds that are emailed appear in the settings, and those need a label", r.Kind)
		}
	}
}
