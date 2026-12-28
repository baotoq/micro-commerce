-- Up Migration

-- The books of the simulated payment provider. It stands in for another company, so the shop's tables and these never
-- refer to each other.
CREATE SCHEMA simulated_provider;

CREATE TABLE simulated_provider.payments (
    attempt_id  uuid PRIMARY KEY,
    amount      bigint NOT NULL,
    return_path text NOT NULL,
    closes_at   timestamptz NOT NULL,
    approved    boolean
);

-- What it still has to tell the shop.
CREATE TABLE simulated_provider.confirmations (
    id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    attempt_id  uuid NOT NULL REFERENCES simulated_provider.payments (attempt_id),
    due_at      timestamptz NOT NULL,
    gives_up_at timestamptz NOT NULL,
    trace       jsonb NOT NULL
);
CREATE INDEX confirmations_due_at ON simulated_provider.confirmations (due_at);

CREATE TABLE simulated_provider.refunds (
    id         uuid PRIMARY KEY,
    attempt_id uuid NOT NULL,
    amount     bigint NOT NULL
);
