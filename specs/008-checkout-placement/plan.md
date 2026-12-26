# Implementation Plan: Buyer Cart, Stock Reservations and Checkout Placement

**Date**: 2026-12-27 | **Specs**: [006](../006-buyer-cart/spec.md), [007](../007-stock-reservations/spec.md) and [008](./spec.md) | **Contract**: [contracts/http-api.md](./contracts/http-api.md)

## Summary

One plan for three specs: a Cart is of no use without a Checkout, and Reservations have no caller
without one. Not built here, because nothing calls it yet:

- Confirming a Reservation (007 FR-006): with Payment, 009.
- Releasing or consuming one Merchant's lines (007 FR-007 in part, FR-008): with Orders, 010.
- Suspended Merchants (005 isn't built). `Visibility.VisibleToBuyers` is the one place for that rule, and
  Cart and placement already go through it.

A new **Buying** area (`BuyingDbContext`, schema `buying`) owns Carts and Checkouts. Catalog keeps owning
stock and gains Reservations. A Temporal workflow per Checkout owns the payment window. No new package
is needed: Temporal, EF Core and Vogen are already in the stack.

## Decisions

- **R1. Catalog contracts.** Buying reaches Catalog only through two in-process contracts:
  `ICatalogLookup` (what a Cart line needs) and `IStockReservations` (`Reserve`, `Release`). They take
  and return IDs and plain values. An architecture test keeps the areas off each other's DbContext.
- **R2. Reserving under a race.** `Reserve` locks the Variant rows in ID order in one transaction, then
  reads Availability and inserts. Buyers racing for the last unit run one after another, and two
  Checkouts that share Variants cannot deadlock. It never opens a second connection while it holds the
  locks, so a rush cannot exhaust the pool.
- **R3. Placement without an outbox.** The steps are: (1) check, (2) `Reserve` until the window plus a
  grace period, (3) start the workflow, (4) save the Checkout and the emptied Cart. A crash after 2 is
  covered by the Reservation's own deadline. A crash or failure after 3 is covered by the workflow: it
  releases the stock even when it finds no Checkout. So a Checkout never exists without its timer, and
  nothing needs a second message to be delivered. Buyers who lose the race never start a workflow.
- **R4. Workflow.** `CheckoutWorkflow` (ID `checkout-{id}`, task queue `buying`) waits for the stored
  `ExpiresAt` or a `PaymentWindowElapsed` signal, then runs `ExpireCheckout` and
  `ReleaseReservations`. Both are idempotent. The signal is how a failed save ends the workflow early,
  and how tests avoid a 15-minute wait. There is no HTTP route for it. History holds only the Checkout
  ID and the deadline (008 FR-015).
- **R5. One open Checkout per Account** is a partial unique index, so a double click cannot place two.
- **R6. Lapsed Reservations** stop counting by themselves (`HoldUntil > now`); there is no sweeper.
- **R7. Totals.** The Buyer sends the total it saw, Shipping Fees included.

## Data model

| Schema | Table | Key | Notes |
|--------|-------|-----|-------|
| `catalog` | `reservations` | `(checkout_id, variant_id)` | quantity, state, `hold_until`; no foreign key to the Variant, which a Merchant may edit away |
| `buying` | `carts` | `account_id` | `version` is the concurrency token |
| `buying` | `cart_lines` | `(account_id, variant_id)` | quantity, position |
| `buying` | `checkouts` | `id` | status, times, totals, address; partial unique index on `account_id` |
| `buying` | `checkout_merchants` | `(checkout_id, merchant_id)` | Shop name, subtotal, Shipping Fee |
| `buying` | `order_lines` | `(checkout_id, variant_id)` | frozen name, options, price, quantity |

Configuration: `Buying:PaymentWindow` (15 min), `Buying:ReservationGrace` (5 min), `Buying:ShippingFee`
(30,000).

## Constitution Check

| Principle | Result |
|-----------|--------|
| I. Language | Glossary terms only. No new terms. ✅ |
| II. Domain | Cart, Checkout and Reservation rules are in `MicroCommerce.Domain`. Areas talk through contracts. ⚠️ one deviation below |
| III. Tests | Unit, functional (real PostgreSQL and Temporal), an AppHost test with a restart, browser journeys, explicit speed checks. ✅ |
| IV. Security | Every route needs sign-in; the Account comes from the token. ✅ |
| V. Durable | The payment window is a Temporal timer; activities are idempotent. ✅ |
| VI. Observable | Logs carry IDs only. ✅ |
| VII. Simplicity | No outbox, no new package, no payment stub. ✅ |

## Complexity Tracking

| Deviation | Why | Rejected alternative |
|-----------|-----|----------------------|
| Placing saves two aggregates, Checkout and Cart, in one transaction | `CONTEXT.md` says a placed Checkout empties the Cart. The Cart's version is also what stops a Checkout from being placed from a Cart that another tab just changed | Emptying the Cart from an event could empty lines added after placement |
