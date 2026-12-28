package startup

import (
	"context"
	"errors"
	"sync"
	"sync/atomic"
)

// Background is a Kratos server for what goes on next to the requests: it brings the database up to date, then works.
type Background struct {
	run   func(ctx context.Context, ready func())
	ping  func(ctx context.Context) error
	ready atomic.Bool
	quit  func()
	quits chan struct{}
	done  chan struct{}
}

// NewBackground takes the work, which calls ready once the service can do its job and returns when its context ends,
// and a check of what the service can't do without.
func NewBackground(run func(ctx context.Context, ready func()), ping func(ctx context.Context) error) *Background {
	quits := make(chan struct{})
	return &Background{run: run, ping: ping, quit: sync.OnceFunc(func() { close(quits) }), quits: quits, done: make(chan struct{})}
}

// Start returns when the service stops.
func (b *Background) Start(ctx context.Context) error {
	defer close(b.done)
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	go func() {
		defer cancel()
		select {
		case <-b.quits:
		case <-ctx.Done():
		}
	}()
	b.run(ctx, func() { b.ready.Store(true) })
	return nil
}

// Stop waits until the work has ended.
func (b *Background) Stop(ctx context.Context) error {
	b.quit()
	select {
	case <-b.done:
		return nil
	case <-ctx.Done():
		return ctx.Err()
	}
}

// Check is what /health says. Until the work is ready, it says that too.
func (b *Background) Check(ctx context.Context) error {
	if !b.ready.Load() {
		return errors.New("still starting")
	}
	return b.ping(ctx)
}
