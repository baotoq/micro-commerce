package biz

import (
	"context"

	"go.opentelemetry.io/otel/attribute"
	"go.opentelemetry.io/otel/metric"
)

// Figures count what happens to Orders. Events and activities can arrive more than once, so they count what was changed,
// not the calls. They name no Account and no amount.
type Figures struct{ orders metric.Int64Counter }

// NewFigures counts with a meter.
func NewFigures(meter metric.Meter) (*Figures, error) {
	orders, err := meter.Int64Counter("shop.orders", metric.WithUnit("{order}"), metric.WithDescription("Orders that reached a status."))
	return &Figures{orders: orders}, err
}

// Reached counts one more Order with a status.
func (f *Figures) Reached(ctx context.Context, s Status) {
	f.orders.Add(ctx, 1, metric.WithAttributes(attribute.String("status", string(s))))
}
