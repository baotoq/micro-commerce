-- +goose Up
-- The shop has Orders in place of Checkouts, and new kinds. What is here is sample data, and its links are dead.
DELETE FROM notifications.notifications;
DELETE FROM notifications.email_opt_outs;
ALTER TABLE notifications.notifications RENAME COLUMN checkout_id TO order_id;
ALTER INDEX notifications.by_checkout RENAME TO by_order;

-- +goose Down
ALTER INDEX notifications.by_order RENAME TO by_checkout;
ALTER TABLE notifications.notifications RENAME COLUMN order_id TO checkout_id;
