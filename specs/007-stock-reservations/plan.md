# Implementation Plan

Planned and built together with Checkout Placement: see [008](../008-checkout-placement/plan.md).
Consuming came later, on 2026-12-27:

- **R1. Contract.** Buying calls `IStockReservations.ConsumeAsync(checkoutId)` once a Checkout is saved as
  Paid. It can be repeated, and it works after the deadline, because a durable workflow may retry for long.
  Paid and Expired exclude each other in Buying, so a Checkout is never both consumed and released.
- **R2. One Product per transaction.** Each takes the Product's row lock and then its Variants' in ID order.
  Merchant edits, other sales and new Reservations wait instead of deadlocking or losing a change. If it
  stops halfway, the repeat finds only the Reservations that are left.
- **R3. A sale bumps the Product's version.** A Merchant who saves a form opened before the sale gets
  `product-version-conflict` and reloads, rather than putting the sold units back.
- **R4. Consumed Reservations stay.** They no longer count against Availability, but a Flash Sale still
  counts them as sold (022 R1).
