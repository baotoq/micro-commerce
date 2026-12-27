package service

import (
	"context"
	"encoding/json"
	"errors"
	"log/slog"

	"github.com/go-kratos/kratos/v3/transport/http"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
)

const (
	// pubSub is the name of the Dapr component that every service shares.
	pubSub = "pubsub"

	operationSubscribe = "/dapr/Subscribe"
	operationReceive   = "/dapr/Receive"
)

// EventService takes the Marketplace's events from the Dapr sidecar. Dapr sets the shape of these calls, so they aren't
// in the proto file.
type EventService struct{ uc *biz.NotificationUsecase }

func NewEventService(uc *biz.NotificationUsecase) *EventService { return &EventService{uc: uc} }

// Register adds the calls below /dapr.
func (s *EventService) Register(r *http.Router) {
	r.GET("/subscribe", s.subscribe)
	r.POST("/events/{kind}", s.receive)
}

type subscription struct {
	PubSub string `json:"pubsubname"`
	Topic  string `json:"topic"`
	Route  string `json:"route"`
}

func (s *EventService) subscribe(ctx http.Context) error {
	http.SetOperation(ctx, operationSubscribe)
	var subscriptions []subscription
	for _, rule := range biz.Rules {
		subscriptions = append(subscriptions, subscription{PubSub: pubSub, Topic: string(rule.Kind), Route: "/dapr/events/" + string(rule.Kind)})
	}
	return ctx.JSON(200, subscriptions)
}

// receive answers with what Dapr should do with the event. After an error it delivers the event again.
func (s *EventService) receive(ctx http.Context) error {
	http.SetOperation(ctx, operationReceive)
	var envelope struct {
		Data json.RawMessage `json:"data"`
	}
	if err := json.NewDecoder(ctx.Request().Body).Decode(&envelope); err != nil {
		envelope.Data = nil
	}
	kind := biz.Kind(ctx.Vars().Get("kind"))
	handle := ctx.Middleware(func(ctx context.Context, _ any) (any, error) {
		err := s.uc.Receive(ctx, kind, envelope.Data)
		if errors.Is(err, biz.ErrInvalidEvent) {
			// It would fail the same way every time.
			slog.ErrorContext(ctx, "Event dropped", "kind", string(kind), "error", err)
			return "DROP", nil
		}
		return "SUCCESS", err
	})
	status, err := handle(ctx, nil)
	if err != nil {
		return err
	}
	return ctx.JSON(200, map[string]any{"status": status})
}
