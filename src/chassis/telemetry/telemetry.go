// Package telemetry sends what a service does to the collector.
package telemetry

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"os"

	"go.opentelemetry.io/contrib/bridges/otelslog"
	"go.opentelemetry.io/contrib/exporters/autoexport"
	"go.opentelemetry.io/contrib/processors/minsev"
	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/propagation"
	"go.opentelemetry.io/otel/sdk/log"
	"go.opentelemetry.io/otel/sdk/metric"
	"go.opentelemetry.io/otel/sdk/resource"
	"go.opentelemetry.io/otel/sdk/trace"
)

// Start sends traces, metrics and logs to the collector that the OTEL_* variables name. It returns a
// function that sends what is left. Without a collector, only the console gets logs.
func Start(ctx context.Context, service string) (stop func(context.Context) error, err error) {
	console := slog.NewJSONHandler(os.Stdout, nil)
	slog.SetDefault(slog.New(console))
	otel.SetTextMapPropagator(propagation.NewCompositeTextMapPropagator(propagation.TraceContext{}, propagation.Baggage{}))
	if os.Getenv("OTEL_EXPORTER_OTLP_ENDPOINT") == "" {
		return func(context.Context) error { return nil }, nil
	}

	// OTEL_SERVICE_NAME and OTEL_RESOURCE_ATTRIBUTES, which Aspire sets.
	from, err := resource.New(ctx, resource.WithFromEnv(), resource.WithTelemetrySDK())
	if err != nil {
		return nil, fmt.Errorf("telemetry resource: %w", err)
	}
	spans, err := autoexport.NewSpanExporter(ctx)
	if err != nil {
		return nil, fmt.Errorf("trace exporter: %w", err)
	}
	metrics, err := autoexport.NewMetricReader(ctx)
	if err != nil {
		return nil, fmt.Errorf("metric exporter: %w", err)
	}
	logs, err := autoexport.NewLogExporter(ctx)
	if err != nil {
		return nil, fmt.Errorf("log exporter: %w", err)
	}

	tracing := trace.NewTracerProvider(trace.WithBatcher(spans), trace.WithResource(from))
	metering := metric.NewMeterProvider(metric.WithReader(metrics), metric.WithResource(from))
	logging := log.NewLoggerProvider(log.WithProcessor(minsev.NewLogProcessor(log.NewBatchProcessor(logs), minsev.SeverityInfo)), log.WithResource(from))
	otel.SetTracerProvider(tracing)
	otel.SetMeterProvider(metering)
	slog.SetDefault(slog.New(slog.NewMultiHandler(console, otelslog.NewHandler(service, otelslog.WithLoggerProvider(logging)))))

	return func(ctx context.Context) error {
		return errors.Join(tracing.Shutdown(ctx), metering.Shutdown(ctx), logging.Shutdown(ctx))
	}, nil
}
