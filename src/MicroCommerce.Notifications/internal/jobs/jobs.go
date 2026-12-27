// Package jobs runs what has to survive restarts and outages: sending emails and deleting old Notifications. Temporal
// keeps track of both.
package jobs

import (
	"context"
	"errors"
	"fmt"
	"log/slog"
	"time"

	"github.com/google/uuid"
	"go.temporal.io/api/enums/v1"
	"go.temporal.io/api/serviceerror"
	"go.temporal.io/sdk/client"
	temporalotel "go.temporal.io/sdk/contrib/opentelemetry"
	"go.temporal.io/sdk/interceptor"
	"go.temporal.io/sdk/log"
	"go.temporal.io/sdk/temporal"
	"go.temporal.io/sdk/worker"
	"go.temporal.io/sdk/workflow"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
	"github.com/baotoq/micro-commerce/notifications/internal/conf"
)

const (
	taskQueue = "notifications"
	// giveUpAfter is how long an email is tried (019 FR-006).
	giveUpAfter = 24 * time.Hour
	cleanupID   = "notifications-cleanup"
)

// NewClient doesn't connect yet: it does when it is first used.
func NewClient(c *conf.Data_Temporal) (client.Client, error) {
	tracing, err := temporalotel.NewTracingInterceptor(temporalotel.TracerOptions{})
	if err != nil {
		return nil, err
	}
	return client.NewLazyClient(client.Options{
		HostPort:     c.Address,
		Namespace:    c.Namespace,
		Interceptors: []interceptor.ClientInterceptor{tracing},
		Logger:       log.NewStructuredLogger(slog.Default()),
	})
}

// EmailNotification emails one Notification, trying again until the email service accepts it.
func EmailNotification(ctx workflow.Context, id uuid.UUID) error {
	ctx = workflow.WithActivityOptions(ctx, workflow.ActivityOptions{
		StartToCloseTimeout:    30 * time.Second,
		ScheduleToCloseTimeout: giveUpAfter,
		RetryPolicy:            &temporal.RetryPolicy{InitialInterval: 5 * time.Second, BackoffCoefficient: 2, MaximumInterval: 10 * time.Minute},
	})
	return workflow.ExecuteActivity(ctx, (*activities).SendEmail, id).Get(ctx, nil)
}

// DeleteOldNotifications runs once a day.
func DeleteOldNotifications(ctx workflow.Context) error {
	ctx = workflow.WithActivityOptions(ctx, workflow.ActivityOptions{StartToCloseTimeout: 5 * time.Minute, ScheduleToCloseTimeout: 12 * time.Hour})
	return workflow.ExecuteActivity(ctx, (*activities).DeleteOld).Get(ctx, nil)
}

type activities struct{ emails *biz.EmailUsecase }

func (a *activities) SendEmail(ctx context.Context, id uuid.UUID) error {
	return a.emails.Send(ctx, id)
}

func (a *activities) DeleteOld(ctx context.Context) error { return a.emails.DeleteOld(ctx) }

// Emails starts the workflow that emails a Notification.
type Emails struct{ temporal client.Client }

func NewEmails(c client.Client) *Emails { return &Emails{temporal: c} }

// Start does nothing when the Notification is already being emailed, or was.
func (e *Emails) Start(ctx context.Context, id uuid.UUID) error {
	_, err := e.temporal.ExecuteWorkflow(ctx, client.StartWorkflowOptions{
		ID:                    "notification-email-" + id.String(),
		TaskQueue:             taskQueue,
		WorkflowIDReusePolicy: enums.WORKFLOW_ID_REUSE_POLICY_REJECT_DUPLICATE,
	}, EmailNotification, id)
	var started *serviceerror.WorkflowExecutionAlreadyStarted
	if err != nil && !errors.As(err, &started) {
		return fmt.Errorf("start email: %w", err)
	}
	return nil
}

// StartWorker runs the workflows here and has old Notifications deleted every day. Stop the worker it returns.
func StartWorker(ctx context.Context, c client.Client, emails *biz.EmailUsecase) (worker.Worker, error) {
	_, err := c.ScheduleClient().Create(ctx, client.ScheduleOptions{
		ID:     cleanupID,
		Spec:   client.ScheduleSpec{Intervals: []client.ScheduleIntervalSpec{{Every: 24 * time.Hour}}},
		Action: &client.ScheduleWorkflowAction{ID: cleanupID, Workflow: DeleteOldNotifications, TaskQueue: taskQueue},
	})
	if err != nil && !errors.Is(err, temporal.ErrScheduleAlreadyRunning) {
		return nil, fmt.Errorf("schedule cleanup: %w", err)
	}

	w := worker.New(c, taskQueue, worker.Options{})
	w.RegisterWorkflow(EmailNotification)
	w.RegisterWorkflow(DeleteOldNotifications)
	w.RegisterActivity(&activities{emails: emails})
	if err := w.Start(); err != nil {
		return nil, fmt.Errorf("start worker: %w", err)
	}
	return w, nil
}
