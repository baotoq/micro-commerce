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

var (
	id      = uuid.MustParse("019b0000-0000-7000-8000-000000000001")
	account = uuid.MustParse("6f0c4f3e-2b1a-4d6e-9a51-0c8e1d7b2a10")
	now     = time.Date(2027, 1, 1, 10, 0, 0, 0, time.UTC)
)

type fakes struct {
	pending  bool
	address  string
	failures int
	sent     []biz.Message
	to       []string
	emailed  int
	before   time.Time
}

func (f *fakes) PendingEmail(context.Context, uuid.UUID, time.Time) (biz.Email, bool, error) {
	return biz.Email{AccountID: account, Kind: biz.CheckoutPaid, Title: "Payment received", Text: "Paid.", Link: "/checkouts/1"}, f.pending, nil
}

func (f *fakes) MarkEmailed(context.Context, uuid.UUID, time.Time) error {
	f.emailed++
	f.pending = false
	return nil
}

func (f *fakes) DeleteOlderThan(_ context.Context, before time.Time) (int64, error) {
	f.before = before
	return 1, nil
}

func (f *fakes) VerifiedEmail(context.Context, uuid.UUID) (string, error) { return f.address, nil }

func (f *fakes) Send(_ context.Context, to string, m biz.Message) error {
	if f.failures > 0 {
		f.failures--
		return errors.New("the email service is away")
	}
	f.to, f.sent = append(f.to, to), append(f.sent, m)
	return nil
}

// run executes a workflow on Temporal's test environment, which skips the waiting.
func run(t *testing.T, f *fakes, workflow any, args ...any) (took time.Duration, err error) {
	t.Helper()
	var suite testsuite.WorkflowTestSuite
	env := suite.NewTestWorkflowEnvironment()
	env.RegisterActivity(&activities{emails: biz.NewEmailUsecase(f, f, f, "http://localhost:5173/", func() time.Time { return now })})
	started := env.Now()
	env.ExecuteWorkflow(workflow, args...)
	if !env.IsWorkflowCompleted() {
		t.Fatal("the workflow didn't end")
	}
	return env.Now().Sub(started), env.GetWorkflowError()
}

func TestANotificationIsEmailedOnce(t *testing.T) {
	f := &fakes{pending: true, address: "buyer@micro-commerce.test"}

	for range 2 {
		if _, err := run(t, f, EmailNotification, id); err != nil {
			t.Fatal(err)
		}
	}

	want := biz.Message{ID: "notification-" + id.String(), Subject: "Payment received", Text: "Paid.", Link: "http://localhost:5173/checkouts/1"}
	if len(f.sent) != 1 || f.sent[0] != want || f.to[0] != "buyer@micro-commerce.test" || f.emailed != 1 {
		t.Errorf("sent %+v to %v, marked %d times", f.sent, f.to, f.emailed)
	}
}

// 019 US2 #2. Temporal's test environment stops after 10 tries; a server goes on until giveUpAfter.
func TestAnEmailWaitsForTheEmailServiceToRecover(t *testing.T) {
	f := &fakes{pending: true, address: "buyer@micro-commerce.test", failures: 9}

	took, err := run(t, f, EmailNotification, id)

	if err != nil || len(f.sent) != 1 || took < 30*time.Minute {
		t.Errorf("got %v after %s, sent %d", err, took, len(f.sent))
	}
}

func TestNothingIsSentWithoutAVerifiedAddressOrWhenNoLongerNeeded(t *testing.T) {
	for name, f := range map[string]*fakes{"no address": {pending: true}, "not needed": {address: "buyer@micro-commerce.test"}} {
		if _, err := run(t, f, EmailNotification, id); err != nil || len(f.sent) != 0 || f.emailed != 0 {
			t.Errorf("%s: got %v, sent %d", name, err, len(f.sent))
		}
	}
}

func TestOldNotificationsAreDeletedAfter90Days(t *testing.T) {
	f := &fakes{}
	if _, err := run(t, f, DeleteOldNotifications); err != nil {
		t.Fatal(err)
	}
	if want := now.AddDate(0, 0, -90); !f.before.Equal(want) {
		t.Errorf("deleted before %s, want %s", f.before, want)
	}
}
