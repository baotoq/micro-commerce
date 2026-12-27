package main

import (
	"bufio"
	"encoding/json"
	"errors"
	"net/http"
	"net/url"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/google/uuid"
	"go.temporal.io/api/serviceerror"
	"go.temporal.io/sdk/client"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
)

const preferences = "/api/notifications/email-preferences"

func paid() map[string]any { return map[string]any{"checkoutId": uuid.New(), "total": 270000} }

func due() map[string]any {
	return map[string]any{"checkoutId": uuid.New(), "total": 270000, "expiresAt": time.Now().Add(5 * time.Minute)}
}

// 019 US1 #1, US2 #1 and SC-003
func TestAnEventDeliveredManyTimesGivesOneNotificationAndOneEmail(t *testing.T) {
	buyer, event := newAccount(t), paid()
	var deliveries sync.WaitGroup
	for range 5 {
		deliveries.Go(func() {
			if got := deliver(t, "checkout-paid", buyer, "e1", event); got != "SUCCESS" {
				t.Errorf("the sidecar was told %q", got)
			}
		})
	}
	deliveries.Wait()

	n := only(t, buyer.token(t))
	if n.Kind != "checkout-paid" || n.Title != "Payment received" || n.ReadAt != nil {
		t.Errorf("got %+v", n)
	}
	emailed(t, n.ID)
	got := inbox(t, buyer)
	if len(got) != 1 {
		t.Fatalf("got %d emails, want 1", len(got))
	}
	link := "http://localhost:5173" + n.Link
	if got[0].Subject != n.Title || got[0].MessageID != "notification-"+n.ID+"@micro-commerce" {
		t.Errorf("got the subject %q and the ID %q", got[0].Subject, got[0].MessageID)
	}
	for part, body := range map[string]string{"text": got[0].Text, "HTML": got[0].HTML} {
		if !strings.Contains(body, "270,000") || !strings.Contains(body, link) {
			t.Errorf("the %s part lacks the amount or the link: %s", part, body)
		}
	}
}

func TestAProductNameCannotChangeTheEmail(t *testing.T) {
	merchant := newAccount(t)

	deliver(t, "product-removed", merchant, "e1", map[string]any{"productId": uuid.New(), "productName": "<b>Mug</b>\r\nBcc: x@y.test"})

	emailed(t, only(t, merchant.token(t)).ID)
	got := inbox(t, merchant)
	if len(got) != 1 || len(got[0].Bcc) != 0 || !strings.Contains(got[0].HTML, "&lt;b&gt;Mug") {
		t.Errorf("got %+v", got)
	}
}

func TestAnEventOfAKindWithoutEmailIsNotEmailed(t *testing.T) {
	buyer := newAccount(t)

	deliver(t, "checkout-expired", buyer, "e1", paid())

	n := only(t, buyer.token(t))
	var missing *serviceerror.NotFound
	if _, err := temporal.DescribeWorkflow(t.Context(), "notification-email-"+n.ID, ""); !errors.As(err, &missing) {
		t.Errorf("an email was started, or: %v", err)
	}
}

// 019 FR-007
func TestOnlyAVerifiedAddressOfAnEnabledAccountIsEmailed(t *testing.T) {
	for name, change := range map[string]func(map[string]any){
		"not verified": func(user map[string]any) { user["emailVerified"] = false },
		"no address":   func(user map[string]any) { delete(user, "email") },
		"disabled":     func(user map[string]any) { user["enabled"] = false },
	} {
		t.Run(name, func(t *testing.T) { wantNoEmail(t, newAccount(t, change)) })
	}
	t.Run("unknown to Keycloak", func(t *testing.T) { wantNoEmail(t, account{id: uuid.New(), email: "nobody@micro-commerce.test"}) })
}

func wantNoEmail(t *testing.T, a account) {
	t.Helper()
	deliver(t, "checkout-paid", a, "e1", paid())
	var id uuid.UUID
	if err := db.QueryRow(t.Context(), `SELECT id FROM notifications.notifications WHERE account_id = $1`, a.id).Scan(&id); err != nil {
		t.Fatal(err)
	}
	emailed(t, id.String())
	if got := inbox(t, a); len(got) != 0 {
		t.Errorf("got %d emails", len(got))
	}
}

// 019 US3 #1
func TestAnEmailThatIsTurnedOffIsNotSentButTheNotificationAppears(t *testing.T) {
	buyer := newAccount(t)
	token := buyer.token(t)
	call(t, http.MethodPut, preferences+"/checkout-payment-due", token, `{"email":false}`).want(t, http.StatusOK)

	deliver(t, "checkout-payment-due", buyer, "e1", due())

	emailed(t, only(t, token).ID)
	if got := inbox(t, buyer); len(got) != 0 {
		t.Errorf("got %d emails", len(got))
	}
}

// 019 US2 #2 and FR-006. Temporal remembers the email while the service is away.
func TestAnEmailSurvivesAnOutageOfTheEmailServiceAndARestart(t *testing.T) {
	buyer := newAccount(t)
	token := buyer.token(t)
	before := smtp.refused.Load()
	smtp.shut.Store(true)
	defer smtp.shut.Store(false)

	deliver(t, "checkout-paid", buyer, "e1", paid())
	n := only(t, token)
	eventually(t, "the email service is tried", func() bool { return smtp.refused.Load() > before })
	if err := app.stop(); err != nil {
		t.Fatal(err)
	}
	restarted, err := startService(nil)
	if err != nil {
		t.Fatal(err)
	}
	app = restarted
	if err := app.untilHealthy(); err != nil {
		t.Fatal(err)
	}
	smtp.shut.Store(false)

	emailed(t, n.ID)
	if got := inbox(t, buyer); len(got) != 1 {
		t.Errorf("got %d emails, want 1", len(got))
	}
}

// 019 FR-009
func TestAReminderThatComesTooLateIsNotTold(t *testing.T) {
	buyer := newAccount(t)
	late := due()
	late["expiresAt"] = time.Now().Add(-time.Second)

	if got := deliver(t, "checkout-payment-due", buyer, "late", late); got != "SUCCESS" {
		t.Errorf("the sidecar was told %q", got)
	}
	reminder := due()
	deliver(t, "checkout-paid", buyer, "paid", map[string]any{"checkoutId": reminder["checkoutId"], "total": 1})
	deliver(t, "checkout-payment-due", buyer, "due", reminder)

	if n := only(t, buyer.token(t)); n.Kind != "checkout-paid" {
		t.Errorf("got %+v", n)
	}
}

func TestAnEventThatWillNeverWorkIsDropped(t *testing.T) {
	for _, body := range []string{"", "nonsense", `{}`, `{"data":{}}`} {
		if got := deliverRaw(t, "checkout-paid", body); got != "DROP" {
			t.Errorf("%q: the sidecar was told %q", body, got)
		}
	}
}

func TestTheSidecarSubscribesToEveryKind(t *testing.T) {
	r, _ := http.NewRequestWithContext(t.Context(), http.MethodGet, app.url+"/dapr/subscribe", nil)
	r.Header.Set("dapr-api-token", sidecarToken)
	type subscription struct{ PubSubName, Topic, Route string }
	var got []subscription
	if err := json.Unmarshal(do(t, r).want(t, http.StatusOK).body, &got); err != nil {
		t.Fatal(err)
	}
	if len(got) != len(biz.Rules) || got[0] != (subscription{"pubsub", "checkout-payment-due", "/dapr/events/checkout-payment-due"}) {
		t.Errorf("got %+v", got)
	}
}

func TestEveryOperationNeedsAValidToken(t *testing.T) {
	buyer := newAccount(t).token(t)
	// Both come from the real Keycloak, but aren't meant for this API.
	otherAudience := signIn(t, "micro-commerce", url.Values{"grant_type": {"client_credentials"}, "client_id": {"micro-commerce-notifications"}, "client_secret": {secret}})
	otherRealm := signIn(t, "master", url.Values{"grant_type": {"password"}, "client_id": {"admin-cli"}, "username": {"admin"}, "password": {secret}})
	forged := buyer[:strings.LastIndex(buyer, ".")+1] + "c2lnbmF0dXJl"
	for _, route := range []string{
		"GET /api/notifications", "GET /api/notifications/live", "POST /api/notifications/read", "POST /api/notifications/" + uuid.NewString() + "/read",
		"GET " + preferences, "PUT " + preferences + "/checkout-payment-due",
		// An Account's token isn't the sidecar's.
		"GET /dapr/subscribe", "POST /dapr/events/checkout-paid",
	} {
		t.Run(route, func(t *testing.T) {
			method, path, _ := strings.Cut(route, " ")
			tokens := []string{"", "nonsense", forged, otherAudience, otherRealm}
			if strings.HasPrefix(path, "/dapr") {
				tokens = append(tokens, buyer)
			}
			for _, token := range tokens {
				call(t, method, path, token, "").want(t, http.StatusUnauthorized)
			}
		})
	}
}

func TestTheListIsPagedAndCountsTheUnread(t *testing.T) {
	buyer := newAccount(t)
	token := buyer.token(t)
	if body := string(call(t, http.MethodGet, "/api/notifications", token, "").want(t, http.StatusOK).body); !strings.Contains(strings.ReplaceAll(body, " ", ""), `"items":[]`) {
		t.Errorf("an empty list isn't an array: %s", body)
	}
	for _, event := range []string{"e1", "e2", "e3"} {
		deliver(t, "checkout-expired", buyer, event, paid())
	}

	if got := list(t, token, "?page=2&pageSize=2"); got.TotalCount != 3 || got.UnreadCount != 3 || len(got.Items) != 1 || got.Page != 2 || got.PageSize != 2 {
		t.Errorf("got %+v", got)
	}
	if got := list(t, token, "?pageSize=1000"); got.PageSize != 100 {
		t.Errorf("a page of %d", got.PageSize)
	}
	for _, query := range []string{"page=0", "pageSize=x", "page=99999999999"} {
		call(t, http.MethodGet, "/api/notifications?"+query, token, "").want(t, http.StatusBadRequest)
	}
}

// 019 US1 #2 and #3, FR-004
func TestAnAccountMarksOnlyItsOwnAsRead(t *testing.T) {
	alice, bob := newAccount(t), newAccount(t)
	aliceToken, bobToken := alice.token(t), bob.token(t)
	for _, a := range []account{alice, bob} {
		deliver(t, "checkout-expired", a, "e1", paid())
	}
	path := "/api/notifications/" + only(t, aliceToken).ID + "/read"

	call(t, http.MethodPost, path, bobToken, "").want(t, http.StatusNotFound)
	call(t, http.MethodPost, "/api/notifications/x/read", aliceToken, "").want(t, http.StatusNotFound)
	call(t, http.MethodPost, "/api/notifications/read", bobToken, "").want(t, http.StatusOK)
	if only(t, aliceToken).ReadAt != nil || only(t, bobToken).ReadAt == nil {
		t.Error("Bob marks his own as read, and not Alice's")
	}
	call(t, http.MethodPost, path, aliceToken, "").want(t, http.StatusOK)
	if only(t, aliceToken).ReadAt == nil {
		t.Error("Alice's is still unread")
	}
}

// 019 US3 #2 and FR-010
func TestOnlyOptionalEmailsCanBeTurnedOff(t *testing.T) {
	token := newAccount(t).token(t)
	const off = `{"email":false}`
	call(t, http.MethodPut, preferences+"/checkout-paid", token, off).want(t, http.StatusUnprocessableEntity)
	call(t, http.MethodPut, preferences+"/checkout-expired", token, off).want(t, http.StatusNotFound)
	call(t, http.MethodPut, preferences+"/nonsense", token, off).want(t, http.StatusNotFound)
	call(t, http.MethodPut, preferences+"/checkout-payment-due", token, `{}`).want(t, http.StatusBadRequest)
	call(t, http.MethodPut, preferences+"/checkout-payment-due", token, off).want(t, http.StatusOK)

	var got struct {
		Preferences []struct {
			Kind, Label     string
			Email, Optional bool
		}
	}
	if err := json.Unmarshal(call(t, http.MethodGet, preferences, token, "").want(t, http.StatusOK).body, &got); err != nil {
		t.Fatal(err)
	}
	if len(got.Preferences) != 4 {
		t.Errorf("got %d kinds, want the 4 that are emailed", len(got.Preferences))
	}
	for _, p := range got.Preferences {
		if optional := p.Kind == "checkout-payment-due"; p.Optional != optional || p.Email == optional || p.Label == "" {
			t.Errorf("got %+v", p)
		}
	}
}

func TestATooLargeBodyIsRefused(t *testing.T) {
	body := `{"email":false,"x":"` + strings.Repeat("x", 1<<20) + `"}`
	call(t, http.MethodPut, preferences+"/checkout-payment-due", newAccount(t).token(t), body).want(t, http.StatusBadRequest)
}

// openStream returns a value each time the live stream says that something changed; the channel closes when it ends.
func openStream(t *testing.T, on *running, token string) <-chan struct{} {
	t.Helper()
	r, _ := http.NewRequestWithContext(t.Context(), http.MethodGet, on.url+"/api/notifications/live", nil)
	r.Header.Set("Authorization", "Bearer "+token)
	resp, err := http.DefaultClient.Do(r)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = resp.Body.Close() })
	if got := resp.Header.Get("Content-Type"); got != "text/event-stream" {
		t.Fatalf("got %d, %q", resp.StatusCode, got)
	}
	changes := make(chan struct{}, 100)
	go func() {
		defer close(changes)
		for scanner := bufio.NewScanner(resp.Body); scanner.Scan(); {
			var event struct{ Changed bool }
			data, ok := strings.CutPrefix(scanner.Text(), "data: ")
			if ok && json.Unmarshal([]byte(data), &event) == nil && event.Changed {
				changes <- struct{}{}
			}
		}
	}()
	return changes
}

// next waits for a change; false when the stream ended instead.
func next(t *testing.T, changes <-chan struct{}) bool {
	t.Helper()
	select {
	case _, open := <-changes:
		return open
	case <-time.After(5 * time.Second):
		t.Fatal("nothing arrived")
		return false
	}
}

// 019 SC-001
func TestTheStreamSaysWhenTheAccountsOwnNotificationsChange(t *testing.T) {
	alice, bob := newAccount(t), newAccount(t)
	changes := openStream(t, app, alice.token(t))
	next(t, changes) // At once, because something may have changed before.

	deliver(t, "checkout-expired", alice, "e1", paid())
	next(t, changes)
	deliver(t, "checkout-expired", bob, "e1", paid())
	select {
	case <-changes:
		t.Error("Alice heard of Bob's")
	case <-time.After(500 * time.Millisecond):
	}
}

func TestAStopEndsTheStreamsAndIsClean(t *testing.T) {
	token := newAccount(t).token(t)
	second, err := startService(nil)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = second.stop() })
	if err := second.untilHealthy(); err != nil {
		t.Fatal(err)
	}
	changes := openStream(t, second, token)
	next(t, changes)

	started := time.Now()
	if err := second.stop(); err != nil {
		t.Error(err)
	}
	if took := time.Since(started); took > 8*time.Second {
		t.Errorf("it took %s", took)
	}
	for next(t, changes) {
	}
}

func TestWithoutADatabaseTheServiceIsAliveButNotHealthy(t *testing.T) {
	if got := app.health("/health"); got != http.StatusOK {
		t.Errorf("with a database: got %d", got)
	}
	without, err := startService(func(c *conf.Bootstrap) { c.Data.DatabaseUrl = "postgresql://nobody@127.0.0.1:1/none" })
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = without.stop() })

	eventually(t, "it is alive", func() bool { return without.health("/alive") == http.StatusOK })
	if got := without.health("/health"); got != http.StatusServiceUnavailable {
		t.Errorf("without a database: got %d", got)
	}
}

// 019 FR-011
func TestTheDailyCleanupDeletesNotificationsAfter90Days(t *testing.T) {
	buyer := newAccount(t)
	for event, age := range map[string]int{"old": 91, "kept": 89} {
		deliver(t, "checkout-expired", buyer, event, paid())
		if _, err := db.Exec(t.Context(), `UPDATE notifications.notifications SET created_at = now() - make_interval(days => $3) WHERE account_id = $1 AND event_id = $2`,
			buyer.id, event, age); err != nil {
			t.Fatal(err)
		}
	}

	if err := temporal.ScheduleClient().GetHandle(t.Context(), "notifications-cleanup").Trigger(t.Context(), client.ScheduleTriggerOptions{}); err != nil {
		t.Fatal(err)
	}

	token := buyer.token(t)
	eventually(t, "the old one is deleted", func() bool { return list(t, token, "").TotalCount < 2 })
	var left string
	if err := db.QueryRow(t.Context(), `SELECT event_id FROM notifications.notifications WHERE account_id = $1`, buyer.id).Scan(&left); err != nil || left != "kept" {
		t.Errorf("left %q, %v", left, err)
	}
}
