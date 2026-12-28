package saga

import (
	"context"
	"errors"
	"slices"
	"sync"
	"testing"
	"time"

	"github.com/google/uuid"
	"go.opentelemetry.io/otel/metric/noop"
	"go.opentelemetry.io/otel/propagation"
	sdktrace "go.opentelemetry.io/otel/sdk/trace"
	"go.opentelemetry.io/otel/sdk/trace/tracetest"
	temporalotel "go.temporal.io/sdk/contrib/opentelemetry"
	"go.temporal.io/sdk/interceptor"
	"go.temporal.io/sdk/testsuite"
	"go.temporal.io/sdk/worker"

	"github.com/baotoq/micro-commerce/checkout/internal/biz"
)

// What happens when all is well is tested on the whole service, in cmd/server. Here is what takes minutes there, which
// Temporal's test environment skips. It tries a step once a second and stops after 10 tries; a real server goes on.

const window = 15 * time.Minute

var errAway = errors.New("away")

// shop plays everything around the workflow, and writes down what it is asked.
type shop struct {
	mu    sync.Mutex
	now   func() time.Time
	start time.Time
	order *biz.Order
	calls []string
	at    map[string]time.Duration
	// away is until when a call fails, from the start.
	away   map[string]time.Duration
	paidAt *time.Time
	// keptUntil is how long the stock is held, from the start.
	keptUntil time.Duration
}

func (s *shop) call(name string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	since := s.now().Sub(s.start)
	if since < s.away[name] {
		return errAway
	}
	s.calls = append(s.calls, name)
	s.at[name] = since
	return nil
}

func (s *shop) called(name string) bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	return slices.Contains(s.calls, name)
}

func (s *shop) Lines(context.Context, uuid.UUID) ([]biz.CartLine, error) { return nil, nil }

func (s *shop) RemovePurchase(context.Context, biz.Order) error { return s.call("empty cart") }

func (s *shop) Reserve(context.Context, biz.Order, time.Time) ([]biz.Shortfall, error) {
	return nil, nil
}

// Keep isn't among the calls, because it is made at the same time as others.
func (s *shop) Keep(_ context.Context, _ uuid.UUID, until time.Time) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.now().Sub(s.start) < s.away["keep"] {
		return errAway
	}
	s.keptUntil = until.Sub(s.start)
	return nil
}

func (s *shop) Release(context.Context, uuid.UUID) error { return s.call("release") }

func (s *shop) Consume(context.Context, uuid.UUID) error { return s.call("consume") }

func (s *shop) Open(context.Context, uuid.UUID, uuid.UUID, int64, time.Time) error {
	return s.call("open payment")
}

func (s *shop) Close(context.Context, uuid.UUID) (*time.Time, error) {
	return s.paidAt, s.call("close payment")
}

func (s *shop) Refund(context.Context, uuid.UUID) error { return s.call("refund") }

func (s *shop) Publish(_ context.Context, topic biz.Topic, _ biz.Event) error {
	return s.call(string(topic))
}

func (s *shop) Add(context.Context, biz.Order) error { return nil }

func (s *shop) Get(context.Context, uuid.UUID) (biz.Order, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.order == nil {
		return biz.Order{}, biz.ErrNotFound
	}
	return *s.order, nil
}

func (s *shop) List(context.Context, biz.Filter, int, int) ([]biz.Order, int, error) {
	return nil, 0, nil
}

func (s *shop) FindOpen(context.Context, uuid.UUID) (uuid.UUID, error) { return uuid.Nil, nil }

func (s *shop) Move(_ context.Context, _ uuid.UUID, from, to biz.Status, at time.Time) (biz.Status, bool, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.order == nil {
		return "", false, biz.ErrNotFound
	}
	changed := s.order.Status == from
	if changed {
		s.order.Status = to
	}
	if to == biz.Paid {
		s.order.PaidAt = &at
	}
	return s.order.Status, changed, nil
}

// seeThrough runs the workflow of an Order to its end. prepare can change what happens around it.
func seeThrough(t *testing.T, prepare func(s *shop, env *testsuite.TestWorkflowEnvironment)) *shop {
	t.Helper()
	var suite testsuite.WorkflowTestSuite
	env := suite.NewTestWorkflowEnvironment()
	started := env.Now()
	id := uuid.New()
	s := &shop{
		now: env.Now, start: started, at: map[string]time.Duration{}, away: map[string]time.Duration{},
		order: &biz.Order{ID: id, Status: biz.AwaitingPayment, ExpiresAt: started.Add(window)},
	}
	figures, err := biz.NewFigures(noop.Meter{})
	if err != nil {
		t.Fatal(err)
	}
	env.RegisterActivity(&activities{events: s, checkout: &biz.Checkout{Carts: s, Stock: s, Payments: s, Orders: s, Figures: figures, Now: env.Now}})
	prepare(s, env)

	env.ExecuteWorkflow(SeeThrough, Placed{Order: id, ExpiresAt: started.Add(window)})

	if err := env.GetWorkflowError(); !env.IsWorkflowCompleted() || err != nil {
		t.Fatalf("it didn't end well: %v", err)
	}
	return s
}

// pay does what the news of a payment does.
func pay(s *shop, env *testsuite.TestWorkflowEnvironment) func() {
	return func() {
		_, _, _ = s.Move(context.Background(), uuid.Nil, biz.AwaitingPayment, biz.Paid, env.Now())
		env.SignalWorkflow(paidSignal, nil)
	}
}

func want(t *testing.T, s *shop, calls ...string) {
	t.Helper()
	if !slices.Equal(s.calls, calls) {
		t.Errorf("got %q, want %q", s.calls, calls)
	}
}

func about(got, want time.Duration) bool { return got >= want && got < want+15*time.Second }

func TestAnUnpaidOrderIsRemindedOfThenCancelled(t *testing.T) {
	s := seeThrough(t, func(*shop, *testsuite.TestWorkflowEnvironment) {})

	want(t, s, "open payment", "empty cart", "order-payment-due", "close payment", "release", "order-cancelled")
	if !about(s.at["order-payment-due"], window-reminderLead) || !about(s.at["close payment"], window) {
		t.Errorf("got %v", s.at)
	}
}

func TestAPaidOrderIsNotRemindedOfAndDoesntWait(t *testing.T) {
	s := seeThrough(t, func(s *shop, env *testsuite.TestWorkflowEnvironment) {
		env.RegisterDelayedCallback(pay(s, env), time.Minute)
	})

	want(t, s, "open payment", "empty cart", "consume", "order-paid")
	if !about(s.at["consume"], time.Minute) {
		t.Errorf("got %v", s.at)
	}
}

// 042 FR-005
func TestAnOrderIsCancelledWhenPaymentStaysAway(t *testing.T) {
	s := seeThrough(t, func(s *shop, _ *testsuite.TestWorkflowEnvironment) {
		s.away["open payment"], s.away["close payment"] = time.Hour, time.Hour
	})

	want(t, s, "empty cart", "order-payment-due", "release", "order-cancelled")
	if after := s.at["release"] - window; after <= 0 || after > closeLimit+5*time.Second {
		t.Errorf("the stock came back %s after the payment window", after)
	}
}

func TestPaymentHasTheLastWord(t *testing.T) {
	s := seeThrough(t, func(s *shop, env *testsuite.TestWorkflowEnvironment) { s.paidAt = new(env.Now()) })

	want(t, s, "open payment", "empty cart", "order-payment-due", "close payment", "consume", "order-paid")
}

// 042 scenario 4: the service crashed after the stock was held, or another request was faster.
func TestTheStockOfAnOrderThatWasNeverSavedComesBack(t *testing.T) {
	crashed := seeThrough(t, func(s *shop, _ *testsuite.TestWorkflowEnvironment) { s.order = nil })
	want(t, crashed, "open payment", "close payment", "release")

	refused := seeThrough(t, func(s *shop, env *testsuite.TestWorkflowEnvironment) {
		s.order = nil
		env.RegisterDelayedCallback(func() { env.SignalWorkflow(abandonedSignal, nil) }, time.Second)
	})
	want(t, refused, "open payment", "close payment", "release")
	if !about(refused.at["release"], time.Second) {
		t.Errorf("it came back after %s", refused.at["release"])
	}
}

func TestAPaidOrderWaitsForInventoryTheBrokerAndCart(t *testing.T) {
	s := seeThrough(t, func(s *shop, env *testsuite.TestWorkflowEnvironment) {
		s.away["consume"], s.away["order-paid"], s.away["empty cart"] = 5*time.Second, 9*time.Second, 20*time.Second
		env.RegisterDelayedCallback(pay(s, env), time.Second)
	})

	want(t, s, "open payment", "consume", "order-paid", "empty cart")
}

// The last unit of a Paid Order must not be sold again while Inventory or Checkout is away.
func TestTheStockIsKeptUntilTheOrderIsSettled(t *testing.T) {
	s := seeThrough(t, func(s *shop, _ *testsuite.TestWorkflowEnvironment) { s.away["keep"] = 5 * time.Second })

	if s.keptUntil != window+keepFor {
		t.Errorf("it is kept for %s", s.keptUntil)
	}
}

// Once Inventory is back, the units must leave stock before somebody else can buy them.
func TestThePaidUnitsLeaveStockSoonAfterALongOutage(t *testing.T) {
	const outage = 35 * time.Second
	s := seeThrough(t, func(s *shop, env *testsuite.TestWorkflowEnvironment) {
		s.away["consume"] = outage
		env.RegisterDelayedCallback(pay(s, env), time.Second)
	})

	want(t, s, "open payment", "empty cart", "consume", "order-paid")
	if after := s.at["consume"] - outage; after > longestPause {
		t.Errorf("they left %s after Inventory was back", after)
	}
}

// 037 SR-006
func TestTheTraceOfAnOrderLeadsToThatOfItsPayment(t *testing.T) {
	spans := tracetest.NewSpanRecorder()
	tracer := sdktrace.NewTracerProvider(sdktrace.WithSpanProcessor(spans)).Tracer("")
	tracing, err := temporalotel.NewTracingInterceptor(temporalotel.TracerOptions{Tracer: tracer})
	if err != nil {
		t.Fatal(err)
	}
	paying, payment := tracer.Start(context.Background(), "the payment's news arrives")
	sender := propagation.MapCarrier{}
	propagation.TraceContext{}.Inject(paying, sender)

	seeThrough(t, func(s *shop, env *testsuite.TestWorkflowEnvironment) {
		env.SetWorkerOptions(worker.Options{Interceptors: []interceptor.WorkerInterceptor{tracing}})
		env.RegisterDelayedCallback(func() {
			_, _, _ = s.Move(context.Background(), uuid.Nil, biz.AwaitingPayment, biz.Paid, env.Now())
			env.SignalWorkflow(paidSignal, sender)
		}, time.Minute)
	})

	for _, span := range spans.Ended() {
		if span.Name() != "RunWorkflow:SeeThrough" {
			continue
		}
		links := span.Links()
		if len(links) != 1 || links[0].SpanContext.SpanID() != payment.SpanContext().SpanID() {
			t.Errorf("got the links %v, want one to the payment", links)
		}
		return
	}
	t.Error("the workflow has no span")
}

func TestOnlyAPaidOrderIsDelivered(t *testing.T) {
	for status, ok := range map[biz.Status]bool{biz.Paid: true, biz.AwaitingPayment: false, biz.Cancelled: false} {
		var suite testsuite.WorkflowTestSuite
		env := suite.NewTestWorkflowEnvironment()
		s := &shop{now: env.Now, start: env.Now(), at: map[string]time.Duration{}, order: &biz.Order{Status: status}}
		figures, _ := biz.NewFigures(noop.Meter{})
		env.RegisterActivity(&activities{events: s, checkout: &biz.Checkout{Orders: s, Figures: figures, Now: env.Now}})

		env.ExecuteWorkflow(Deliver, uuid.New())

		if err := env.GetWorkflowError(); (err == nil) != ok || s.called("order-delivered") != ok {
			t.Errorf("%s: got %v, told %q", status, err, s.calls)
		}
	}
}
