-- Up Migration

CREATE TABLE payments (
    order_id   uuid PRIMARY KEY,
    account_id uuid NOT NULL,
    amount     bigint NOT NULL CHECK (amount > 0),
    deadline   timestamptz NOT NULL,
    opened_at  timestamptz NOT NULL,
    closed_at  timestamptz
);

CREATE TABLE payment_attempts (
    id              uuid PRIMARY KEY,
    order_id        uuid NOT NULL REFERENCES payments (order_id),
    status          text NOT NULL CHECK (status IN ('InProgress', 'Succeeded', 'Failed', 'Abandoned')),
    started_at      timestamptz NOT NULL,
    received_amount bigint,
    received_at     timestamptz
);
CREATE INDEX payment_attempts_order_id ON payment_attempts (order_id);
-- The database's own guard: at most one attempt succeeds, whatever races.
CREATE UNIQUE INDEX payment_attempts_one_succeeds ON payment_attempts (order_id) WHERE status = 'Succeeded';

CREATE TABLE refunds (
    id           uuid PRIMARY KEY,
    order_id     uuid NOT NULL REFERENCES payments (order_id),
    -- Unique: an attempt's money is returned once.
    attempt_id   uuid NOT NULL UNIQUE REFERENCES payment_attempts (id),
    amount       bigint NOT NULL,
    cause        text NOT NULL CHECK (cause IN ('TooLate', 'AlreadyPaid', 'WrongAmount', 'OrderCancelled')),
    requested_at timestamptz NOT NULL,
    completed_at timestamptz,
    -- When to ask the provider (again), and how often it was asked in vain.
    next_try_at  timestamptz NOT NULL,
    tries        integer NOT NULL DEFAULT 0,
    trace        jsonb NOT NULL
);
CREATE INDEX refunds_order_id ON refunds (order_id);
CREATE INDEX refunds_requested_at ON refunds (requested_at DESC, id DESC);
CREATE INDEX refunds_open ON refunds (next_try_at) WHERE completed_at IS NULL;

-- Events that are saved together with the change they announce. A row is deleted once the message broker has it.
CREATE TABLE outbox (
    id      bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    topic   text NOT NULL,
    payload jsonb NOT NULL,
    trace   jsonb NOT NULL
);
