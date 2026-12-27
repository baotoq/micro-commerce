package jobs

import (
	"context"
	"errors"
	"testing"
	"time"

	"github.com/google/uuid"
	"go.temporal.io/sdk/testsuite"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
)

// away is an email service that is away for a while. The rest of the emailing is tested on the whole service, in
// cmd/server; there nobody can wait for half an hour.
type away struct {
	biz.EmailRepo
	failures, sent int
}

func (a *away) PendingEmail(context.Context, uuid.UUID, time.Time) (biz.Email, bool, error) {
	return biz.Email{Title: "Payment received", Text: "Paid.", Link: "/cart"}, true, nil
}

func (a *away) MarkEmailed(context.Context, uuid.UUID, time.Time) error { return nil }

func (a *away) VerifiedEmail(context.Context, uuid.UUID) (string, error) {
	return "buyer@micro-commerce.test", nil
}

func (a *away) Send(context.Context, string, biz.Message) error {
	if a.failures > 0 {
		a.failures--
		return errors.New("the email service is away")
	}
	a.sent++
	return nil
}

// 019 US2 #2. Temporal's test environment skips the waiting, but stops after 10 tries; a server goes on until giveUpAfter.
func TestAnEmailWaitsForTheEmailServiceToRecover(t *testing.T) {
	mail := &away{failures: 9}
	var suite testsuite.WorkflowTestSuite
	env := suite.NewTestWorkflowEnvironment()
	env.RegisterActivity(&activities{emails: biz.NewEmailUsecase(mail, mail, mail, "http://localhost:5173", time.Now)})
	started := env.Now()

	env.ExecuteWorkflow(EmailNotification, uuid.New())

	if err, took := env.GetWorkflowError(), env.Now().Sub(started); err != nil || mail.sent != 1 || took < 30*time.Minute {
		t.Errorf("got %v after %s, sent %d", err, took, mail.sent)
	}
}
