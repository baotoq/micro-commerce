# Implementation Plan: Vouchers and Flash Sales

**Date**: 2026-12-27 | **Spec**: [spec.md](./spec.md) | **Contract**: [contracts/http-api.md](./contracts/http-api.md)

## Summary

Built in two steps: Flash Sales (User Story 3, R1 to R7), then Vouchers (User Stories 1 and 2, R8 to R13). Both
need just Checkout (008). A Checkout records each Merchant's Order line total, discount and Shipping Fee (FR-013).
What Orders and Escrow (010, 012) do with them waits for those features: giving a use back when an Order is
Cancelled (FR-007), and Refunds, Commission and the books after the discount (SC-004).

## Decisions

- **R1. Units sold are Reservations.** A Reservation notes the Flash Sale it was priced by, and the units
  sold are the active Reservations that name it. An expired Checkout gives its units back with no second
  counter that could drift. When 010 adds consumed Reservations, those must count as sold too.
- **R2. The clock starts and ends it.** Nothing runs at the start or the end. Every read asks which Flash
  Sales run now, so a price can't change late (SC-003).
- **R3. One place for the price.** `CurrentPrice` in the domain decides, and `CurrentPricesAsync` feeds it.
  Lists, Product pages, Carts, placement and the live stream all use it. A price that isn't lower than the
  normal one never applies.
- **R4. Checked again under the Variant's lock.** `ReserveAsync` gets the Flash Sale each line was priced by
  and refuses the line when that one is over, short, or past the Account's limit. Scheduling takes the same
  lock, so two Flash Sales of a Variant can't overlap.
- **R5. Few wait for the lock.** The load test showed 90 Buyers waiting for one lock, each with a
  connection, while the pool holds 100. Everyone else slowed down too. Now 16 per instance reserve at once
  and the others wait without a connection. A check before the lock turns latecomers away. The p95 of placing
  fell from 5.5 s to about 2 s with 200 Buyers on 4 cores.
- **R6. Live through server-sent events.** They go one way, reconnect by themselves and need no package. All
  viewers of a Product share one read a second per instance. Pushing from the database would save reads, but
  it would miss the start and the end, which only the clock knows. The event carries the server's time, so a
  wrong clock on the Buyer's computer doesn't spoil the countdown.
- **R7. A limit per Account refuses, it doesn't reprice.** A Buyer who used up the limit can buy the Variant
  again when the Flash Sale is over. The spec doesn't split lines between two prices, and a price that
  depends on who looks would contradict the Product page.

- **R8. Vouchers belong to Buying.** They only change what a Checkout costs, and Catalog doesn't need them.
- **R9. Uses are Checkouts.** As in R1: a Checkout names its Vouchers, and one that isn't Expired is a use
  (`Checkout.CountsAsVoucherUse`). Expiring gives the use back with nothing else to update, and Paid (009) counts
  without a change. 010 must leave out Orders that were Cancelled before shipping.
- **R10. The last use under a lock.** The transaction that saves the Checkout locks its Vouchers in ID order and
  checks them again. A Merchant's change takes the same lock, so nobody starts using a Voucher while its Merchant
  changes it. A check before anything is reserved turns most latecomers away. One who loses under the lock gets
  its stock released through its workflow, as in 008 R3.
- **R11. Nothing is kept until placement.** The Checkout form asks `POST /checkouts/preview` what the Cart costs
  with some codes, and sends the same codes when placing. The Cart still holds no price.
- **R12. A code goes with its Merchant.** Codes are unique only within a Merchant, so the Buyer types one below that
  Shop's lines. Letters are A to Z, without diacritics, and kept in upper case.
- **R13. Changing.** FR-003 limits changes once a Voucher is used, so before that everything can change. "Used" means
  used now: after the only Checkout with it expires, it can be changed again. That Checkout keeps its own numbers.

## Data model

| Table in `catalog` | Key | Notes |
|--------------------|-----|-------|
| `flash_sales` | `id` | Merchant, start, end, optional limit per Account |
| `flash_sale_offers` | `(flash_sale_id, variant_id)` | price, units; no foreign key to the Variant, which a Merchant may edit away |
| `reservations` | | gains `account_id` and `flash_sale_id` |

| Table in `buying` | Key | Notes |
|-------------------|-----|-------|
| `vouchers` | `id` | unique `(merchant_id, code)`; amount, or percent with an optional limit; `version` is the concurrency token |
| `checkout_merchants` | | gains `voucher_id`, `voucher_code` and `discount` |
| `checkouts` | | gains `discount_total`; `total` is after it |

## Constitution Check

All principles hold. k6 is new: the owner asked for it, and the constitution's Testing line now names it.
