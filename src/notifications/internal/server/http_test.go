package server

import (
	"context"
	"errors"
	"io"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"github.com/google/uuid"
	"google.golang.org/protobuf/types/known/durationpb"

	"github.com/baotoq/micro-commerce/chassis/signin"
	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
	"github.com/baotoq/micro-commerce/notifications/internal/service"
)

// What the API does when all is well is tested on the whole service, in cmd/server. Here are the faults that can't be
// caused there.

const requestTimeout = 150 * time.Millisecond

var (
	alice = uuid.MustParse("6f0c4f3e-2b1a-4d6e-9a51-0c8e1d7b2a10")
	saved = uuid.MustParse("019b0000-0000-7000-8000-000000000001")
)

type fakeStore struct {
	biz.NotificationRepo
	err   error
	added int
}

func (f *fakeStore) Check(context.Context) error { return f.err }

func (f *fakeStore) Add(context.Context, biz.Draft, time.Time) (uuid.UUID, bool, error) {
	if f.err != nil {
		return uuid.Nil, false, f.err
	}
	f.added++
	return saved, f.added == 1, nil
}

func (f *fakeStore) List(context.Context, uuid.UUID, int, int) (biz.Page, error) {
	return biz.Page{}, f.err
}

type fakeEmails struct {
	err     error
	started []uuid.UUID
}

func (f *fakeEmails) Start(_ context.Context, id uuid.UUID) error {
	f.started = append(f.started, id)
	return f.err
}

// fakeAuth lets everyone in as Alice, or nobody when the identity provider is away.
type fakeAuth struct {
	expires time.Time
	err     error
}

func (f fakeAuth) Authenticate(context.Context, string) (signin.Identity, error) {
	return signin.Identity{Account: alice, Expires: f.expires}, f.err
}

func newAPI(t *testing.T, auth fakeAuth) (http.Handler, *fakeStore, *fakeEmails) {
	t.Helper()
	s, e := &fakeStore{}, &fakeEmails{}
	uc := biz.NewNotificationUsecase(s, e, time.Now)
	c := &conf.Server{Http: &conf.Server_HTTP{Addr: "127.0.0.1:0", Timeout: durationpb.New(requestTimeout)}, DaprApiToken: "sidecar"}
	server, err := NewHTTPServer(c, auth, s, service.NewNotificationService(uc, biz.NewHub()), service.NewEventService(uc))
	if err != nil {
		t.Fatal(err)
	}
	return server, s, e
}

func wantProblem(t *testing.T, api http.Handler, r *http.Request, status int) {
	t.Helper()
	w := httptest.NewRecorder()
	api.ServeHTTP(w, r)
	if w.Code != status || w.Header().Get("Content-Type") != "application/problem+json" {
		t.Errorf("got %d, %q", w.Code, w.Header().Get("Content-Type"))
	}
	if strings.Contains(w.Body.String(), "hunter2") {
		t.Errorf("it tells what went wrong inside: %s", w.Body)
	}
}

func listRequest() *http.Request {
	r := httptest.NewRequest(http.MethodGet, "/api/notifications", nil)
	r.Header.Set("Authorization", "Bearer token")
	return r
}

func TestAFailureInsideStaysInside(t *testing.T) {
	api, s, _ := newAPI(t, fakeAuth{expires: time.Now().Add(time.Minute)})
	s.err = errors.New("password=hunter2")
	wantProblem(t, api, listRequest(), http.StatusInternalServerError)

	api, _, _ = newAPI(t, fakeAuth{err: errors.New("the identity provider is away, password=hunter2")})
	wantProblem(t, api, listRequest(), http.StatusServiceUnavailable)
}

// Dapr delivers an event again after a 500. The second time it is saved already, but the email must still start.
func TestAFailureIsDeliveredAgain(t *testing.T) {
	api, s, e := newAPI(t, fakeAuth{})
	event := func() *http.Request {
		r := httptest.NewRequest(http.MethodPost, "/dapr/events/order-paid",
			strings.NewReader(`{"data":{"eventId":"e1","accountId":"`+alice.String()+`","orderId":"`+saved.String()+`","total":1}}`))
		r.Header.Set("dapr-api-token", "sidecar")
		return r
	}

	e.err = errors.New("Temporal is away")
	wantProblem(t, api, event(), http.StatusInternalServerError)
	e.err = nil
	w := httptest.NewRecorder()
	if api.ServeHTTP(w, event()); w.Code != http.StatusOK || len(e.started) != 2 {
		t.Errorf("got %d, the email was started %d times", w.Code, len(e.started))
	}

	s.err = errors.New("the database is away")
	wantProblem(t, api, event(), http.StatusInternalServerError)
}

func TestAStreamOutlastsTheRequestTimeoutAndEndsWithTheToken(t *testing.T) {
	const left = 2 * requestTimeout
	api, _, _ := newAPI(t, fakeAuth{expires: time.Now().Add(left)})
	server := httptest.NewServer(api)
	t.Cleanup(server.Close)
	r, _ := http.NewRequestWithContext(t.Context(), http.MethodGet, server.URL+"/api/notifications/live", nil)
	r.Header.Set("Authorization", "Bearer token")

	started := time.Now()
	resp, err := server.Client().Do(r)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	if _, err := io.Copy(io.Discard, resp.Body); err != nil {
		t.Error(err)
	}
	if took := time.Since(started); took <= requestTimeout || took > 5*time.Second {
		t.Errorf("it ended after %s", took)
	}
}
