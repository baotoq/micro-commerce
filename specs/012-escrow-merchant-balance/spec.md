# Feature Specification: Escrow, Commission and Merchant Balance

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 9: Escrow, Commission and Merchant Balance)

## Overview

Buyers pay and Merchants ship, but no Merchant earns anything yet. This feature completes the sale.
The Marketplace holds each Order's money in Escrow until the Buyer confirms receipt or the
confirmation period lapses. The Order is then Completed, the Marketplace keeps its Commission, and
the rest goes to the Merchant Balance. Every movement is recorded, so the books always add up.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer confirms receipt and the Merchant is credited (Priority: P1)

The Buyer confirms a Delivered Order. It becomes Completed and its money reaches the Merchant
Balance, less Commission.

**Why this priority**: It is why Merchants sell.

**Independent Test**: Complete an Order with an Order line total of 200,000 and a Shipping Fee of
30,000 at 5% Commission. Confirm the Merchant Balance rises by 190,000 and the Commission is 10,000.

**Acceptance Scenarios**:

1. **Given** a Delivered Order, **When** its Buyer confirms receipt, **Then** it is Completed and
   the Merchant Balance rises by the Order line total less Commission.
2. **Given** an Order that is not Delivered, **When** its Buyer confirms receipt, **Then** it is
   refused.
3. **Given** a Completed Order, **When** it is confirmed again, **Then** nothing changes.

---

### User Story 2 - An Order completes by itself (Priority: P1)

If the Buyer does nothing, the Order completes when the confirmation period lapses.

**Why this priority**: Most Buyers never confirm, and Merchants must still be paid.

**Independent Test**: With a confirmation period of a few seconds, deliver an Order, restart the
Marketplace, and confirm it completes once.

**Acceptance Scenarios**:

1. **Given** a Delivered Order, **When** the confirmation period lapses, **Then** it is Completed
   with the same effect as a confirmation.
2. **Given** a Delivered Order, **When** Buyer or Merchant opens it, **Then** they see when it will
   complete by itself.

---

### User Story 3 - A Merchant understands its money (Priority: P2)

In the Merchant Centre the Merchant sees its Merchant Balance, what is still in Escrow, and a list
of every movement with its Order.

**Why this priority**: A number without an explanation creates distrust, but the money is right
without it.

**Independent Test**: After three Completed Orders and one still in Escrow, confirm the movements
add up to the Merchant Balance and the Escrow amount matches the open Order.

**Acceptance Scenarios**:

1. **Given** a Merchant with Orders in several statuses, **When** it opens its balance, **Then** it
   sees the Merchant Balance, the amount in Escrow and the movements, newest first.
2. **Given** a movement from an Order, **When** the Merchant opens it, **Then** it sees the Order
   line total, the Commission and the net amount.
3. **Given** another Merchant's money, **When** a Merchant tries to read it, **Then** it is not
   found.

---

### User Story 4 - A Platform Operator checks the books (Priority: P3)

A Platform Operator sees totals held in Escrow, owed to Merchants, earned as Commission, passed to
the Carrier and refunded, and whether they add up.

**Why this priority**: It finds errors early, but nobody is blocked without it.

**Independent Test**: After a mixed set of Orders, confirm the totals equal the money received.

**Acceptance Scenarios**:

1. **Given** any history, **When** a Platform Operator opens the overview, **Then** money received
   equals the sum of all the other totals.
2. **Given** an Account that is not a Platform Operator, **When** it opens the overview, **Then** it
   is refused.

---

### Edge Cases

- The Buyer confirms at the moment the period lapses. The Merchant is credited once.
- Commission is not a whole number. It is rounded down to a whole unit and the Merchant gets the
  rest.
- The Commission rate changes while Orders are in Escrow. Each Order keeps the rate from when it was
  Paid.
- A Suspended Merchant's Order completes. It is credited normally.
- An Order is Cancelled. Its money goes back from Escrow; the Merchant Balance is never touched.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: When a Checkout is Paid, each Order's line total and Shipping Fee MUST enter Escrow
  for that Order.
- **FR-002**: When an Order ships, its Shipping Fee MUST leave Escrow for the Carrier. It never
  reaches a Merchant Balance.
- **FR-003**: A Buyer MUST be able to confirm receipt of their own Delivered Order, which completes
  it.
- **FR-004**: A Delivered Order MUST complete by itself 7 days after delivery. The length MUST be
  configurable, and this MUST survive restarts.
- **FR-005**: Completing MUST move the Order line total from Escrow, the Commission to the
  Marketplace and the rest to the Merchant Balance, exactly once.
- **FR-006**: Commission MUST be one flat rate for the Marketplace, 5% by default and configurable,
  taken from the Order line total only and rounded down. The rate is fixed for an Order when it is
  Paid.
- **FR-007**: Refunds of Cancelled Orders MUST be taken from Escrow.
- **FR-008**: Every movement MUST record its amount, time, Order or Checkout, and cause. Movements
  MUST never be changed or deleted; a mistake is corrected by a new movement.
- **FR-009**: Money received MUST at all times equal the sum of Escrow, Merchant Balances,
  Commission, Carrier fees and Refunds, plus Payouts once 014 exists.
- **FR-010**: A Merchant Balance MUST equal the sum of its movements and never be negative.
- **FR-011**: A Merchant MUST see its Merchant Balance, its amount in Escrow and its movements, and
  no other Merchant's.
- **FR-012**: Platform Operators MUST be able to see the totals and whether they add up.
- **FR-013**: Buyers MUST NOT see the Commission.

### Key Entities

- **Escrow**: Money held for one Order.
- **Merchant Balance**: What a Merchant earned and has not withdrawn.
- **Commission**: The Marketplace's cut of one Order.
- **Balance movement**: One recorded change of money, with amount, cause and time. A new term for
  `CONTEXT.md`.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A Merchant sees the money of a Completed Order within 5 seconds.
- **SC-002**: Across 1,000 simulated Orders with random cancellations, repeats and restarts, the
  books differ by 0.
- **SC-003**: 99% of unconfirmed Orders complete within 1 minute of the confirmation period lapsing.
- **SC-004**: A Merchant can explain any movement by opening its Order in under 30 seconds.

## Assumptions

- **Rates and periods**: 5% and 7 days are starting values, chosen here. The glossary sets no
  numbers.
- **When the Shipping Fee leaves**: The glossary says it passes through to the Carrier and is
  refunded in full only before shipping, so it leaves Escrow on shipping.
- **Existing Orders**: Only development data exists, so Orders created before this feature are not
  converted.
- **Out of scope**: Return Requests (013), Payouts (014), tax, invoices and rates per Category or
  Merchant.
- **Dependencies**: Features 009, 010 and 011.
