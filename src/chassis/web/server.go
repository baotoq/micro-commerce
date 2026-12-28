// Package web is the HTTP server that the shop's Go services share.
package web

import (
	"context"
	"crypto/subtle"
	"io"
	"log/slog"
	nethttp "net/http"
	"slices"
	"time"

	"github.com/go-kratos/kratos/contrib/otel/v3/metrics"
	"github.com/go-kratos/kratos/contrib/otel/v3/tracing"
	"github.com/go-kratos/kratos/v3/middleware/logging"
	"github.com/go-kratos/kratos/v3/middleware/recovery"
	"github.com/go-kratos/kratos/v3/middleware/selector"
	"github.com/go-kratos/kratos/v3/transport/http"
	"go.opentelemetry.io/otel"
)

const maxBody = 1 << 20

// Health is whether the service can do its work.
type Health interface {
	Check(ctx context.Context) error
}

// Config is what differs between the services.
type Config struct {
	// Meter names the figures.
	Meter   string
	Addr    string
	Timeout time.Duration
	Health  Health
	// Streams are the operations that last for minutes, which says nothing about how fast the service is.
	Streams []string
	// Filters run before everything else.
	Filters []http.FilterFunc
}

// NewServer answers errors with problem details, says whether the service is well, and measures and traces the rest.
func NewServer(c Config, options ...http.ServerOption) (*http.Server, error) {
	meter := otel.Meter(c.Meter)
	requests, err := metrics.DefaultRequestsCounter(meter, metrics.DefaultServerRequestsCounterName)
	if err != nil {
		return nil, err
	}
	seconds, err := metrics.DefaultSecondsHistogram(meter, metrics.DefaultServerSecondsHistogramName)
	if err != nil {
		return nil, err
	}

	srv := http.NewServer(append([]http.ServerOption{
		http.Address(c.Addr),
		http.Timeout(c.Timeout),
		http.Filter(append([]http.FilterFunc{limitBody}, c.Filters...)...),
		http.ErrorEncoder(EncodeError),
		http.Middleware(
			selector.Server(tracing.Server(), metrics.Server(metrics.WithRequests(requests), metrics.WithSeconds(seconds))).
				Match(func(_ context.Context, operation string) bool { return !slices.Contains(c.Streams, operation) }).Build(),
			logging.Server(slog.Default()),
			recovery.Recovery(),
		),
	}, options...)...)
	srv.ReadHeaderTimeout = 10 * time.Second

	srv.HandleFunc("/alive", func(w nethttp.ResponseWriter, _ *nethttp.Request) { _, _ = io.WriteString(w, "Healthy") })
	srv.HandleFunc("/health", func(w nethttp.ResponseWriter, r *nethttp.Request) {
		ctx, cancel := context.WithTimeout(r.Context(), 2*time.Second)
		defer cancel()
		if c.Health.Check(ctx) != nil {
			nethttp.Error(w, "Unhealthy", nethttp.StatusServiceUnavailable)
			return
		}
		_, _ = io.WriteString(w, "Healthy")
	})
	return srv, nil
}

func limitBody(next nethttp.Handler) nethttp.Handler { return nethttp.MaxBytesHandler(next, maxBody) }

// FromSidecar lets only the Dapr sidecar through, which has the token.
func FromSidecar(token string) http.FilterFunc {
	return func(next nethttp.Handler) nethttp.Handler {
		return nethttp.HandlerFunc(func(w nethttp.ResponseWriter, r *nethttp.Request) {
			if subtle.ConstantTimeCompare([]byte(r.Header.Get("dapr-api-token")), []byte(token)) != 1 {
				EncodeError(w, r, &Problem{Status: nethttp.StatusUnauthorized, Title: "Unauthorized"})
				return
			}
			next.ServeHTTP(w, r)
		})
	}
}
