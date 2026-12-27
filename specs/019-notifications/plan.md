# Implementation Plan: Notifications

**Date**: 2026-12-27 | **Spec**: [spec.md](spec.md)

## Summary

A new service, written in Go with Kratos v3, listens to events from the API. It stores one Notification per event, tells
the open web app about it, and sends the email from a Temporal workflow. The API only publishes events and doesn't know
the service.

```text
API (Temporal activity) ─▶ Dapr pub/sub ─▶ notifications ─▶ PostgreSQL (schema notifications) ─▶ live stream ─▶ bell
                                                         └▶ Temporal ─▶ address from Keycloak ─▶ SMTP (Mailpit)
```

## Scope

Built for the events that exist: 5 minutes left to pay, Checkout Paid or Expired, Refund complete, Product Removed, and a
Flash Sale on a Product in the Cart. Orders, Returns, Payouts and suspending a Merchant don't exist yet. Each adds one event
and one entry in `internal/biz/event.go`.

It runs with `aspire run`, in the tests, and on the cluster with two copies. A copy hears of every change through
PostgreSQL, whichever copy received the event, so it doesn't matter which one holds a browser's stream.

## Technical Context

**Language**: Go 1.27, versions pinned in `go.mod`.

**Primary Dependencies**: Kratos v3 (HTTP server, configuration, middleware), protobuf with buf, pgx, goose for
migrations, the Temporal Go SDK, go-oidc, go-mail and OpenTelemetry. For the AppHost, `Aspire.Hosting.Go` and the Mailpit image.

**Testing**: Go tests, mostly integration. The integration tests run the whole service against PostgreSQL,
Temporal, Keycloak and Mailpit in containers (Testcontainers), wired as in production and with the dev realm. Functional tests for what the
API publishes, an integration test from Checkout to email, and browser tests for the bell.

## Decisions

- **The API is defined in protobuf** ([notifications.proto](../../src/MicroCommerce.Notifications/api/notifications/v1/notifications.proto))
  and Kratos generates its HTTP side. Responses are JSON and errors are ProblemDetails, as the API's are.
- **Kratos' project layout**: `api`, `cmd`, `configs` and `internal/{biz,conf,data,server,service}`. Left out of its template,
  because nothing needs them: gRPC, Ent, Wire and the sample. The parts are wired by hand in `cmd/server/main.go`.
- **Events are published from Temporal activities**, so one is not lost when the API stops, and an outage of the broker or of
  this service delays no Checkout (FR-006).
- **One event, one Notification**: the event's id is unique per Account in the database, and the email workflow's id comes from the
  Notification. Duplicates end there (FR-002). An SMTP server that takes an email and dies before it answers can still get it twice.
- **An outdated reminder is dropped** when it arrives after the Checkout's deadline, and the API sends none for a Checkout
  that is no longer awaiting payment (FR-009).
- **Emails are retried for 24 hours** by the workflow. It reads the preference and the verified address when it sends, so
  neither is stored here or in workflow history (FR-007).
- **A stream, not polling**: the bell keeps one connection that only says that something changed, and then reads the list again. It ends
  with the access token, and the web app reconnects with a new one.
- **Its own Keycloak client** may only read Accounts (`view-users`).
- **A schema, not a database**, of its own in the PostgreSQL the Marketplace has. Only this service reads it.

## Constitution Check

| Principle | Check | Result |
|-----------|-------|--------|
| **I. Ubiquitous Language** | Notification and Email preference join `CONTEXT.md`. | Pass |
| **II. Domain-Centred Design** | The rules are in `internal/biz`, which knows no framework. Areas meet only through events. | Pass |
| **III. Test-First, Fast and Isolated** | Every operation is tested for success and for refusal. | Pass |
| **IV. Secure by Default** | Every operation needs a token, events need the sidecar's. The Account comes from the token. | Pass |
| **V. Durable and Idempotent** | Emails and the 90-day deletion are workflows. Delivering twice does nothing more. | Pass |
| **VI. Observable Behaviour** | Traces, metrics, logs and health. No address in any of them. `ILogger<T>` is for .NET; Go uses `slog`. | Amendment |
| **VII. Simplicity and Deliberate Dependencies** | The owner chose Go and Kratos v3. Go versions can't be in `Directory.Packages.props`. | Amendment |
| **Technology Constraints** | Go, Kratos and Mailpit weren't in the approved stack. | Amendment 1.13.0 in this change |
