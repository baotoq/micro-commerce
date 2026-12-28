// Package workflows connects a service to Temporal.
package workflows

import (
	"log/slog"

	"go.temporal.io/sdk/client"
	temporalotel "go.temporal.io/sdk/contrib/opentelemetry"
	"go.temporal.io/sdk/interceptor"
	"go.temporal.io/sdk/log"
)

// NewClient doesn't connect yet: it does when it is first used. A trace goes on from a request into the workflow it starts.
func NewClient(address, namespace string) (client.Client, error) {
	tracing, err := temporalotel.NewTracingInterceptor(temporalotel.TracerOptions{})
	if err != nil {
		return nil, err
	}
	return client.NewLazyClient(client.Options{
		HostPort:     address,
		Namespace:    namespace,
		Interceptors: []interceptor.ClientInterceptor{tracing},
		Logger:       log.NewStructuredLogger(slog.Default()),
	})
}
