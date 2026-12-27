# Implementation Plan: Checkout Payment

**Date**: 2026-12-27 | **Spec**: [spec.md](./spec.md) | **Contract**: [contracts/http-api.md](./contracts/http-api.md)

## Summary

A Buyer pays a placed Checkout at a simulated payment provider. The provider reports the result to a signed
HTTP route, and only that makes a Checkout Paid. Money that can't count is refunded by a durable workflow.
No new package is needed.

## Decisions

- **R1. The Checkout owns its Payment Attempts and Refunds.** "At most one attempt succeeds" and "Paid or
  Expired, never both" involve all three, so they change in one transaction. A version on the Checkout is the
  concurrency token: when expiry and a confirmation meet, the loser reads again and decides from what is there.
- **R2. The deadline decides, not the expiry.** A confirmation from `ExpiresAt` on is late, even if the
  workflow hasn't expired the Checkout yet. Its stock is only held a few minutes longer and may be sold by then.
- **R3. The provider is a contract.** `IPaymentProvider` (`StartAsync`, `RefundAsync`) and
  `POST /payments/confirmations` are all the Marketplace knows. A real provider needs its own adapter for
  both. The body is signed with HMAC-SHA256 and a shared key.
- **R4. The provider is asked first when an attempt starts.** If it can't be reached, nothing changed. If
  saving fails afterwards, nobody learns the address of the page it opened.
- **R5. A confirmation is recorded, then acted on.** Recording it twice changes nothing, and both follow-ups
  can be started twice: a signal to `CheckoutWorkflow`, which consumes the stock (007), or a `RefundWorkflow`.
  When a follow-up can't be started, the answer is a 503 and the provider sends the confirmation again.
- **R6. A lost signal is found.** Expiring refuses a Paid Checkout and says so, and the workflow then consumes
  the stock instead of releasing it.
- **R7. Refunds.** `RefundWorkflow` (ID `refund-{id}`) asks the provider without a limit until it accepts. The
  Refund's ID is the idempotency key, and a unique index allows one Refund per attempt.
- **R8. The simulated provider lives in Temporal.** Each payment is a workflow that waits for a decision and
  then confirms over HTTP, as late and as often as asked. It survives restarts without a schema of its own,
  and an architecture test keeps it away from the Marketplace's data.
- **R9. Where it exists.** `SimulatedProvider:Enabled` is on in Development and off otherwise; then its
  routes and worker aren't registered and starting an attempt gives a 503. The chart for the local cluster
  (031) turns it on by name, because that cluster is only for development.

## Data model

| Table in `buying` | Key | Notes |
|-------------------|-----|-------|
| `checkouts` | | gains `version`; status can be `Paid` |
| `payment_attempts` | `id` | Checkout, status, what the provider received and when |
| `refunds` | `id` | Checkout, attempt (unique), amount, cause, requested and completed times |

Configuration: `Payments:ConfirmationKey` (the AppHost generates it; without one, a random key keeps the route
closed), `SimulatedProvider:Enabled` and `SimulatedProvider:ConfirmationUrl`.

## Constitution Check

| Principle | Result |
|-----------|--------|
| I. Language | Payment provider joins the glossary; Refund names all its causes. ✅ |
| II. Domain | The rules are in `Checkout`. One aggregate per transaction. ✅ |
| III. Tests | Unit, functional over real HTTP, an AppHost test with a restart, browser journeys. ✅ |
| IV. Security | The Account comes from the token. Confirmations are public but signed. The simulated provider's page is public to whoever has the attempt's ID, and off outside development. ✅ |
| V. Durable | Expiry, Refunds and late confirmations are workflows; every step can repeat. ✅ |
| VI. Observable | Logs carry IDs, results and refunded amounts. No card data exists. ✅ |
| VII. Simplicity | No package, no outbox, no table for the simulation. ✅ |
