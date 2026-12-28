package data

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"time"

	"go.opentelemetry.io/contrib/instrumentation/net/http/otelhttp"

	"github.com/baotoq/micro-commerce/checkout/internal/biz"
)

// PubSub is the name of the Dapr component that every service shares.
const PubSub = "pubsub"

// Events publishes through the Dapr sidecar, which wraps each one in a CloudEvent.
type Events struct {
	address string
	client  *http.Client
}

// NewEvents takes the sidecar's address.
func NewEvents(address string) *Events {
	return &Events{address: address, client: &http.Client{Timeout: 10 * time.Second, Transport: otelhttp.NewTransport(http.DefaultTransport)}}
}

func (e *Events) Publish(ctx context.Context, topic biz.Topic, event biz.Event) error {
	body, err := json.Marshal(event)
	if err != nil {
		return err
	}
	request, err := http.NewRequestWithContext(ctx, http.MethodPost, e.address+"/v1.0/publish/"+PubSub+"/"+string(topic), bytes.NewReader(body))
	if err != nil {
		return err
	}
	request.Header.Set("Content-Type", "application/json")
	response, err := e.client.Do(request)
	if err != nil {
		return fmt.Errorf("publish %s: %w", topic, err)
	}
	defer response.Body.Close()
	_, _ = io.Copy(io.Discard, response.Body)
	if response.StatusCode >= http.StatusMultipleChoices {
		return fmt.Errorf("publish %s: the sidecar answered %d", topic, response.StatusCode)
	}
	return nil
}
