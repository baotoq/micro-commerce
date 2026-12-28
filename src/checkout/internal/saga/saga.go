// Package saga sees an Order through what takes minutes or has to survive a crash (037, "The purchase"). Temporal keeps
// track of each step, and repeats it until it works.
package saga

import (
	"context"
	"errors"
	"fmt"
	"time"

	"github.com/google/uuid"
	"go.opentelemetry.io/otel/propagation"
	"go.opentelemetry.io/otel/trace"
	"go.temporal.io/api/enums/v1"
	"go.temporal.io/api/serviceerror"
	"go.temporal.io/sdk/client"
	temporalotel "go.temporal.io/sdk/contrib/opentelemetry"
	"go.temporal.io/sdk/temporal"
	"go.temporal.io/sdk/worker"
	"go.temporal.io/sdk/workflow"

	"github.com/baotoq/micro-commerce/checkout/internal/biz"
)

const (
	taskQueue = "checkout"

	// reminderLead is how long before the payment window closes the Buyer is reminded.
	reminderLead = 5 * time.Minute
	// closeLimit is how long Payment may be away when the payment window closes. The stock is held for longer than that.
	closeLimit = time.Minute
	// keepFor is how long after the payment window the stock stays held if this workflow can't end that, because Checkout or
	// Inventory is away. The hold that placing the Order takes is short, because then nothing else would end it.
	keepFor = 24 * time.Hour
	// longestPause is between two tries of a step, however long a service was away. Temporal's own grows to 100 seconds.
	longestPause = 10 * time.Second
	// saveLimit is by when the request that placed the Order has saved it and emptied the Cart, if all is well.
	saveLimit = 15 * time.Second
	// deliverLimit is how long an Admin waits. Saving is quick; only the news can take longer, and nobody waits for that.
	deliverLimit = 5 * time.Second

	paidSignal      = "paid"
	abandonedSignal = "abandoned"
)

// Placed is what the workflow has to know before the Order is saved. It names nobody and has no address, because Temporal
// keeps it.
type Placed struct {
	Order     uuid.UUID
	Account   uuid.UUID
	Total     int64
	ExpiresAt time.Time
}

// SeeThrough owns an Order's payment window and what follows. It starts just before the Order is saved, so an Order never
// exists without its timer, and the stock is released even if that save failed.
func SeeThrough(ctx workflow.Context, order Placed) error {
	var a *activities
	step := untilItWorks(ctx)

	var paid, abandoned bool
	workflow.Go(ctx, func(ctx workflow.Context) {
		waitForSignal(ctx, paidSignal)
		paid = true
	})
	workflow.Go(ctx, func(ctx workflow.Context) {
		waitForSignal(ctx, abandonedSignal)
		abandoned = true
	})

	// These go on by themselves: whatever happens to them, the payment window ends on time.
	opening, stopOpening := workflow.WithCancel(ctx)
	opened := openPayment(opening, order)
	workflow.Go(ctx, func(ctx workflow.Context) {
		remind(ctx, order, func() bool { return paid || abandoned })
	})
	// Workflows that began before this step existed go on without it.
	if workflow.GetVersion(ctx, "keep-stock", workflow.DefaultVersion, 1) == 1 {
		workflow.ExecuteActivity(step, a.KeepStock, order.Order, order.ExpiresAt.Add(keepFor))
	}
	emptied := workflow.NewBufferedChannel(ctx, 1)
	workflow.Go(ctx, func(ctx workflow.Context) {
		emptyCart(ctx, order)
		emptied.Close()
	})

	// A late start still ends on time.
	if err := waitUntil(ctx, order.ExpiresAt, func() bool { return paid || abandoned }); err != nil {
		return err
	}
	if !paid {
		// Payment decides whether the money came in time, and takes none for this Order from here on. Opening after closing
		// would let the Buyer pay a Cancelled Order.
		stopOpening()
		_ = opened.Get(ctx, nil)
		closePayment(ctx, order)
	}

	// An Order that was paid isn't cancelled, so one whose signal never came is still found here.
	var cancelled bool
	if !paid {
		if err := workflow.ExecuteActivity(step, a.Cancel, order.Order).Get(ctx, &cancelled); err != nil {
			return err
		}
	}
	if cancelled {
		return inOrder(step, func(ctx workflow.Context) workflow.Future {
			return workflow.ExecuteActivity(ctx, a.ReleaseStock, order.Order)
		},
			announce(order, biz.OrderCancelled))
	}
	if err := inOrder(step, func(ctx workflow.Context) workflow.Future {
		return workflow.ExecuteActivity(ctx, a.ConsumeStock, order.Order)
	},
		announce(order, biz.OrderPaid)); err != nil {
		return err
	}
	emptied.Receive(ctx, nil)
	return nil
}

// untilItWorks is for the steps that must happen, however long that takes.
func untilItWorks(ctx workflow.Context) workflow.Context {
	return workflow.WithActivityOptions(ctx, workflow.ActivityOptions{
		StartToCloseTimeout: 30 * time.Second,
		RetryPolicy:         &temporal.RetryPolicy{MaximumInterval: longestPause},
	})
}

// waitForSignal also links the Order's trace to that of whoever sent the signal. Paying is a click of its own, often minutes
// after the Order was placed, so it has its own trace, and what follows from it is in the Order's.
func waitForSignal(ctx workflow.Context, name string) {
	var sender propagation.MapCarrier
	workflow.GetSignalChannel(ctx, name).Receive(ctx, &sender)
	from := trace.SpanContextFromContext(propagation.TraceContext{}.Extract(context.Background(), sender))
	if span, ok := temporalotel.SpanFromWorkflowContext(ctx); ok && from.IsValid() {
		span.AddLink(trace.Link{SpanContext: from})
	}
}

func inOrder(ctx workflow.Context, steps ...func(workflow.Context) workflow.Future) error {
	for _, step := range steps {
		if err := step(ctx).Get(ctx, nil); err != nil {
			return err
		}
	}
	return nil
}

func announce(order Placed, topic biz.Topic) func(workflow.Context) workflow.Future {
	return func(ctx workflow.Context) workflow.Future {
		return workflow.ExecuteActivity(ctx, (*activities).Announce, order.Order, topic)
	}
}

func waitUntil(ctx workflow.Context, at time.Time, done func() bool) error {
	left := at.Sub(workflow.Now(ctx))
	if left <= 0 {
		return nil
	}
	_, err := workflow.AwaitWithTimeout(ctx, left, done)
	return err
}

// openPayment is tried for as long as the Buyer can pay: an Order can be placed while Payment is away.
func openPayment(ctx workflow.Context, order Placed) workflow.Future {
	left := order.ExpiresAt.Sub(workflow.Now(ctx))
	if left <= 0 {
		nothing, set := workflow.NewFuture(ctx)
		set.Set(nil, nil)
		return nothing
	}
	return workflow.ExecuteActivity(workflow.WithActivityOptions(ctx, workflow.ActivityOptions{
		StartToCloseTimeout:    10 * time.Second,
		ScheduleToCloseTimeout: left,
		// A call that is under way finishes first. One that waits for its next try ends at once.
		WaitForCancellation: true,
		RetryPolicy:         &temporal.RetryPolicy{MaximumInterval: 10 * time.Second},
	}), (*activities).OpenPayment, order)
}

// closePayment gives up after a while, because the stock can't wait for ever. If the Order was paid after all, the news of
// that brings the money back.
func closePayment(ctx workflow.Context, order Placed) {
	err := workflow.ExecuteActivity(workflow.WithActivityOptions(ctx, workflow.ActivityOptions{
		StartToCloseTimeout:    10 * time.Second,
		ScheduleToCloseTimeout: closeLimit,
		RetryPolicy:            &temporal.RetryPolicy{MaximumInterval: 5 * time.Second},
	}), (*activities).ClosePayment, order.Order).Get(ctx, nil)
	if err != nil {
		workflow.GetLogger(ctx).Warn("Payment stayed away when the payment window closed", "order", order.Order, "error", err)
	}
}

func remind(ctx workflow.Context, order Placed, over func() bool) {
	at := order.ExpiresAt.Add(-reminderLead)
	// A payment window this short needs no reminder.
	if !at.After(workflow.Now(ctx)) {
		return
	}
	if err := waitUntil(ctx, at, over); err != nil || over() {
		return
	}
	err := announce(order, biz.OrderPaymentDue)(workflow.WithActivityOptions(ctx, workflow.ActivityOptions{
		StartToCloseTimeout: 30 * time.Second, ScheduleToCloseTimeout: reminderLead,
	})).Get(ctx, nil)
	if err != nil {
		workflow.GetLogger(ctx).Warn("The Buyer wasn't reminded in time", "order", order.Order, "error", err)
	}
}

// emptyCart makes sure of what the request that placed the Order usually did itself. It gives up after a day.
func emptyCart(ctx workflow.Context, order Placed) {
	if err := workflow.Sleep(ctx, saveLimit); err != nil {
		return
	}
	err := workflow.ExecuteActivity(workflow.WithActivityOptions(ctx, workflow.ActivityOptions{
		StartToCloseTimeout: 10 * time.Second, ScheduleToCloseTimeout: 24 * time.Hour,
	}), (*activities).EmptyCart, order.Order).Get(ctx, nil)
	if err != nil {
		workflow.GetLogger(ctx).Warn("The Cart still has what was bought", "order", order.Order, "error", err)
	}
}

// Deliver marks a Paid Order as Delivered, then tells the Buyer.
func Deliver(ctx workflow.Context, order uuid.UUID) error {
	step := untilItWorks(ctx)
	return inOrder(step, func(ctx workflow.Context) workflow.Future {
		return workflow.ExecuteActivity(ctx, (*activities).MarkDelivered, order)
	},
		announce(Placed{Order: order}, biz.OrderDelivered))
}

// activities are the steps. Temporal can run each more than once, and none has a second effect.
type activities struct {
	checkout *biz.Checkout
	events   biz.Publisher
}

func (a *activities) OpenPayment(ctx context.Context, o Placed) error {
	return a.checkout.Payments.Open(ctx, o.Order, o.Account, o.Total, o.ExpiresAt)
}

// ClosePayment also marks the Order as Paid when it was paid just in time and the news of that isn't here yet.
func (a *activities) ClosePayment(ctx context.Context, order uuid.UUID) error {
	paidAt, err := a.checkout.Payments.Close(ctx, order)
	if err != nil || paidAt == nil {
		return err
	}
	_, err = a.checkout.MarkPaid(ctx, order, *paidAt)
	return err
}

func (a *activities) Cancel(ctx context.Context, order uuid.UUID) (bool, error) {
	return a.checkout.Cancel(ctx, order)
}

// KeepStock can come after the stock was released or sold. Then it changes nothing.
func (a *activities) KeepStock(ctx context.Context, order uuid.UUID, until time.Time) error {
	return a.checkout.Stock.Keep(ctx, order, until)
}

func (a *activities) ReleaseStock(ctx context.Context, order uuid.UUID) error {
	return a.checkout.Stock.Release(ctx, order)
}

func (a *activities) ConsumeStock(ctx context.Context, order uuid.UUID) error {
	return a.checkout.Stock.Consume(ctx, order)
}

// EmptyCart does nothing for an Order that was never saved: its Buyer still wants what is in the Cart.
func (a *activities) EmptyCart(ctx context.Context, id uuid.UUID) error {
	order, err := a.checkout.Orders.Get(ctx, id)
	if errors.Is(err, biz.ErrNotFound) {
		return nil
	}
	if err != nil {
		return err
	}
	return a.checkout.Carts.RemovePurchase(ctx, order)
}

func (a *activities) MarkDelivered(ctx context.Context, order uuid.UUID) error {
	err := a.checkout.MarkDelivered(ctx, order)
	if errors.Is(err, biz.ErrNotPaid) || errors.Is(err, biz.ErrNotFound) {
		return temporal.NewNonRetryableApplicationError(err.Error(), "refused", err)
	}
	return err
}

// Announce says nothing when the news isn't true, such as of an Order that was never saved.
func (a *activities) Announce(ctx context.Context, id uuid.UUID, topic biz.Topic) error {
	order, err := a.checkout.Orders.Get(ctx, id)
	if errors.Is(err, biz.ErrNotFound) {
		return nil
	}
	if err != nil {
		return err
	}
	event, happened := order.Announce(topic)
	if !happened {
		return nil
	}
	return a.events.Publish(ctx, topic, event)
}

// StartWorker runs the workflows here. Stop the worker it returns.
func StartWorker(c client.Client, checkout *biz.Checkout, events biz.Publisher) (worker.Worker, error) {
	w := worker.New(c, taskQueue, worker.Options{})
	w.RegisterWorkflow(SeeThrough)
	w.RegisterWorkflow(Deliver)
	w.RegisterActivity(&activities{checkout: checkout, events: events})
	if err := w.Start(); err != nil {
		return nil, fmt.Errorf("start worker: %w", err)
	}
	return w, nil
}

// Sagas starts the workflows and tells them what happened.
type Sagas struct{ temporal client.Client }

// NewSagas takes the connection to Temporal.
func NewSagas(c client.Client) *Sagas { return &Sagas{temporal: c} }

func workflowID(order uuid.UUID) string { return "order-" + order.String() }

func (s *Sagas) Start(ctx context.Context, o biz.Order) error {
	_, err := s.temporal.ExecuteWorkflow(ctx, client.StartWorkflowOptions{ID: workflowID(o.ID), TaskQueue: taskQueue}, SeeThrough,
		Placed{Order: o.ID, Account: o.AccountID, Total: o.Total, ExpiresAt: o.ExpiresAt})
	if err != nil {
		return fmt.Errorf("start workflow: %w", err)
	}
	return nil
}

func (s *Sagas) Abandon(ctx context.Context, order uuid.UUID) error {
	return s.signal(ctx, order, abandonedSignal)
}

func (s *Sagas) Paid(ctx context.Context, order uuid.UUID) error {
	return s.signal(ctx, order, paidSignal)
}

func (s *Sagas) signal(ctx context.Context, order uuid.UUID, name string) error {
	sender := propagation.MapCarrier{}
	propagation.TraceContext{}.Inject(ctx, sender)
	err := s.temporal.SignalWorkflow(ctx, workflowID(order), "", name, sender)
	var ended *serviceerror.NotFound
	if errors.As(err, &ended) {
		// It found out by itself and ended.
		return nil
	}
	if err != nil {
		return fmt.Errorf("signal workflow: %w", err)
	}
	return nil
}

func (s *Sagas) Deliver(ctx context.Context, order uuid.UUID) error {
	ctx, cancel := context.WithTimeout(ctx, deliverLimit)
	defer cancel()
	run, err := s.temporal.ExecuteWorkflow(ctx, client.StartWorkflowOptions{
		ID: "deliver-order-" + order.String(), TaskQueue: taskQueue,
		// Two Admins at once share one.
		WorkflowIDConflictPolicy: enums.WORKFLOW_ID_CONFLICT_POLICY_USE_EXISTING,
	}, Deliver, order)
	if err != nil {
		return fmt.Errorf("start workflow: %w", err)
	}
	return run.Get(ctx, nil)
}
