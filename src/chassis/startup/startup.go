// Package startup waits for what a service needs, which may start later than the service itself.
package startup

import (
	"context"
	"log/slog"
	"time"
)

const pause = 2 * time.Second

// UntilDone repeats a step until it succeeds. It returns false only when the service is told to stop.
func UntilDone(ctx context.Context, waitingFor string, step func() error) bool {
	for {
		err := step()
		if err == nil {
			return true
		}
		if ctx.Err() == nil {
			slog.WarnContext(ctx, "Not ready yet", "waitingFor", waitingFor, "error", err)
		}
		if !Pause(ctx, pause) {
			return false
		}
	}
}

// Pause returns false when the service is told to stop meanwhile.
func Pause(ctx context.Context, d time.Duration) bool {
	select {
	case <-ctx.Done():
		return false
	case <-time.After(d):
		return true
	}
}
