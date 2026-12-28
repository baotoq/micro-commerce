-- +goose Up
CREATE TABLE checkout.orders (
    id             uuid        PRIMARY KEY,
    account_id     uuid        NOT NULL,
    status         text        NOT NULL CHECK (status IN ('AwaitingPayment', 'Paid', 'Delivered', 'Cancelled')),
    placed_at      timestamptz NOT NULL,
    expires_at     timestamptz NOT NULL,
    paid_at        timestamptz,
    delivered_at   timestamptz,
    recipient_name text        NOT NULL,
    phone          text        NOT NULL,
    street         text        NOT NULL,
    ward           text        NOT NULL,
    province       text        NOT NULL,
    items_total    bigint      NOT NULL,
    shipping_fee   bigint      NOT NULL,
    total          bigint      NOT NULL
);

-- An Account has at most one Order that awaits payment, whatever races (042 FR-004).
CREATE UNIQUE INDEX one_open_per_account ON checkout.orders (account_id) WHERE status = 'AwaitingPayment';
CREATE INDEX own_newest_first ON checkout.orders (account_id, placed_at DESC, id DESC);
CREATE INDEX newest_first ON checkout.orders (placed_at DESC, id DESC);

CREATE TABLE checkout.order_lines (
    order_id     uuid    NOT NULL REFERENCES checkout.orders ON DELETE CASCADE,
    position     integer NOT NULL,
    product_id   uuid    NOT NULL,
    product_name text    NOT NULL,
    unit_price   bigint  NOT NULL,
    quantity     integer NOT NULL,
    PRIMARY KEY (order_id, position)
);

-- +goose Down
DROP TABLE checkout.order_lines;
DROP TABLE checkout.orders;
