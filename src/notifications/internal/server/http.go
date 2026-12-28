// Package server runs the service: its HTTP server, and what goes on in the background.
package server

import (
	"context"
	"crypto/subtle"
	"encoding/json"
	"errors"
	"io"
	"log/slog"
	nethttp "net/http"
	"time"

	"github.com/go-kratos/kratos/contrib/otel/v3/metrics"
	"github.com/go-kratos/kratos/contrib/otel/v3/tracing"
	kerrors "github.com/go-kratos/kratos/v3/errors"
	"github.com/go-kratos/kratos/v3/middleware/logging"
	"github.com/go-kratos/kratos/v3/middleware/recovery"
	"github.com/go-kratos/kratos/v3/middleware/selector"
	"github.com/go-kratos/kratos/v3/transport/http"
	"go.opentelemetry.io/otel"
	"google.golang.org/protobuf/encoding/protojson"
	"google.golang.org/protobuf/proto"

	v1 "github.com/baotoq/micro-commerce/notifications/api/notifications/v1"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
	"github.com/baotoq/micro-commerce/notifications/internal/service"
)

const maxBody = 1 << 20

// Health is whether the service can do its work.
type Health interface {
	Check(ctx context.Context) error
}

func NewHTTPServer(c *conf.Server, auth Authenticator, health Health, notifications *service.NotificationService, events *service.EventService) (*http.Server, error) {
	meter := otel.Meter("MicroCommerce.Notifications")
	requests, err := metrics.DefaultRequestsCounter(meter, metrics.DefaultServerRequestsCounterName)
	if err != nil {
		return nil, err
	}
	seconds, err := metrics.DefaultSecondsHistogram(meter, metrics.DefaultServerSecondsHistogramName)
	if err != nil {
		return nil, err
	}

	srv := http.NewServer(
		http.Address(c.Http.Addr),
		http.Timeout(c.Http.Timeout.AsDuration()),
		http.Filter(limitBody, keepConnection),
		http.RequestDecoder(decodeRequest),
		http.ResponseEncoder(encodeResponse),
		http.ErrorEncoder(encodeError),
		http.Middleware(
			// A stream lasts for minutes and says nothing about how fast the service is.
			selector.Server(tracing.Server(), metrics.Server(metrics.WithRequests(requests), metrics.WithSeconds(seconds))).
				Match(func(_ context.Context, operation string) bool {
					return operation != v1.OperationNotificationServiceWatchNotifications
				}).Build(),
			logging.Server(slog.Default()),
			recovery.Recovery(),
		),
	)
	srv.ReadHeaderTimeout = 10 * time.Second
	srv.Use("/notifications.v1.NotificationService/*", signedIn(auth))
	v1.RegisterNotificationServiceHTTPServer(srv, notifications)
	events.Register(srv.Route("/dapr", fromSidecar(c.DaprApiToken)))

	srv.HandleFunc("/alive", func(w nethttp.ResponseWriter, _ *nethttp.Request) { _, _ = io.WriteString(w, "Healthy") })
	srv.HandleFunc("/health", func(w nethttp.ResponseWriter, r *nethttp.Request) {
		ctx, cancel := context.WithTimeout(r.Context(), 2*time.Second)
		defer cancel()
		if health.Check(ctx) != nil {
			nethttp.Error(w, "Unhealthy", nethttp.StatusServiceUnavailable)
			return
		}
		_, _ = io.WriteString(w, "Healthy")
	})
	return srv, nil
}

func limitBody(next nethttp.Handler) nethttp.Handler { return nethttp.MaxBytesHandler(next, maxBody) }

func keepConnection(next nethttp.Handler) nethttp.Handler {
	return nethttp.HandlerFunc(func(w nethttp.ResponseWriter, r *nethttp.Request) {
		next.ServeHTTP(w, r.WithContext(service.WithConnection(r.Context())))
	})
}

// fromSidecar lets only the Dapr sidecar through.
func fromSidecar(token string) http.FilterFunc {
	return func(next nethttp.Handler) nethttp.Handler {
		return nethttp.HandlerFunc(func(w nethttp.ResponseWriter, r *nethttp.Request) {
			if subtle.ConstantTimeCompare([]byte(r.Header.Get("dapr-api-token")), []byte(token)) != 1 {
				encodeError(w, r, errSignIn)
				return
			}
			next.ServeHTTP(w, r)
		})
	}
}

// Kratos picks a codec by header, and its plain JSON one doesn't write protobuf messages the protobuf way. This API
// speaks only that JSON, whatever the header says.

func decodeRequest(r *nethttp.Request, v any) error {
	body, err := io.ReadAll(r.Body)
	if err == nil && len(body) > 0 {
		err = protojson.UnmarshalOptions{DiscardUnknown: true}.Unmarshal(body, v.(proto.Message))
	}
	if err != nil {
		return kerrors.BadRequest("INVALID_BODY", "The request body can't be read.")
	}
	return nil
}

func encodeResponse(w nethttp.ResponseWriter, _ *nethttp.Request, v any) error {
	body, err := protojson.MarshalOptions{EmitUnpopulated: true}.Marshal(v.(proto.Message))
	if err != nil {
		return err
	}
	w.Header().Set("Content-Type", "application/json")
	_, err = w.Write(body)
	return err
}

// encodeError answers with RFC 9457 problem details, like the .NET API. What went wrong inside stays in the log.
func encodeError(w nethttp.ResponseWriter, _ *nethttp.Request, err error) {
	status, title := nethttp.StatusInternalServerError, "An error occurred while processing your request."
	var known *kerrors.Error
	if errors.As(err, &known) && known.Reason != recovery.ErrUnknownRequest.Reason {
		status, title = int(known.Code), known.Message
	}
	if status == nethttp.StatusUnauthorized {
		w.Header().Set("WWW-Authenticate", "Bearer")
	}
	w.Header().Set("Content-Type", "application/problem+json")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(map[string]any{"status": status, "title": title})
}
