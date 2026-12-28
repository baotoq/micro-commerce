package testkit

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"net"
	"net/http"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/go-kratos/kratos/v3"
)

// Patience is how long a test waits for something that happens by itself.
const Patience = 30 * time.Second

// limited fails a test that gets a stream where it expects an answer, instead of waiting for the end.
var limited = &http.Client{Timeout: 10 * time.Second}

// Response is an answer that was read to its end.
type Response struct {
	*http.Response
	Content []byte
}

// Do sends a request.
func Do(t *testing.T, r *http.Request) Response {
	t.Helper()
	resp, err := limited.Do(r)
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	body, err := io.ReadAll(resp.Body)
	if err != nil {
		t.Fatal(err)
	}
	return Response{resp, body}
}

// Call calls a service as the holder of a token; "" for nobody.
func Call(t *testing.T, method, url, token, body string) Response {
	t.Helper()
	r, err := http.NewRequestWithContext(t.Context(), method, url, strings.NewReader(body))
	if err != nil {
		t.Fatal(err)
	}
	if token != "" {
		r.Header.Set("Authorization", "Bearer "+token)
	}
	return Do(t, r)
}

// Want fails the test unless the answer has the status. Each error has to come with problem details.
func (r Response) Want(t *testing.T, status int) Response {
	t.Helper()
	if r.StatusCode != status {
		t.Fatalf("%s %s: got %d, want %d: %s", r.Request.Method, r.Request.URL.Path, r.StatusCode, status, r.Content)
	}
	if status >= http.StatusBadRequest && r.Header.Get("Content-Type") != "application/problem+json" {
		t.Errorf("an error without problem details: %q", r.Header.Get("Content-Type"))
	}
	return r
}

// Read reads the JSON of an answer.
func Read[T any](t *testing.T, r Response) (value T) {
	t.Helper()
	if err := json.Unmarshal(r.Content, &value); err != nil {
		t.Fatalf("%v: %s", err, r.Content)
	}
	return value
}

// Eventually waits until something is so.
func Eventually(t *testing.T, what string, done func() bool) {
	t.Helper()
	for deadline := time.Now().Add(Patience); time.Now().Before(deadline); time.Sleep(50 * time.Millisecond) {
		if done() {
			return
		}
	}
	t.Fatalf("%s: it didn't happen", what)
}

// FreePort returns a port that nobody uses now.
func FreePort(ctx context.Context) (string, error) {
	free, err := new(net.ListenConfig).Listen(ctx, "tcp", "127.0.0.1:0")
	if err != nil {
		return "", err
	}
	_, port, _ := net.SplitHostPort(free.Addr().String())
	return port, free.Close()
}

// Service is one running copy of the service under test.
type Service struct {
	URL string
	// Stop stops it once, however often it is called.
	Stop func() error
}

// Run starts the service that listens on a port of this machine.
func Run(app *kratos.App, cleanup func(), port string) *Service {
	ended := make(chan error, 1)
	go func() { ended <- app.Run() }()
	return &Service{URL: "http://127.0.0.1:" + port, Stop: sync.OnceValue(func() error {
		defer cleanup()
		if err := app.Stop(); err != nil {
			return err
		}
		return <-ended
	})}
}

// Status returns what the service answers to a path, or 0 while it doesn't.
func (s *Service) Status(path string) int {
	resp, err := limited.Get(s.URL + path)
	if err != nil {
		return 0
	}
	_ = resp.Body.Close()
	return resp.StatusCode
}

// UntilHealthy waits until the service can do its work.
func (s *Service) UntilHealthy() error {
	for deadline := time.Now().Add(Patience); time.Now().Before(deadline); time.Sleep(100 * time.Millisecond) {
		if s.Status("/health") == http.StatusOK {
			return nil
		}
	}
	return errors.New("the service didn't become healthy")
}
