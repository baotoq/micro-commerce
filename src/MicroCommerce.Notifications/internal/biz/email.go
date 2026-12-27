package biz

import (
	"context"
	"log/slog"
	"strings"
	"time"

	"github.com/google/uuid"
	"go.opentelemetry.io/otel"
	"go.opentelemetry.io/otel/attribute"
	"go.opentelemetry.io/otel/metric"
)

var emails, _ = otel.Meter("MicroCommerce.Notifications").Int64Counter("marketplace.notification_emails",
	metric.WithUnit("{email}"), metric.WithDescription("Emails that were accepted by the email service, or not needed after all."))

// Email is a Notification that is still to be emailed.
type Email struct {
	AccountID uuid.UUID
	Kind      Kind
	Title     string
	Text      string
	Link      string
}

// Message is an email, except for who it goes to.
type Message struct {
	// ID stays the same when an email is sent again, so that mail programs can recognise the copy.
	ID      string
	Subject string
	Text    string
	Link    string
}

// EmailRepo is what emailing needs of the saved Notifications.
type EmailRepo interface {
	// PendingEmail returns what to send for a Notification; false when there is nothing to send (any more).
	PendingEmail(ctx context.Context, id uuid.UUID, now time.Time) (Email, bool, error)
	MarkEmailed(ctx context.Context, id uuid.UUID, now time.Time) error
	DeleteOlderThan(ctx context.Context, before time.Time) (int64, error)
}

// AddressBook finds the verified email address an Account signs in with; "" when it has none.
type AddressBook interface {
	VerifiedEmail(ctx context.Context, account uuid.UUID) (string, error)
}

// Mailer hands an email to the email service. Its errors never name the address.
type Mailer interface {
	Send(ctx context.Context, to string, m Message) error
}

// EmailUsecase emails Notifications, and deletes old ones.
type EmailUsecase struct {
	repo      EmailRepo
	addresses AddressBook
	mailer    Mailer
	webURL    string
	now       func() time.Time
}

// NewEmailUsecase takes the address of the web app, for the links in emails.
func NewEmailUsecase(repo EmailRepo, addresses AddressBook, mailer Mailer, webURL string, now func() time.Time) *EmailUsecase {
	return &EmailUsecase{repo: repo, addresses: addresses, mailer: mailer, webURL: strings.TrimSuffix(webURL, "/"), now: now}
}

// Send can be called again after any failure. Only a crash between the send and the save after it sends an email twice.
func (uc *EmailUsecase) Send(ctx context.Context, id uuid.UUID) error {
	count := func(result string) { emails.Add(ctx, 1, metric.WithAttributes(attribute.String("result", result))) }

	email, pending, err := uc.repo.PendingEmail(ctx, id, uc.now())
	if err != nil {
		return err
	}
	if !pending {
		count("NotNeeded")
		return nil
	}
	to, err := uc.addresses.VerifiedEmail(ctx, email.AccountID)
	if err != nil {
		return err
	}
	if to == "" {
		slog.InfoContext(ctx, "Notification not emailed: the Account has no verified address", "notificationId", id.String())
		count("NoAddress")
		return nil
	}

	message := Message{ID: "notification-" + id.String(), Subject: email.Title, Text: email.Text, Link: uc.webURL + email.Link}
	if err := uc.mailer.Send(ctx, to, message); err != nil {
		return err
	}
	count("Sent")
	slog.InfoContext(ctx, "Notification emailed", "notificationId", id.String(), "kind", string(email.Kind))
	return uc.repo.MarkEmailed(ctx, id, uc.now())
}

// DeleteOld deletes the Notifications that were kept long enough.
func (uc *EmailUsecase) DeleteOld(ctx context.Context) error {
	deleted, err := uc.repo.DeleteOlderThan(ctx, uc.now().Add(-Retention))
	if err != nil {
		return err
	}
	slog.InfoContext(ctx, "Old Notifications deleted", "count", deleted)
	return nil
}
