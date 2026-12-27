package biz

import (
	"context"
	"fmt"
	"log/slog"
	"time"

	"github.com/go-kratos/kratos/v3/errors"
	"github.com/google/uuid"
	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/attribute"
	"go.opentelemetry.io/otel/metric"
)

var (
	// ErrNotFound means that there is no such Notification, or that it is another Account's.
	ErrNotFound = errors.NotFound("NOTIFICATION_NOT_FOUND", "Notification not found.")
	// ErrNotEmailed means that this kind is never emailed.
	ErrNotEmailed = errors.NotFound("NOT_EMAILED", "There are no emails of this kind.")
	// ErrNotOptional means that the Account can't turn this kind off.
	ErrNotOptional = errors.New(422, "NOT_OPTIONAL", "Emails of this kind can't be turned off.")
)

var created, _ = otel.Meter("MicroCommerce.Notifications").Int64Counter("marketplace.notifications",
	metric.WithUnit("{notification}"), metric.WithDescription("Notifications that were created."))

// Notification is one message to one Account, as it is saved.
type Notification struct {
	ID        uuid.UUID
	Kind      Kind
	Title     string
	Text      string
	Link      string
	CreatedAt time.Time
	ReadAt    *time.Time
}

// Page is a part of an Account's Notifications, newest first.
type Page struct {
	Items  []Notification
	Total  int
	Unread int
}

// Preference is whether an Account gets the emails of a kind.
type Preference struct {
	Rule
	On bool
}

// NotificationRepo keeps the Notifications.
type NotificationRepo interface {
	// Add saves a Notification once per Account and event, and returns its ID each time. It returns uuid.Nil when the
	// event is no longer worth telling.
	Add(ctx context.Context, d Draft, now time.Time) (id uuid.UUID, added bool, err error)
	List(ctx context.Context, account uuid.UUID, page, size int) (Page, error)
	MarkRead(ctx context.Context, account, id uuid.UUID, now time.Time) error
	MarkAllRead(ctx context.Context, account uuid.UUID, now time.Time) error
	OptOuts(ctx context.Context, account uuid.UUID) ([]Kind, error)
	SetEmail(ctx context.Context, account uuid.UUID, kind Kind, on bool) error
}

// EmailStarter has a Notification emailed. Starting it again does nothing.
type EmailStarter interface {
	Start(ctx context.Context, id uuid.UUID) error
}

// NotificationUsecase is what an Account does with its Notifications, and how they come about.
type NotificationUsecase struct {
	repo   NotificationRepo
	emails EmailStarter
	now    func() time.Time
}

func NewNotificationUsecase(repo NotificationRepo, emails EmailStarter, now func() time.Time) *NotificationUsecase {
	return &NotificationUsecase{repo: repo, emails: emails, now: now}
}

// Receive saves the Notification of an event, then starts its email. It can be called again after any failure. It
// returns ErrInvalidEvent when calling it again won't help.
func (uc *NotificationUsecase) Receive(ctx context.Context, kind Kind, data []byte) error {
	draft, err := FromEvent(kind, data)
	if err != nil {
		return err
	}
	id, added, err := uc.repo.Add(ctx, draft, uc.now())
	if err != nil {
		return err
	}
	if added {
		created.Add(ctx, 1, metric.WithAttributes(attribute.String("kind", string(kind))))
		slog.InfoContext(ctx, "Notification created", "notificationId", id.String(), "kind", string(kind), "accountId", draft.AccountID.String())
	}
	if rule, _ := RuleOf(kind); rule.Email && id != uuid.Nil {
		if err := uc.emails.Start(ctx, id); err != nil {
			return fmt.Errorf("email notification: %w", err)
		}
	}
	return nil
}

// List returns a page of an Account's Notifications; the first page is 1.
func (uc *NotificationUsecase) List(ctx context.Context, account uuid.UUID, page, size int) (Page, error) {
	return uc.repo.List(ctx, account, page, size)
}

func (uc *NotificationUsecase) MarkRead(ctx context.Context, account, id uuid.UUID) error {
	return uc.repo.MarkRead(ctx, account, id, uc.now())
}

func (uc *NotificationUsecase) MarkAllRead(ctx context.Context, account uuid.UUID) error {
	return uc.repo.MarkAllRead(ctx, account, uc.now())
}

// Preferences lists every kind that is emailed, and whether the Account gets it.
func (uc *NotificationUsecase) Preferences(ctx context.Context, account uuid.UUID) ([]Preference, error) {
	optOuts, err := uc.repo.OptOuts(ctx, account)
	if err != nil {
		return nil, err
	}
	off := map[Kind]bool{}
	for _, kind := range optOuts {
		off[kind] = true
	}
	var preferences []Preference
	for _, rule := range Rules {
		if rule.Email {
			preferences = append(preferences, Preference{Rule: rule, On: !off[rule.Kind]})
		}
	}
	return preferences, nil
}

// SetPreference turns the emails of one kind on or off.
func (uc *NotificationUsecase) SetPreference(ctx context.Context, account uuid.UUID, kind Kind, on bool) error {
	rule, ok := RuleOf(kind)
	if !ok || !rule.Email {
		return ErrNotEmailed
	}
	if !rule.Optional {
		return ErrNotOptional
	}
	return uc.repo.SetEmail(ctx, account, kind, on)
}
