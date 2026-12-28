package data

import (
	"context"
	_ "embed"
	"errors"
	"fmt"
	htmltemplate "html/template"
	texttemplate "text/template"
	"time"

	"github.com/wneessen/go-mail"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
)

var (
	//go:embed email.html
	htmlSource string
	htmlBody   = htmltemplate.Must(htmltemplate.New("html").Parse(htmlSource))
	textBody   = texttemplate.Must(texttemplate.New("text").Parse("{{.Text}}\n\nSee it on MicroCommerce: {{.Link}}\n"))
)

// SMTP sends emails through an SMTP server.
type SMTP struct {
	client *mail.Client
	from   string
}

func NewSMTP(c *conf.Data_SMTP) (*SMTP, error) {
	// Encrypted whenever the server offers it. Mailpit, which catches the emails locally, doesn't.
	client, err := mail.NewClient(c.Host, mail.WithPort(int(c.Port)), mail.WithTLSPolicy(mail.TLSOpportunistic), mail.WithTimeout(10*time.Second))
	if err != nil {
		return nil, fmt.Errorf("email service: %w", err)
	}
	return &SMTP{client: client, from: c.From}, nil
}

func (s *SMTP) Send(ctx context.Context, to string, m biz.Message) error {
	msg := mail.NewMsg()
	if err := msg.FromFormat("MicroCommerce", s.from); err != nil {
		return fmt.Errorf("sender address: %w", err)
	}
	if err := msg.To(to); err != nil {
		return errors.New("the Account's email address isn't valid")
	}
	msg.Subject(m.Subject)
	msg.SetDate()
	msg.SetMessageIDWithValue(m.ID + "@micro-commerce")
	// Keeps out-of-office replies away.
	msg.SetGenHeader("Auto-Submitted", "auto-generated")
	if err := msg.SetBodyTextTemplate(textBody, m); err != nil {
		return fmt.Errorf("write email: %w", err)
	}
	if err := msg.AddAlternativeHTMLTemplate(htmlBody, m); err != nil {
		return fmt.Errorf("write email: %w", err)
	}

	if err := s.client.DialAndSendWithContext(ctx, msg); err != nil {
		var refused *mail.SendError
		if errors.As(err, &refused) {
			// Its own text names the recipient.
			return fmt.Errorf("the email service refused the email: %s", refused.Reason)
		}
		return fmt.Errorf("the email service can't be reached: %w", err)
	}
	return nil
}
