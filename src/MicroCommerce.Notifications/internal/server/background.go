package server

import (
	"context"
	"errors"
	"log/slog"
	"sync/atomic"
	"time"

	"go.temporal.io/sdk/client"
	"go.temporal.io/sdk/worker"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/data"
	"github.com/baotoq/micro-commerce/notifications/internal/jobs"
)

// Background is a Kratos server that brings the database up to date, passes changes on to the open streams, and works on
// the jobs. What it needs may start later than the service itself: until then /health says so.
type Background struct {
	store    *data.Store
	hub      *biz.Hub
	temporal client.Client
	emails   *biz.EmailUsecase
	ready    atomic.Bool
	ctx      context.Context
	stop     context.CancelFunc
	done     chan struct{}
}

func NewBackground(store *data.Store, hub *biz.Hub, temporal client.Client, emails *biz.EmailUsecase) *Background {
	ctx, stop := context.WithCancel(context.Background())
	return &Background{store: store, hub: hub, temporal: temporal, emails: emails, ctx: ctx, stop: stop, done: make(chan struct{})}
}

// Start returns when the service stops.
func (b *Background) Start(context.Context) error {
	defer close(b.done)
	if !b.untilDone("database", func() error { return b.store.Migrate(b.ctx) }) {
		return nil
	}
	listening := make(chan struct{})
	go func() {
		defer close(listening)
		b.listen()
	}()
	defer func() { <-listening }()

	var working worker.Worker
	if !b.untilDone("workflows", func() (err error) {
		working, err = jobs.StartWorker(b.ctx, b.temporal, b.emails)
		return err
	}) {
		return nil
	}
	defer working.Stop()
	b.ready.Store(true)
	slog.Info("The notification service is ready")
	<-b.ctx.Done()
	return nil
}

func (b *Background) Stop(ctx context.Context) error {
	b.stop()
	select {
	case <-b.done:
		return nil
	case <-ctx.Done():
		return ctx.Err()
	}
}

// Check is what /health says.
func (b *Background) Check(ctx context.Context) error {
	if !b.ready.Load() {
		return errors.New("still starting")
	}
	return b.store.Ping(ctx)
}

// untilDone repeats a step of the start until it succeeds. It returns false only when the service is told to stop.
func (b *Background) untilDone(what string, step func() error) bool {
	for {
		err := step()
		if err == nil {
			return true
		}
		if b.ctx.Err() == nil {
			slog.Warn("Not ready yet", "waitingFor", what, "error", err)
		}
		if !b.pause(2 * time.Second) {
			return false
		}
	}
}

// listen reconnects when the database connection breaks.
func (b *Background) listen() {
	for {
		// Whatever changed while nobody listened is shown now.
		err := b.store.Listen(b.ctx, b.hub.ChangedAll, b.hub.Changed)
		if !b.pause(time.Second) {
			return
		}
		slog.Warn("Live updates were interrupted", "error", err)
	}
}

func (b *Background) pause(d time.Duration) bool {
	select {
	case <-b.ctx.Done():
		return false
	case <-time.After(d):
		return true
	}
}
