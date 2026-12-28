// The notification service tells Accounts what happened to their Orders, in the web app and by email
// (specs/044-notifications). It learns it from events, so an outage here never holds up the shop.
package main

import (
	"context"
	"flag"
	"fmt"
	"log/slog"
	"os"
	"time"

	"github.com/go-kratos/kratos/v3"
	"github.com/go-kratos/kratos/v3/log"

	"github.com/baotoq/micro-commerce/chassis/config"
	"github.com/baotoq/micro-commerce/chassis/signin"
	"github.com/baotoq/micro-commerce/chassis/telemetry"
	"github.com/baotoq/micro-commerce/chassis/workflows"
	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
	"github.com/baotoq/micro-commerce/notifications/internal/data"
	"github.com/baotoq/micro-commerce/notifications/internal/jobs"
	"github.com/baotoq/micro-commerce/notifications/internal/server"
	"github.com/baotoq/micro-commerce/notifications/internal/service"
)

//go:generate go run github.com/bufbuild/buf/cmd/buf@v1.76.0 generate --template ../../buf.gen.yaml --output ../.. ../..

func main() {
	path := flag.String("conf", "configs", "the folder or file with the configuration")
	flag.Parse()
	if err := run(context.Background(), *path); err != nil {
		slog.Error("The notification service stopped", "error", err)
		os.Exit(1)
	}
}

func run(ctx context.Context, path string) error {
	flush, err := telemetry.Start(ctx, "notifications")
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
func newApp(ctx context.Context, c *conf.Bootstrap) (*kratos.App, func(), error) {
	store, err := data.OpenStore(ctx, c.Data.DatabaseUrl)
	if err != nil {
		return nil, nil, err
	}
	mailer, err := data.NewSMTP(c.Data.Smtp)
	if err != nil {
		store.Close()
		return nil, nil, err
	}
	temporal, err := workflows.NewClient(c.Data.Temporal.Address, c.Data.Temporal.Namespace)
	if err != nil {
		store.Close()
		return nil, nil, err
	}
	cleanup := func() {
		temporal.Close()
		store.Close()
	}

	hub := biz.NewHub()
	notifications := biz.NewNotificationUsecase(store, jobs.NewEmails(temporal), time.Now)
	emails := biz.NewEmailUsecase(store, data.NewKeycloak(c.Data.Keycloak), mailer, c.Data.WebUrl, time.Now)
	background := server.NewBackground(store, hub, temporal, emails)
	http, err := server.NewHTTPServer(c.Server, signin.NewOIDC(c.Server.Auth.Authority, c.Server.Auth.Audience), background,
		service.NewNotificationService(notifications, hub), service.NewEventService(notifications))
	if err != nil {
		cleanup()
		return nil, nil, fmt.Errorf("HTTP server: %w", err)
	}
	return kratos.New(
		kratos.Name("notifications"),
		kratos.Logger(slog.Default()),
		kratos.Server(http, background),
		// Otherwise the open streams would hold up the stop.
		kratos.BeforeStop(func(context.Context) error {
			hub.Close()
			return nil
		}),
		kratos.StopTimeout(10*time.Second),
	), cleanup, nil
}
