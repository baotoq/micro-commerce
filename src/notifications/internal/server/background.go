package server

import (
	"context"
	"log/slog"
	"time"

	"go.temporal.io/sdk/client"
	"go.temporal.io/sdk/worker"

	"github.com/baotoq/micro-commerce/chassis/startup"
	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/data"
	"github.com/baotoq/micro-commerce/notifications/internal/jobs"
)

// NewBackground brings the database up to date, passes changes on to the open streams, and works on the jobs.
func NewBackground(store *data.Store, hub *biz.Hub, temporal client.Client, emails *biz.EmailUsecase) *startup.Background {
	return startup.NewBackground(func(ctx context.Context, ready func()) {
		if !startup.UntilDone(ctx, "database", func() error { return store.Migrate(ctx) }) {
			return
		}
		listening := make(chan struct{})
		go func() {
			defer close(listening)
			listen(ctx, store, hub)
		}()
		defer func() { <-listening }()

		var working worker.Worker
		if !startup.UntilDone(ctx, "workflows", func() (err error) {
			working, err = jobs.StartWorker(ctx, temporal, emails)
			return err
		}) {
			return
		}
		defer working.Stop()
		ready()
		slog.InfoContext(ctx, "The notification service is ready")
		<-ctx.Done()
	}, store.Ping)
}

// listen reconnects when the database connection breaks.
func listen(ctx context.Context, store *data.Store, hub *biz.Hub) {
	for {
		// Whatever changed while nobody listened is shown now.
		err := store.Listen(ctx, hub.ChangedAll, hub.Changed)
		if !startup.Pause(ctx, time.Second) {
			return
		}
		slog.WarnContext(ctx, "Live updates were interrupted", "error", err)
	}
}
