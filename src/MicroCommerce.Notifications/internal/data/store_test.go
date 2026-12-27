package data

import (
	"context"
	"errors"
	"os"
	"slices"
	"sync"
	"testing"
	"time"

	"github.com/google/uuid"
	"github.com/testcontainers/testcontainers-go"
	"github.com/testcontainers/testcontainers-go/modules/postgres"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
)

var now = time.Date(2027, 1, 1, 10, 0, 0, 0, time.UTC)

// The tests share one PostgreSQL, so each uses Accounts of its own.
var database struct {
	sync.Once
	container *postgres.PostgresContainer
	store     *Store
	err       error
}

func TestMain(m *testing.M) {
	code := m.Run()
	if database.store != nil {
		database.store.Close()
	}
	_ = testcontainers.TerminateContainer(database.container)
	os.Exit(code)
}

// open returns the store on a real PostgreSQL. Set -short to leave these tests out.
func open(t *testing.T) *Store {
	t.Helper()
	if testing.Short() {
		t.Skip("needs a container runtime")
	}
	database.Do(func() {
		ctx := context.Background()
		if database.container, database.err = postgres.Run(ctx, "postgres:18-alpine", postgres.BasicWaitStrategies()); database.err != nil {
			return
		}
		var url string
		if url, database.err = database.container.ConnectionString(ctx); database.err != nil {
			return
		}
		if database.store, database.err = OpenStore(ctx, url); database.err == nil {
			database.err = database.store.Migrate(ctx)
		}
	})
	if database.err != nil {
		t.Fatal(database.err)
	}
	return database.store
}

func draft(account uuid.UUID, kind biz.Kind, event string) biz.Draft {
	return biz.Draft{AccountID: account, EventID: event, Kind: kind, Title: event, Text: "text", Link: "/cart"}
}

func add(t *testing.T, d biz.Draft, at time.Time) (uuid.UUID, bool) {
	t.Helper()
	id, added, err := open(t).Add(t.Context(), d, at)
	if err != nil {
		t.Fatal(err)
	}
	return id, added
}

func pending(t *testing.T, id uuid.UUID, at time.Time) bool {
	t.Helper()
	_, yes, err := open(t).PendingEmail(t.Context(), id, at)
	if err != nil {
		t.Fatal(err)
	}
	return yes
}

// reminder returns one with 5 minutes left, and the news that its Checkout was paid.
func reminder() (due, paid biz.Draft) {
	account, checkout, deadline := uuid.New(), uuid.New(), now.Add(5*time.Minute)
	due, paid = draft(account, biz.CheckoutPaymentDue, "due"), draft(account, biz.CheckoutPaid, "paid")
	due.CheckoutID, due.RelevantUntil, paid.CheckoutID = &checkout, &deadline, &checkout
	return due, paid
}

func TestMigratingAgainChangesNothing(t *testing.T) {
	s := open(t)
	if err := s.Migrate(t.Context()); err != nil {
		t.Fatal(err)
	}
}

// 019 SC-003
func TestAnEventThatArrivesManyTimesAtOnceIsSavedOnce(t *testing.T) {
	s := open(t)
	account := uuid.New()
	var wg sync.WaitGroup
	ids := make([]uuid.UUID, 10)
	added := make([]bool, 10)
	for i := range ids {
		wg.Go(func() {
			var err error
			if ids[i], added[i], err = s.Add(t.Context(), draft(account, biz.CheckoutPaid, "e"), now); err != nil {
				t.Error(err)
			}
		})
	}
	wg.Wait()
	if slices.Contains(ids, uuid.Nil) || len(slices.Compact(ids)) != 1 {
		t.Errorf("got the IDs %v", ids)
	}
	slices.SortFunc(added, func(a, b bool) int {
		if a == b {
			return 0
		}
		return map[bool]int{true: -1, false: 1}[a]
	})
	if !added[0] || added[1] {
		t.Errorf("added: %v", added)
	}
}

func TestAnAccountSeesOnlyItsOwnNewestFirstByPage(t *testing.T) {
	s := open(t)
	alice, bob := uuid.New(), uuid.New()
	for i, event := range []string{"first", "second", "third"} {
		add(t, draft(alice, biz.CheckoutPaid, event), now.Add(time.Duration(i)*time.Minute))
	}
	add(t, draft(bob, biz.CheckoutPaid, "first"), now)

	page, err := s.List(t.Context(), alice, 1, 2)
	if err != nil {
		t.Fatal(err)
	}
	if page.Total != 3 || page.Unread != 3 || len(page.Items) != 2 || page.Items[0].Title != "third" || page.Items[1].Title != "second" {
		t.Errorf("got %+v", page)
	}
	if page, _ = s.List(t.Context(), alice, 2, 2); len(page.Items) != 1 || page.Items[0].Title != "first" {
		t.Errorf("page 2: got %+v", page)
	}
}

func TestReadingKeepsTheFirstTimeAndStaysWithinTheAccount(t *testing.T) {
	s := open(t)
	alice, bob := uuid.New(), uuid.New()
	one, _ := add(t, draft(alice, biz.CheckoutPaid, "one"), now)
	add(t, draft(alice, biz.CheckoutPaid, "two"), now)
	theirs, _ := add(t, draft(bob, biz.CheckoutPaid, "one"), now)

	if err := s.MarkRead(t.Context(), alice, theirs, now); !errors.Is(err, biz.ErrNotFound) {
		t.Errorf("Alice read Bob's: %v", err)
	}
	for _, at := range []time.Time{now, now.Add(time.Hour)} {
		if err := s.MarkRead(t.Context(), alice, one, at); err != nil {
			t.Fatal(err)
		}
	}
	page, _ := s.List(t.Context(), alice, 1, 10)
	i := slices.IndexFunc(page.Items, func(n biz.Notification) bool { return n.ID == one })
	if page.Unread != 1 || page.Items[i].ReadAt == nil || !page.Items[i].ReadAt.Equal(now) {
		t.Errorf("got %+v", page)
	}
	if err := s.MarkAllRead(t.Context(), alice, now); err != nil {
		t.Fatal(err)
	}
	if page, _ = s.List(t.Context(), alice, 1, 10); page.Unread != 0 {
		t.Errorf("%d are still unread", page.Unread)
	}
	if page, _ = s.List(t.Context(), bob, 1, 10); page.Unread != 1 {
		t.Error("Bob's was read too")
	}
}

// 019 FR-009
func TestAReminderThatComesTooLateIsNotSaved(t *testing.T) {
	due, paid := reminder()
	if id, _ := add(t, due, *due.RelevantUntil); id != uuid.Nil {
		t.Error("saved after the deadline")
	}

	add(t, paid, now)
	if id, _ := add(t, due, now); id != uuid.Nil {
		t.Error("saved after the payment")
	}
}

func TestAReminderIsNotEmailedOnceTheCheckoutIsPaid(t *testing.T) {
	due, paid := reminder()
	id, _ := add(t, due, now)
	if !pending(t, id, now) || pending(t, id, *due.RelevantUntil) {
		t.Error("it should be pending until the deadline")
	}

	paidID, _ := add(t, paid, now)
	if pending(t, id, now) {
		t.Error("the reminder is still pending")
	}
	if !pending(t, paidID, now) {
		t.Error("the payment is not")
	}
}

func TestAnEmailIsPendingUntilItIsSentOrTurnedOff(t *testing.T) {
	s := open(t)
	account := uuid.New()
	sent, _ := add(t, draft(account, biz.CheckoutPaid, "sent"), now)
	if err := s.MarkEmailed(t.Context(), sent, now); err != nil {
		t.Fatal(err)
	}
	if pending(t, sent, now) {
		t.Error("pending after it was sent")
	}

	due, _ := add(t, draft(account, biz.CheckoutPaymentDue, "due"), now)
	for range 2 {
		if err := s.SetEmail(t.Context(), account, biz.CheckoutPaymentDue, false); err != nil {
			t.Fatal(err)
		}
	}
	if kinds, err := s.OptOuts(t.Context(), account); err != nil || len(kinds) != 1 || pending(t, due, now) {
		t.Errorf("turned off %v, %v", kinds, err)
	}
	if err := s.SetEmail(t.Context(), account, biz.CheckoutPaymentDue, true); err != nil || !pending(t, due, now) {
		t.Errorf("not pending after it was turned on again: %v", err)
	}
}

func TestOldNotificationsAreDeleted(t *testing.T) {
	s := open(t)
	account := uuid.New()
	add(t, draft(account, biz.CheckoutPaid, "old"), now.AddDate(-1, 0, 0))
	add(t, draft(account, biz.CheckoutPaid, "new"), now)
	if deleted, err := s.DeleteOlderThan(t.Context(), now.AddDate(0, 0, -90)); err != nil || deleted != 1 {
		t.Errorf("deleted %d, %v", deleted, err)
	}
	if page, _ := s.List(t.Context(), account, 1, 10); page.Total != 1 || page.Items[0].Title != "new" {
		t.Errorf("got %+v", page)
	}
}

func TestEveryChangeIsHeard(t *testing.T) {
	s := open(t)
	ctx, stop := context.WithCancel(t.Context())
	listening, heard, ended := make(chan struct{}), make(chan uuid.UUID, 10), make(chan error, 1)
	go func() { ended <- s.Listen(ctx, func() { close(listening) }, func(a uuid.UUID) { heard <- a }) }()
	<-listening
	account := uuid.New()
	id, _ := add(t, draft(account, biz.CheckoutPaid, "e"), now)
	add(t, draft(account, biz.CheckoutPaid, "e"), now) // Already there: nothing changes.
	if err := s.MarkRead(ctx, account, id, now); err != nil {
		t.Fatal(err)
	}
	if err := s.MarkAllRead(ctx, account, now); err != nil {
		t.Fatal(err)
	}
	for i := range 3 {
		select {
		case got := <-heard:
			if got != account {
				t.Errorf("heard of %s", got)
			}
		case <-time.After(5 * time.Second):
			t.Fatalf("change %d wasn't heard", i+1)
		}
	}
	stop()
	if err := <-ended; !errors.Is(err, context.Canceled) {
		t.Errorf("got %v", err)
	}
}
