// Package data reaches everything outside the service: its database, Keycloak and the email service.
package data

import (
	"context"
	"embed"
	"errors"
	"fmt"
	"io/fs"
	"time"

	"github.com/exaring/otelpgx"
	"github.com/google/uuid"
	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgxpool"
	"github.com/jackc/pgx/v5/stdlib"
	"github.com/pressly/goose/v3"
	"github.com/pressly/goose/v3/lock"

	"github.com/baotoq/micro-commerce/notifications/internal/biz"
)

//go:embed migrations/*.sql
var migrations embed.FS

// The PostgreSQL channel that carries the ID of an Account whose Notifications changed.
const channel = "notifications_changed"

// Store keeps Notifications and email preferences in the service's own PostgreSQL schema. No other service reads it, and
// it reads no other schema.
type Store struct {
	pool *pgxpool.Pool
}

// OpenStore prepares the connections. It doesn't connect yet.
func OpenStore(ctx context.Context, url string) (*Store, error) {
	config, err := pgxpool.ParseConfig(url)
	if err != nil {
		// The error could quote the password.
		return nil, errors.New("DATABASE_URL isn't a PostgreSQL address")
	}
	config.ConnConfig.Tracer = otelpgx.NewTracer(otelpgx.WithTrimSQLInSpanName(), otelpgx.WithDisableConnectionDetailsInAttributes())
	pool, err := pgxpool.NewWithConfig(ctx, config)
	if err != nil {
		return nil, fmt.Errorf("open database: %w", err)
	}
	return &Store{pool: pool}, nil
}

func (s *Store) Close() { s.pool.Close() }

func (s *Store) Ping(ctx context.Context) error { return s.pool.Ping(ctx) }

// Migrate brings the schema up to date. Several copies of the service may do so at once.
func (s *Store) Migrate(ctx context.Context) error {
	if _, err := s.pool.Exec(ctx, `CREATE SCHEMA IF NOT EXISTS notifications`); err != nil {
		return fmt.Errorf("create schema: %w", err)
	}
	db := stdlib.OpenDBFromPool(s.pool)
	defer db.Close()

	files, err := fs.Sub(migrations, "migrations")
	if err != nil {
		return err
	}
	locker, err := lock.NewPostgresSessionLocker()
	if err != nil {
		return err
	}
	provider, err := goose.NewProvider(goose.DialectPostgres, db, files,
		goose.WithTableName("notifications.goose_db_version"), goose.WithSessionLocker(locker))
	if err != nil {
		return fmt.Errorf("read migrations: %w", err)
	}
	if _, err := provider.Up(ctx); err != nil {
		return fmt.Errorf("migrate: %w", err)
	}
	return nil
}

// Add saves a Notification once per Account and event, and returns its ID each time. It returns uuid.Nil when the
// event is no longer worth telling: its time has passed, or the Checkout to pay is already paid or expired.
func (s *Store) Add(ctx context.Context, d biz.Draft, now time.Time) (id uuid.UUID, added bool, err error) {
	id, err = uuid.NewV7()
	if err != nil {
		return uuid.Nil, false, err
	}
	err = pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		tag, err := tx.Exec(ctx, `
			INSERT INTO notifications.notifications AS n (id, account_id, event_id, kind, title, text, link, checkout_id, relevant_until, created_at)
			SELECT $1, $2, $3, $4, $5, $6, $7, $8, $9::timestamptz, $10
			WHERE ($9::timestamptz IS NULL OR $9 > $10) AND NOT (`+overtaken("$4::text", "$8::uuid")+`)
			ON CONFLICT ON CONSTRAINT one_per_event DO NOTHING`,
			id, d.AccountID, d.EventID, d.Kind, d.Title, d.Text, d.Link, d.CheckoutID, d.RelevantUntil, now)
		if err != nil {
			return err
		}
		if added = tag.RowsAffected() == 1; added {
			return changed(ctx, tx, d.AccountID)
		}
		err = tx.QueryRow(ctx, `SELECT id FROM notifications.notifications WHERE account_id = $1 AND event_id = $2`, d.AccountID, d.EventID).Scan(&id)
		if errors.Is(err, pgx.ErrNoRows) {
			id, err = uuid.Nil, nil
		}
		return err
	})
	if err != nil {
		return uuid.Nil, false, fmt.Errorf("save notification: %w", err)
	}
	return id, added, nil
}

// overtaken is the SQL condition that a payment reminder came after the news that its Checkout was paid or expired.
func overtaken(kind, checkoutID string) string {
	return fmt.Sprintf(`%s = '%s' AND EXISTS (
		SELECT 1 FROM notifications.notifications later WHERE later.checkout_id = %s AND later.kind IN ('%s', '%s'))`,
		kind, biz.CheckoutPaymentDue, checkoutID, biz.CheckoutPaid, biz.CheckoutExpired)
}

// List returns a page of an Account's Notifications; the first page is 1.
func (s *Store) List(ctx context.Context, account uuid.UUID, page, size int) (biz.Page, error) {
	var result biz.Page
	err := s.pool.QueryRow(ctx, `
		SELECT count(*), count(*) FILTER (WHERE read_at IS NULL) FROM notifications.notifications WHERE account_id = $1`,
		account).Scan(&result.Total, &result.Unread)
	if err != nil {
		return biz.Page{}, fmt.Errorf("count notifications: %w", err)
	}
	rows, _ := s.pool.Query(ctx, `
		SELECT id, kind, title, text, link, created_at, read_at FROM notifications.notifications
		WHERE account_id = $1 ORDER BY created_at DESC, id DESC LIMIT $2 OFFSET $3`,
		account, size, int64(page-1)*int64(size))
	if result.Items, err = pgx.CollectRows(rows, pgx.RowToStructByPos[biz.Notification]); err != nil {
		return biz.Page{}, fmt.Errorf("list notifications: %w", err)
	}
	return result, nil
}

// MarkRead marks one of the Account's Notifications as read. Repeating it changes nothing.
func (s *Store) MarkRead(ctx context.Context, account, id uuid.UUID, now time.Time) error {
	return pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		tag, err := tx.Exec(ctx, `
			UPDATE notifications.notifications SET read_at = COALESCE(read_at, $3) WHERE id = $1 AND account_id = $2`, id, account, now)
		if err != nil {
			return fmt.Errorf("mark read: %w", err)
		}
		if tag.RowsAffected() == 0 {
			return biz.ErrNotFound
		}
		return changed(ctx, tx, account)
	})
}

// MarkAllRead marks everything the Account has as read.
func (s *Store) MarkAllRead(ctx context.Context, account uuid.UUID, now time.Time) error {
	return pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		if _, err := tx.Exec(ctx, `
			UPDATE notifications.notifications SET read_at = $2 WHERE account_id = $1 AND read_at IS NULL`, account, now); err != nil {
			return fmt.Errorf("mark all read: %w", err)
		}
		return changed(ctx, tx, account)
	})
}

// PendingEmail returns what to send for a Notification; false when there is nothing to send: it was emailed before,
// it is no longer relevant, or the Account doesn't want it by email.
func (s *Store) PendingEmail(ctx context.Context, id uuid.UUID, now time.Time) (biz.Email, bool, error) {
	rows, _ := s.pool.Query(ctx, `
		SELECT account_id, kind, title, text, link FROM notifications.notifications n
		WHERE id = $1 AND emailed_at IS NULL AND (relevant_until IS NULL OR relevant_until > $2)
			AND NOT (`+overtaken("n.kind", "n.checkout_id")+`)
			AND NOT EXISTS (SELECT 1 FROM notifications.email_opt_outs o WHERE o.account_id = n.account_id AND o.kind = n.kind)`, id, now)
	email, err := pgx.CollectExactlyOneRow(rows, pgx.RowToStructByPos[biz.Email])
	if errors.Is(err, pgx.ErrNoRows) {
		return biz.Email{}, false, nil
	}
	if err != nil {
		return biz.Email{}, false, fmt.Errorf("read pending email: %w", err)
	}
	return email, true, nil
}

func (s *Store) MarkEmailed(ctx context.Context, id uuid.UUID, now time.Time) error {
	if _, err := s.pool.Exec(ctx, `UPDATE notifications.notifications SET emailed_at = $2 WHERE id = $1`, id, now); err != nil {
		return fmt.Errorf("mark emailed: %w", err)
	}
	return nil
}

// OptOuts returns the kinds whose emails the Account turned off.
func (s *Store) OptOuts(ctx context.Context, account uuid.UUID) ([]biz.Kind, error) {
	rows, _ := s.pool.Query(ctx, `SELECT kind FROM notifications.email_opt_outs WHERE account_id = $1`, account)
	kinds, err := pgx.CollectRows(rows, pgx.RowTo[biz.Kind])
	if err != nil {
		return nil, fmt.Errorf("read email preferences: %w", err)
	}
	return kinds, nil
}

// SetEmail turns the emails of one kind on or off for an Account.
func (s *Store) SetEmail(ctx context.Context, account uuid.UUID, kind biz.Kind, on bool) error {
	sql := `INSERT INTO notifications.email_opt_outs (account_id, kind) VALUES ($1, $2) ON CONFLICT DO NOTHING`
	if on {
		sql = `DELETE FROM notifications.email_opt_outs WHERE account_id = $1 AND kind = $2`
	}
	if _, err := s.pool.Exec(ctx, sql, account, kind); err != nil {
		return fmt.Errorf("save email preference: %w", err)
	}
	return nil
}

// DeleteOlderThan deletes the Notifications created before a time, and returns how many there were.
func (s *Store) DeleteOlderThan(ctx context.Context, before time.Time) (int64, error) {
	tag, err := s.pool.Exec(ctx, `DELETE FROM notifications.notifications WHERE created_at < $1`, before)
	if err != nil {
		return 0, fmt.Errorf("delete old notifications: %w", err)
	}
	return tag.RowsAffected(), nil
}

// changed tells every copy of the service, once the transaction commits.
func changed(ctx context.Context, tx pgx.Tx, account uuid.UUID) error {
	if _, err := tx.Exec(ctx, `SELECT pg_notify($1, $2)`, channel, account.String()); err != nil {
		return fmt.Errorf("announce change: %w", err)
	}
	return nil
}

// Listen calls onChange for every Account whose Notifications change, whichever copy of the service changed them. It
// calls onListening once it hears everything from then on, and returns when the connection breaks or ctx ends.
func (s *Store) Listen(ctx context.Context, onListening func(), onChange func(account uuid.UUID)) error {
	pooled, err := s.pool.Acquire(ctx)
	if err != nil {
		return fmt.Errorf("listen: %w", err)
	}
	// Taken out of the pool, so that no other query gets a connection that listens.
	conn := pooled.Hijack()
	defer conn.Close(context.WithoutCancel(ctx))

	if _, err := conn.Exec(ctx, `LISTEN `+channel); err != nil {
		return fmt.Errorf("listen: %w", err)
	}
	onListening()
	for {
		n, err := conn.WaitForNotification(ctx)
		if err != nil {
			return fmt.Errorf("listen: %w", err)
		}
		if account, err := uuid.Parse(n.Payload); err == nil {
			onChange(account)
		}
	}
}
