// Package data reaches everything outside the service: its database, the message broker and the shop's other services.
package data

import (
	"context"
	"embed"
	"errors"
	"fmt"
	"io/fs"
	"time"

	"github.com/google/uuid"
	"github.com/jackc/pgx/v5"
	"github.com/jackc/pgx/v5/pgconn"
	"github.com/jackc/pgx/v5/pgxpool"

	"github.com/baotoq/micro-commerce/chassis/postgres"
	"github.com/baotoq/micro-commerce/checkout/internal/biz"
)

//go:embed migrations/*.sql
var migrations embed.FS

const uniqueViolation = "23505"

// Store keeps the Orders in the service's own database.
type Store struct{ pool *pgxpool.Pool }

// OpenStore prepares the connections. It doesn't connect yet.
func OpenStore(ctx context.Context, url string) (*Store, error) {
	pool, err := postgres.Open(ctx, url)
	if err != nil {
		return nil, err
	}
	return &Store{pool: pool}, nil
}

func (s *Store) Close() { s.pool.Close() }

func (s *Store) Ping(ctx context.Context) error { return s.pool.Ping(ctx) }

// Migrate brings the tables up to date.
func (s *Store) Migrate(ctx context.Context) error {
	files, err := fs.Sub(migrations, "migrations")
	if err != nil {
		return err
	}
	return postgres.Migrate(ctx, s.pool, "checkout", files)
}

func (s *Store) Add(ctx context.Context, o biz.Order) error {
	err := pgx.BeginFunc(ctx, s.pool, func(tx pgx.Tx) error {
		_, err := tx.Exec(ctx, `
			INSERT INTO checkout.orders (id, account_id, status, placed_at, expires_at, recipient_name, phone, street, ward, province,
				items_total, shipping_fee, total)
			VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)`,
			o.ID, o.AccountID, o.Status, o.PlacedAt, o.ExpiresAt, o.Address.Recipient, o.Address.Phone, o.Address.Street, o.Address.Ward,
			o.Address.Province, o.ItemsTotal, o.ShippingFee, o.Total)
		if err != nil {
			return err
		}
		_, err = tx.CopyFrom(ctx, pgx.Identifier{"checkout", "order_lines"},
			[]string{"order_id", "position", "product_id", "product_name", "unit_price", "quantity"},
			pgx.CopyFromSlice(len(o.Lines), func(i int) ([]any, error) {
				l := o.Lines[i]
				return []any{o.ID, i, l.ProductID, l.Name, l.UnitPrice, l.Quantity}, nil
			}))
		return err
	})
	var refused *pgconn.PgError
	if errors.As(err, &refused) && refused.Code == uniqueViolation && refused.ConstraintName == "one_open_per_account" {
		return &biz.OrderOpenError{}
	}
	if err != nil {
		return fmt.Errorf("save order: %w", err)
	}
	return nil
}

const selectOrder = `
	SELECT id, account_id, status, placed_at, expires_at, paid_at, delivered_at, recipient_name, phone, street, ward, province,
		items_total, shipping_fee, total,
		(SELECT json_agg(json_build_object('productId', product_id, 'productName', product_name, 'unitPrice', unit_price, 'quantity', quantity)
			ORDER BY position) FROM checkout.order_lines WHERE order_id = orders.id)
	FROM checkout.orders`

func scanOrder(row pgx.CollectableRow) (o biz.Order, err error) {
	err = row.Scan(&o.ID, &o.AccountID, &o.Status, &o.PlacedAt, &o.ExpiresAt, &o.PaidAt, &o.DeliveredAt, &o.Address.Recipient, &o.Address.Phone,
		&o.Address.Street, &o.Address.Ward, &o.Address.Province, &o.ItemsTotal, &o.ShippingFee, &o.Total, &o.Lines)
	return o, err
}

func (s *Store) Get(ctx context.Context, id uuid.UUID) (biz.Order, error) {
	rows, _ := s.pool.Query(ctx, selectOrder+` WHERE id = $1`, id)
	order, err := pgx.CollectExactlyOneRow(rows, scanOrder)
	if errors.Is(err, pgx.ErrNoRows) {
		return biz.Order{}, biz.ErrNotFound
	}
	if err != nil {
		return biz.Order{}, fmt.Errorf("read order: %w", err)
	}
	return order, nil
}

// List returns a page, newest first, and how many there are on all pages. The first page is 1.
func (s *Store) List(ctx context.Context, f biz.Filter, page, size int) ([]biz.Order, int, error) {
	const matching = ` WHERE ($1::uuid = '00000000-0000-0000-0000-000000000000' OR account_id = $1) AND ($2::text = '' OR status = $2)`
	var total int
	if err := s.pool.QueryRow(ctx, `SELECT count(*) FROM checkout.orders`+matching, f.Account, f.Status).Scan(&total); err != nil {
		return nil, 0, fmt.Errorf("count orders: %w", err)
	}
	rows, _ := s.pool.Query(ctx, selectOrder+matching+` ORDER BY placed_at DESC, id DESC LIMIT $3 OFFSET $4`,
		f.Account, f.Status, size, int64(page-1)*int64(size))
	orders, err := pgx.CollectRows(rows, scanOrder)
	if err != nil {
		return nil, 0, fmt.Errorf("list orders: %w", err)
	}
	return orders, total, nil
}

func (s *Store) FindOpen(ctx context.Context, account uuid.UUID) (id uuid.UUID, err error) {
	err = s.pool.QueryRow(ctx, `SELECT id FROM checkout.orders WHERE account_id = $1 AND status = 'AwaitingPayment'`, account).Scan(&id)
	if errors.Is(err, pgx.ErrNoRows) {
		return uuid.Nil, nil
	}
	if err != nil {
		return uuid.Nil, fmt.Errorf("find open order: %w", err)
	}
	return id, nil
}

// Move needs no lock: whoever comes second finds the status changed, and changes nothing.
func (s *Store) Move(ctx context.Context, id uuid.UUID, from, to biz.Status, at time.Time) (now biz.Status, changed bool, err error) {
	tag, err := s.pool.Exec(ctx, `
		UPDATE checkout.orders SET status = $3,
			paid_at = CASE WHEN $3 = 'Paid' THEN $4 ELSE paid_at END,
			delivered_at = CASE WHEN $3 = 'Delivered' THEN $4 ELSE delivered_at END
		WHERE id = $1 AND status = $2`, id, from, to, at)
	if err != nil {
		return "", false, fmt.Errorf("change order: %w", err)
	}
	if tag.RowsAffected() == 1 {
		return to, true, nil
	}
	err = s.pool.QueryRow(ctx, `SELECT status FROM checkout.orders WHERE id = $1`, id).Scan(&now)
	if errors.Is(err, pgx.ErrNoRows) {
		return "", false, biz.ErrNotFound
	}
	if err != nil {
		return "", false, fmt.Errorf("read order: %w", err)
	}
	return now, false, nil
}
