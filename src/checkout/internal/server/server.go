// Package server runs the service: its HTTP server, and what goes on in the background.
package server

import (
	"context"
	"log/slog"

	"github.com/go-kratos/kratos/v3/transport/http"
	"go.temporal.io/sdk/client"
	"go.temporal.io/sdk/worker"

	"github.com/baotoq/micro-commerce/chassis/signin"
	"github.com/baotoq/micro-commerce/chassis/startup"
	"github.com/baotoq/micro-commerce/chassis/web"
	"github.com/baotoq/micro-commerce/checkout/internal/biz"
	"github.com/baotoq/micro-commerce/checkout/internal/conf"
	"github.com/baotoq/micro-commerce/checkout/internal/data"
	"github.com/baotoq/micro-commerce/checkout/internal/saga"
	"github.com/baotoq/micro-commerce/checkout/internal/service"
)

// Meter names the service's figures.
const Meter = "MicroCommerce.Checkout"

// NewHTTPServer lets Buyers and Admins in with their access token, and the Dapr sidecar with its own.
func NewHTTPServer(c *conf.Server, auth signin.Authenticator, health web.Health, orders *service.Orders, events *service.Events) (*http.Server, error) {
	srv, err := web.NewServer(web.Config{Meter: Meter, Addr: c.Http.Addr, Timeout: c.Http.Timeout.AsDuration(), Health: health})
	if err != nil {
		return nil, err
	}
	srv.Use(service.BuyerOperations+"*", signin.Required(auth))
	srv.Use(service.AdminOperations+"*", signin.Required(auth), signin.AdminOnly)
	orders.Register(srv.Route("/api"))
	events.Register(srv.Route("/dapr", web.FromSidecar(c.DaprApiToken)))
	return srv, nil
}

// NewBackground brings the database up to date and sees the Orders through.
func NewBackground(store *data.Store, temporal client.Client, checkout *biz.Checkout, events biz.Publisher) *startup.Background {
	return startup.NewBackground(func(ctx context.Context, ready func()) {
		if !startup.UntilDone(ctx, "database", func() error { return store.Migrate(ctx) }) {
			return
		}
		var working worker.Worker
		if !startup.UntilDone(ctx, "workflows", func() (err error) {
			working, err = saga.StartWorker(temporal, checkout, events)
			return err
		}) {
			return
		}
		defer working.Stop()
		ready()
		slog.InfoContext(ctx, "Checkout is ready")
		<-ctx.Done()
	}, store.Ping)
}
