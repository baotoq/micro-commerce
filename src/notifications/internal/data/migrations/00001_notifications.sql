-- +goose Up
CREATE TABLE notifications.notifications (
    id             uuid        PRIMARY KEY,
    account_id     uuid        NOT NULL,
    event_id       text        NOT NULL,
    kind           text        NOT NULL,
    title          text        NOT NULL,
    text           text        NOT NULL,
    link           text        NOT NULL,
    checkout_id    uuid,
    relevant_until timestamptz,
    created_at     timestamptz NOT NULL,
    read_at        timestamptz,
    emailed_at     timestamptz,
    -- Events can arrive more than once (019 FR-002).
    CONSTRAINT one_per_event UNIQUE (account_id, event_id)
);

CREATE INDEX newest_first ON notifications.notifications (account_id, created_at DESC, id DESC);
CREATE INDEX unread ON notifications.notifications (account_id) WHERE read_at IS NULL;
CREATE INDEX by_checkout ON notifications.notifications (checkout_id) WHERE checkout_id IS NOT NULL;
CREATE INDEX by_age ON notifications.notifications (created_at);

-- A row means that the Account turned the emails of this kind off.
CREATE TABLE notifications.email_opt_outs (
    account_id uuid NOT NULL,
    kind       text NOT NULL,
    PRIMARY KEY (account_id, kind)
);

-- +goose Down
DROP TABLE notifications.email_opt_outs;
DROP TABLE notifications.notifications;
