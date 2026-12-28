// Package server runs the service: its HTTP server, and what goes on in the background.
package server

import (
	"io"
	nethttp "net/http"

	kerrors "github.com/go-kratos/kratos/v3/errors"
	"github.com/go-kratos/kratos/v3/transport/http"
	"google.golang.org/protobuf/encoding/protojson"
	"google.golang.org/protobuf/proto"

	"github.com/baotoq/micro-commerce/chassis/signin"
	"github.com/baotoq/micro-commerce/chassis/web"
	v1 "github.com/baotoq/micro-commerce/notifications/api/notifications/v1"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
	"github.com/baotoq/micro-commerce/notifications/internal/service"
)

func NewHTTPServer(c *conf.Server, auth signin.Authenticator, health web.Health, notifications *service.NotificationService, events *service.EventService) (*http.Server, error) {
	srv, err := web.NewServer(web.Config{
		Meter: "MicroCommerce.Notifications", Addr: c.Http.Addr, Timeout: c.Http.Timeout.AsDuration(), Health: health,
		Streams: []string{v1.OperationNotificationServiceWatchNotifications},
		Filters: []http.FilterFunc{keepConnection},
	}, http.RequestDecoder(decodeRequest), http.ResponseEncoder(encodeResponse))
	if err != nil {
		return nil, err
	}
	srv.Use("/notifications.v1.NotificationService/*", signin.Required(auth))
	v1.RegisterNotificationServiceHTTPServer(srv, notifications)
	events.Register(srv.Route("/dapr", web.FromSidecar(c.DaprApiToken)))
	return srv, nil
}

func keepConnection(next nethttp.Handler) nethttp.Handler {
	return nethttp.HandlerFunc(func(w nethttp.ResponseWriter, r *nethttp.Request) {
		next.ServeHTTP(w, r.WithContext(service.WithConnection(r.Context())))
	})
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
