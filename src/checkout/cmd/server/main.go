// Checkout turns a Cart into an Order and sees it through (specs/042-checkout). It is the one service that calls the
// others, and its saga puts things right when one of them fails.
package main

import (
	"context"
	"errors"
	"flag"
	"log/slog"
	"os"
	"time"

	"github.com/go-kratos/kratos/v3"
	"github.com/go-kratos/kratos/v3/log"
	"go.opentelemetry.io/otel"

	"github.com/baotoq/micro-commerce/chassis/config"
	"github.com/baotoq/micro-commerce/chassis/signin"
	"github.com/baotoq/micro-commerce/chassis/telemetry"
	"github.com/baotoq/micro-commerce/chassis/workflows"
	"github.com/baotoq/micro-commerce/checkout/internal/biz"
	"github.com/baotoq/micro-commerce/checkout/internal/conf"
	"github.com/baotoq/micro-commerce/checkout/internal/data"
	"github.com/baotoq/micro-commerce/checkout/internal/saga"
	"github.com/baotoq/micro-commerce/checkout/internal/server"
	"github.com/baotoq/micro-commerce/checkout/internal/service"
)

//go:generate go run github.com/bufbuild/buf/cmd/buf@v1.76.0 generate --template ../../buf.gen.yaml --output ../..

const name = "checkout"

func main() {
	path := flag.String("conf", "configs", "the folder or file with the configuration")
	flag.Parse()
	if err := run(context.Background(), *path); err != nil {
		slog.Error("Checkout stopped", "error", err)
		os.Exit(1)
	}
}

func run(ctx context.Context, path string) error {
	flush, err := telemetry.Start(ctx, name)
	if err != nil {
		return err
	}
	defer func() {
		ctx, cancel := context.WithTimeout(ctx, 5*time.Second)
		defer cancel()
		if err := flush(ctx); err != nil {
			slog.Warn("Some telemetry was not sent", "error", err)
		}
	}()
	log.SetDefault(slog.Default())

	c := &conf.Bootstrap{}
	if err := config.Load(path, c); err != nil {
		return err
	}
	app, cleanup, err := newApp(ctx, c)
	if err != nil {
		return err
	}
	defer cleanup()
	return app.Run()
}

// newApp puts the parts together, from the outside systems in.
func newApp(ctx context.Context, c *conf.Bootstrap) (app *kratos.App, cleanup func(), err error) {
	var opened []func()
	cleanup = func() {
		for _, stop := range opened {
			stop()
		}
	}
	defer func() {
		if err != nil {
			cleanup()
		}
	}()

	terms := biz.Terms{
		PaymentWindow: c.Orders.PaymentWindow.AsDuration(), ReservationGrace: c.Orders.ReservationGrace.AsDuration(), ShippingFee: c.Orders.ShippingFee,
	}
	figures, err := biz.NewFigures(otel.Meter(server.Meter))
	if err = errors.Join(err, terms.Check()); err != nil {
		return nil, nil, err
	}
	store, err := data.OpenStore(ctx, c.Data.DatabaseUrl)
	if err != nil {
		return nil, nil, err
	}
	opened = append(opened, store.Close)
	services, err := data.Dial(ctx, c.Data)
	if err != nil {
		return nil, nil, err
	}
	opened = append(opened, services.Close)
	temporal, err := workflows.NewClient(c.Data.Temporal.Address, c.Data.Temporal.Namespace)
	if err != nil {
		return nil, nil, err
	}
	opened = append(opened, temporal.Close)

	checkout := &biz.Checkout{
		Carts: services.Carts, Catalog: services.Catalog, Stock: services.Stock, Payments: services.Payments,
		Orders: store, Sagas: saga.NewSagas(temporal), Figures: figures, Terms: terms, Now: time.Now,
	}
	background := server.NewBackground(store, temporal, checkout, data.NewEvents(c.Data.DaprUrl))
	http, err := server.NewHTTPServer(c.Server, signin.NewOIDC(c.Server.Auth.Authority, c.Server.Auth.Audience), background,
		service.NewOrders(checkout), service.NewEvents(checkout, data.PubSub))
	if err != nil {
		return nil, nil, err
	}
	return kratos.New(
		kratos.Name(name),
		kratos.Logger(slog.Default()),
		kratos.Server(http, background),
		kratos.StopTimeout(10*time.Second),
	), cleanup, nil
}
