package server

import (
	"bufio"
	"context"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"github.com/google/uuid"
	"google.golang.org/protobuf/types/known/durationpb"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
	"github.com/baotoq/micro-commerce/notifications/internal/service"
)

var (
	alice = uuid.MustParse("6f0c4f3e-2b1a-4d6e-9a51-0c8e1d7b2a10")
	bob   = uuid.MustParse("0b9a3c1e-5d2f-4e8a-9c7b-1a2b3c4d5e6f")
	saved = uuid.MustParse("019b0000-0000-7000-8000-000000000001")
	now   = time.Date(2027, 1, 1, 10, 0, 0, 0, time.UTC)
)

const paid = `{"data":{"eventId":"e1","accountId":"6f0c4f3e-2b1a-4d6e-9a51-0c8e1d7b2a10","checkoutId":"0b9a3c1e-5d2f-4e8a-9c7b-1a2b3c4d5e6f","total":1}}`

// fakeStore knows one Notification, Alice's.
type fakeStore struct {
	err        error
	outdated   bool
	drafts     []biz.Draft
	page, size int
	read       []uuid.UUID
	allRead    []uuid.UUID
	off        map[biz.Kind]bool
}

func (f *fakeStore) Check(context.Context) error { return f.err }

func (f *fakeStore) Add(_ context.Context, d biz.Draft, _ time.Time) (uuid.UUID, bool, error) {
	if f.err != nil || f.outdated {
		return uuid.Nil, false, f.err
	}
	f.drafts = append(f.drafts, d)
	return saved, len(f.drafts) == 1, nil
}

func (f *fakeStore) List(_ context.Context, account uuid.UUID, page, size int) (biz.Page, error) {
	f.page, f.size = page, size
	if account != alice {
		return biz.Page{}, f.err
	}
	return biz.Page{Items: []biz.Notification{{ID: saved, Kind: biz.CheckoutPaid, Title: "Payment received", Link: "/checkouts/1", CreatedAt: now}}, Total: 1, Unread: 1}, f.err
}

func (f *fakeStore) MarkRead(_ context.Context, account, id uuid.UUID, _ time.Time) error {
	if account != alice || id != saved {
		return biz.ErrNotFound
	}
	f.read = append(f.read, id)
	return f.err
}

func (f *fakeStore) MarkAllRead(_ context.Context, account uuid.UUID, _ time.Time) error {
	f.allRead = append(f.allRead, account)
	return f.err
}

func (f *fakeStore) OptOuts(context.Context, uuid.UUID) (kinds []biz.Kind, err error) {
	for kind := range f.off {
		kinds = append(kinds, kind)
	}
	return kinds, f.err
}

func (f *fakeStore) SetEmail(_ context.Context, _ uuid.UUID, kind biz.Kind, on bool) error {
	if on {
		delete(f.off, kind)
	} else {
		f.off = map[biz.Kind]bool{kind: true}
	}
	return f.err
}

type fakeEmails struct {
	err     error
	started []uuid.UUID
}

func (f *fakeEmails) Start(_ context.Context, id uuid.UUID) error {
	f.started = append(f.started, id)
	return f.err
}

// fakeAuth takes the name of an Account as its token.
type fakeAuth struct{ expires time.Time }

func (f fakeAuth) Authenticate(_ context.Context, token string) (service.Identity, error) {
	switch token {
	case "alice":
		return service.Identity{Account: alice, Expires: f.expires}, nil
	case "bob":
		return service.Identity{Account: bob, Expires: f.expires}, nil
	case "unknown":
		return service.Identity{}, errors.New("the identity provider is away")
	default:
		return service.Identity{}, ErrUnauthenticated
	}
}

type api struct {
	http.Handler
	hub *biz.Hub
}

func newAPI() (*api, *fakeStore, *fakeEmails) { return newAPIUntil(time.Now().Add(time.Minute)) }

// newAPIUntil takes when the access tokens expire.
func newAPIUntil(expires time.Time) (*api, *fakeStore, *fakeEmails) {
	s, e := &fakeStore{}, &fakeEmails{}
	hub := biz.NewHub()
	uc := biz.NewNotificationUsecase(s, e, func() time.Time { return now })
	// The timeout is shorter than the streams below last.
	c := &conf.Server{Http: &conf.Server_HTTP{Addr: "127.0.0.1:0", Timeout: durationpb.New(150 * time.Millisecond)}, DaprApiToken: "sidecar"}
	server, err := NewHTTPServer(c, fakeAuth{expires: expires}, s, service.NewNotificationService(uc, hub), service.NewEventService(uc))
	if err != nil {
		panic(err)
	}
	return &api{Handler: server, hub: hub}, s, e
}

func call(a *api, method, path, token, body string) *httptest.ResponseRecorder {
	r := httptest.NewRequest(method, path, strings.NewReader(body))
	if token != "" {
		r.Header.Set("Authorization", "Bearer "+token)
	}
	return serve(a, r)
}

func deliver(a *api, kind, token, body string) *httptest.ResponseRecorder {
	r := httptest.NewRequest(http.MethodPost, "/dapr/events/"+kind, strings.NewReader(body))
	r.Header.Set("dapr-api-token", token)
	return serve(a, r)
}

func serve(a *api, r *http.Request) *httptest.ResponseRecorder {
	w := httptest.NewRecorder()
	a.ServeHTTP(w, r)
	return w
}

func wantStatus(t *testing.T, w *httptest.ResponseRecorder, status int) {
	t.Helper()
	if w.Code != status {
		t.Fatalf("got %d, want %d: %s", w.Code, status, w.Body)
	}
	if status >= 400 && w.Header().Get("Content-Type") != "application/problem+json" {
		t.Errorf("an error without problem details: %q", w.Header().Get("Content-Type"))
	}
}

func TestEveryOperationNeedsAValidToken(t *testing.T) {
	for _, route := range []string{
		"GET /api/notifications", "GET /api/notifications/live", "POST /api/notifications/read", "POST /api/notifications/" + saved.String() + "/read",
		"GET /api/notifications/email-preferences", "PUT /api/notifications/email-preferences/checkout-payment-due",
	} {
		t.Run(route, func(t *testing.T) {
			method, path, _ := strings.Cut(route, " ")
			a, _, _ := newAPI()
			wantStatus(t, call(a, method, path, "", ""), http.StatusUnauthorized)
			wantStatus(t, call(a, method, path, "forged", ""), http.StatusUnauthorized)
			wantStatus(t, call(a, method, path, "unknown", ""), http.StatusServiceUnavailable)
		})
	}
	for _, route := range []string{"GET /dapr/subscribe", "POST /dapr/events/checkout-paid"} {
		t.Run(route, func(t *testing.T) {
			method, path, _ := strings.Cut(route, " ")
			a, s, _ := newAPI()
			// An Account's token isn't the sidecar's.
			wantStatus(t, call(a, method, path, "alice", paid), http.StatusUnauthorized)
			if len(s.drafts) != 0 {
				t.Error("the event was taken")
			}
		})
	}
}

func TestTheListIsPagedAndCountsTheUnread(t *testing.T) {
	a, s, _ := newAPI()

	w := call(a, http.MethodGet, "/api/notifications?page=2&pageSize=1000", "alice", "")

	wantStatus(t, w, http.StatusOK)
	if s.page != 2 || s.size != 100 {
		t.Errorf("asked for page %d of %d", s.page, s.size)
	}
	var got struct {
		Items []struct {
			ID, Kind, Title, Text, Link, CreatedAt string
			ReadAt                                 *string
		}
		TotalCount, UnreadCount, Page, PageSize int
	}
	if err := json.Unmarshal(w.Body.Bytes(), &got); err != nil {
		t.Fatal(err)
	}
	if got.UnreadCount != 1 || got.TotalCount != 1 || len(got.Items) != 1 || got.Items[0].Title != "Payment received" || got.Items[0].ReadAt != nil || got.Items[0].CreatedAt != "2027-01-01T10:00:00Z" || got.PageSize != 100 {
		t.Errorf("got %+v", got)
	}

	if body := call(a, http.MethodGet, "/api/notifications", "bob", "").Body.String(); !strings.Contains(strings.ReplaceAll(body, " ", ""), `"items":[]`) {
		t.Errorf("an empty list isn't an array: %s", body)
	}
	for _, query := range []string{"page=0", "pageSize=x", "page=99999999999"} {
		wantStatus(t, call(a, http.MethodGet, "/api/notifications?"+query, "alice", ""), http.StatusBadRequest)
	}
}

func TestAnAccountMarksOnlyItsOwnAsRead(t *testing.T) {
	a, s, _ := newAPI()
	path := "/api/notifications/" + saved.String() + "/read"

	wantStatus(t, call(a, http.MethodPost, path, "bob", ""), http.StatusNotFound)
	wantStatus(t, call(a, http.MethodPost, "/api/notifications/x/read", "alice", ""), http.StatusNotFound)
	wantStatus(t, call(a, http.MethodPost, path, "alice", ""), http.StatusOK)
	wantStatus(t, call(a, http.MethodPost, "/api/notifications/read", "bob", ""), http.StatusOK)

	if len(s.read) != 1 || len(s.allRead) != 1 || s.allRead[0] != bob {
		t.Errorf("read %v, all read of %v", s.read, s.allRead)
	}
}

func TestOnlyOptionalEmailsCanBeTurnedOff(t *testing.T) {
	a, _, _ := newAPI()
	const path = "/api/notifications/email-preferences"
	off := `{"email":false}`

	wantStatus(t, call(a, http.MethodPut, path+"/checkout-paid", "alice", off), http.StatusUnprocessableEntity)
	wantStatus(t, call(a, http.MethodPut, path+"/checkout-expired", "alice", off), http.StatusNotFound)
	wantStatus(t, call(a, http.MethodPut, path+"/nonsense", "alice", off), http.StatusNotFound)
	wantStatus(t, call(a, http.MethodPut, path+"/checkout-payment-due", "alice", `{}`), http.StatusBadRequest)
	wantStatus(t, call(a, http.MethodPut, path+"/checkout-payment-due", "alice", off), http.StatusOK)

	var got struct {
		Preferences []struct {
			Kind            biz.Kind
			Label           string
			Email, Optional bool
		}
	}
	if err := json.Unmarshal(call(a, http.MethodGet, path, "alice", "").Body.Bytes(), &got); err != nil {
		t.Fatal(err)
	}
	for _, p := range got.Preferences {
		if p.Email == (p.Kind == biz.CheckoutPaymentDue) || p.Label == "" {
			t.Errorf("got %+v", p)
		}
	}
	if len(got.Preferences) != 4 {
		t.Errorf("got %d kinds, want the 4 that are emailed", len(got.Preferences))
	}
}

func TestTheSidecarSubscribesToEveryKind(t *testing.T) {
	a, _, _ := newAPI()
	r := httptest.NewRequest(http.MethodGet, "/dapr/subscribe", nil)
	r.Header.Set("dapr-api-token", "sidecar")

	type subscription struct{ PubSubName, Topic, Route string }
	var got []subscription
	if err := json.Unmarshal(serve(a, r).Body.Bytes(), &got); err != nil {
		t.Fatal(err)
	}
	if len(got) != len(biz.Rules) || got[0] != (subscription{"pubsub", "checkout-payment-due", "/dapr/events/checkout-payment-due"}) {
		t.Errorf("got %+v", got)
	}
}

func TestAnEventBecomesANotificationAndAnEmail(t *testing.T) {
	a, s, e := newAPI()

	wantStatus(t, deliver(a, "checkout-paid", "sidecar", paid), http.StatusOK)

	if len(s.drafts) != 1 || s.drafts[0].AccountID != alice {
		t.Errorf("saved %+v", s.drafts)
	}
	if len(e.started) != 1 || e.started[0] != saved {
		t.Errorf("emailed %v", e.started)
	}
}

func TestAnEventOfAKindWithoutEmailIsNotEmailed(t *testing.T) {
	a, s, e := newAPI()

	wantStatus(t, deliver(a, "checkout-expired", "sidecar", paid), http.StatusOK)

	if len(s.drafts) != 1 || len(e.started) != 0 {
		t.Errorf("saved %d, emailed %d", len(s.drafts), len(e.started))
	}
}

func TestAnOutdatedEventIsDoneWithoutAnEmail(t *testing.T) {
	a, s, e := newAPI()
	s.outdated = true

	wantStatus(t, deliver(a, "checkout-paid", "sidecar", paid), http.StatusOK)

	if len(e.started) != 0 {
		t.Error("it was emailed")
	}
}

// Dapr delivers it again after a 500. The second time it is saved already, but the email must still start.
func TestAFailureIsDeliveredAgain(t *testing.T) {
	a, s, e := newAPI()
	e.err = errors.New("Temporal is away")
	wantStatus(t, deliver(a, "checkout-paid", "sidecar", paid), http.StatusInternalServerError)
	e.err = nil
	wantStatus(t, deliver(a, "checkout-paid", "sidecar", paid), http.StatusOK)
	if len(e.started) != 2 {
		t.Errorf("the email was started %d times", len(e.started))
	}

	s.err = errors.New("the database is away")
	wantStatus(t, deliver(a, "checkout-paid", "sidecar", paid), http.StatusInternalServerError)
}

func TestAnEventThatWillNeverWorkIsDropped(t *testing.T) {
	for _, body := range []string{"", "nonsense", `{}`, `{"data":{}}`} {
		a, s, _ := newAPI()
		w := deliver(a, "checkout-paid", "sidecar", body)
		wantStatus(t, w, http.StatusOK)
		if !strings.Contains(w.Body.String(), "DROP") || len(s.drafts) != 0 {
			t.Errorf("%q: got %s", body, w.Body)
		}
	}
}

func TestHealthSaysWhetherItIsReady(t *testing.T) {
	a, s, _ := newAPI()
	if w := call(a, http.MethodGet, "/health", "", ""); w.Code != http.StatusOK {
		t.Errorf("got %d", w.Code)
	}
	s.err = errors.New("the database is away")
	if w := call(a, http.MethodGet, "/health", "", ""); w.Code != http.StatusServiceUnavailable {
		t.Errorf("without a database: got %d", w.Code)
	}
	if w := call(a, http.MethodGet, "/alive", "", ""); w.Code != http.StatusOK {
		t.Errorf("without a database it is still alive: got %d", w.Code)
	}
}

// openStream returns the data of a live stream as they arrive; the channel closes when the stream ends.
func openStream(t *testing.T, a *api, token string) <-chan string {
	t.Helper()
	server := httptest.NewServer(a)
	t.Cleanup(server.Close)
	r, _ := http.NewRequestWithContext(t.Context(), http.MethodGet, server.URL+"/api/notifications/live", nil)
	r.Header.Set("Authorization", "Bearer "+token)
	resp, err := server.Client().Do(r)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = resp.Body.Close() })
	if got := resp.Header.Get("Content-Type"); got != "text/event-stream" {
		t.Fatalf("got %q", got)
	}
	lines := make(chan string, 100)
	go func() {
		defer close(lines)
		for scanner := bufio.NewScanner(resp.Body); scanner.Scan(); {
			if data, ok := strings.CutPrefix(scanner.Text(), "data: "); ok {
				lines <- strings.ReplaceAll(data, " ", "")
			}
		}
		_, _ = io.Copy(io.Discard, resp.Body)
	}()
	return lines
}

func next(t *testing.T, lines <-chan string) (string, bool) {
	t.Helper()
	select {
	case line, open := <-lines:
		return line, open
	case <-time.After(5 * time.Second):
		t.Fatal("nothing arrived")
		return "", false
	}
}

func TestTheStreamSaysWhenTheAccountsOwnNotificationsChange(t *testing.T) {
	a, _, _ := newAPI()
	lines := openStream(t, a, "alice")
	if line, _ := next(t, lines); line != `{"changed":true}` {
		t.Fatalf("got %q", line)
	}

	a.hub.Changed(bob)
	select {
	case line := <-lines:
		t.Fatalf("Alice heard of Bob's: %q", line)
	case <-time.After(300 * time.Millisecond): // Also longer than the timeout of a request.
	}
	a.hub.Changed(alice)
	if line, _ := next(t, lines); line != `{"changed":true}` {
		t.Fatalf("got %q", line)
	}
}

func TestTheStreamEndsWithTheTokenAndWithTheService(t *testing.T) {
	a, _, _ := newAPIUntil(time.Now().Add(300 * time.Millisecond))
	lines := openStream(t, a, "alice")
	next(t, lines)
	if line, open := next(t, lines); open {
		t.Errorf("after the token expired: %q", line)
	}

	a, _, _ = newAPI()
	lines = openStream(t, a, "alice")
	next(t, lines)
	a.hub.Close()
	if line, open := next(t, lines); open {
		t.Errorf("after the service stopped: %q", line)
	}
}

func TestAFailureInsideStaysInside(t *testing.T) {
	a, s, _ := newAPI()
	s.err = errors.New("password=hunter2")
	w := call(a, http.MethodGet, "/api/notifications", "alice", "")
	wantStatus(t, w, http.StatusInternalServerError)
	if strings.Contains(w.Body.String(), "hunter2") {
		t.Errorf("got %s", w.Body)
	}
}

func TestATooLargeBodyIsRefused(t *testing.T) {
	a, _, _ := newAPI()
	body := `{"email":false,"x":"` + strings.Repeat("x", maxBody) + `"}`
	wantStatus(t, call(a, http.MethodPut, "/api/notifications/email-preferences/checkout-payment-due", "alice", body), http.StatusBadRequest)
}
