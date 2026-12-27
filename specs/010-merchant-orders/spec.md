# Feature Specification: Merchant Orders

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 7: Order)

## Overview

Once a Checkout is Paid, each Merchant in it gets its own Order to fulfil. The Merchant ships it
before the ship-by deadline. Until then Buyer or Merchant can cancel, and an Order nobody ships is
cancelled automatically. A Cancelled Order is refunded in full, Shipping Fee included, without
touching the Checkout's other Orders. What happens after shipping (tracking and delivery) is feature
011.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Paid Checkout becomes Orders (Priority: P1)

The Buyer sees one Order per Merchant, and each Merchant sees only its own.

**Why this priority**: It is what makes a Payment lead to goods.

**Independent Test**: Pay a Checkout with Variants of two Merchants. Confirm there are exactly two
Orders To Ship, and that each Merchant sees only its own lines and amounts.

**Acceptance Scenarios**:

1. **Given** a Checkout with lines from two Merchants, **When** it becomes Paid, **Then** exactly
   two Orders exist, To Ship, each with its own Order lines, Shipping Fee and ship-by deadline.
2. **Given** a Merchant with Orders, **When** its owner opens Orders in the Merchant Centre,
   **Then** they see their own Orders with lines, amounts, Delivery Address and deadline, filterable
   by status.
3. **Given** a Buyer with Orders, **When** they open their Orders, **Then** they see each with its
   Shop, lines, amounts and status.
4. **Given** another Merchant's or Buyer's Order, **When** it is opened directly, **Then** it is not
   found.

---

### User Story 2 - A Merchant ships an Order (Priority: P1)

The Merchant packs the Order and marks it Shipped.

**Why this priority**: It is the Merchant's side of the sale.

**Independent Test**: Mark an Order Shipped. Confirm its status for both sides, that stock did
not change and that it can no longer be cancelled.

**Acceptance Scenarios**:

1. **Given** an Order To Ship, **When** its Merchant marks it Shipped, **Then** it is Shipped
   and the Buyer sees when it shipped.
2. **Given** a Shipped or Cancelled Order, **When** the Merchant marks it Shipped, **Then** nothing
   changes for the first and it is refused for the second.
3. **Given** a Suspended Merchant with an Order To Ship, **When** it ships it, **Then** that works.

---

### User Story 3 - An Order is cancelled before shipping (Priority: P1)

Buyer or Merchant cancels an Order still To Ship. The Buyer gets all their money for it back.

**Why this priority**: Merchants run out of goods and Buyers change their minds. Without it the
money is stuck.

**Independent Test**: Of a Checkout with two Orders, cancel one. Confirm a full Refund of that Order
including its Shipping Fee, its stock available again, and the other Order unaffected.

**Acceptance Scenarios**:

1. **Given** an Order To Ship, **When** the Buyer cancels it, **Then** it is Cancelled, its Order
   line total and Shipping Fee are refunded and its units are back in stock.
2. **Given** an Order To Ship, **When** the Merchant cancels it with a reason, **Then** the same
   happens and the Buyer sees the reason.
3. **Given** a Shipped Order, **When** either side tries to cancel, **Then** it is refused.

---

### User Story 4 - An Order nobody ships is cancelled automatically (Priority: P2)

When the ship-by deadline passes, the Order is cancelled and refunded.

**Why this priority**: Buyers need it, but manual cancellation covers the MVP.

**Independent Test**: With a ship-by deadline of a few seconds, leave an Order alone, restart the
Marketplace meanwhile, and confirm it is Cancelled and refunded once.

**Acceptance Scenarios**:

1. **Given** an Order To Ship, **When** its ship-by deadline passes, **Then** it is Cancelled with
   the reason that it was not shipped in time, and refunded in full.
2. **Given** an Order close to its deadline, **When** the Merchant opens its Orders, **Then** the
   most urgent come first.

---

### Edge Cases

- The Buyer cancels at the moment the Merchant ships. Exactly one wins, and the other is told why it
  was refused.
- The deadline passes at the moment the Merchant ships. The same holds.
- The news that a Checkout is Paid arrives twice. No extra Orders are created.
- Both Orders of a Checkout are cancelled. The two Refunds together equal the Payment.
- The Product was edited, unpublished or Removed. The Order shows what was bought.
- The Variant no longer exists when the Order ships or is cancelled. Both still work.
- A Refund is delayed at the provider. The Order is already Cancelled and the Refund shows as in
  progress.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: When a Checkout becomes Paid, exactly one Order per Merchant in it MUST be created, To
  Ship.
- **FR-002**: An Order MUST carry its Merchant's Order lines, their total, its Shipping Fee as a
  separate amount and the Delivery Address.
- **FR-003**: Order status MUST follow the glossary. This feature covers To Ship, Shipped and
  Cancelled.
- **FR-004**: The owning Merchant MUST be able to mark an Order To Ship as Shipped. Its units
  already left stock when the Checkout was Paid (007).
- **FR-005**: The Buyer and the owning Merchant MUST be able to cancel an Order while it is To Ship
  and at no other time. A Merchant MUST give a reason of at most 500 characters.
- **FR-006**: An Order MUST be Cancelled automatically if it is not Shipped within 3 days of
  becoming To Ship. The length MUST be configurable, and this MUST survive restarts.
- **FR-007**: Cancelling MUST refund the Order line total and the Shipping Fee in full, exactly
  once, and put the Order's units back into stock exactly once.
- **FR-008**: Orders of the same Checkout MUST be shipped and cancelled independently.
- **FR-009**: Of competing changes to one Order, exactly one MUST succeed.
- **FR-010**: Buyers MUST see only their own Orders, and a Merchant only its own. Anything else is
  not found.
- **FR-011**: A Merchant MUST see the Delivery Address of its Orders, but nothing about the
  Checkout's other Merchants and no Account details of the Buyer.
- **FR-012**: Both sides MUST be able to filter Orders by status and page through them. The
  Merchant's To Ship list MUST be ordered by deadline.
- **FR-013**: Suspension or Product removal MUST NOT prevent an existing Order from being shipped or
  cancelled.
- **FR-014**: Each status change MUST record when it happened and who caused it: Buyer, Merchant or
  deadline.

### Key Entities

- **Order**: The part of a Paid Checkout belonging to one Merchant, with lines, amounts, Delivery
  Address, status, ship-by deadline and the history of its status.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Orders are visible to Buyer and Merchant within 5 seconds of the Checkout being Paid.
- **SC-002**: A Merchant finds its most urgent Order and marks it Shipped in under 30 seconds.
- **SC-003**: 100% of Cancelled Orders get exactly one Refund of the full amount in automated tests,
  including races and restarts.
- **SC-004**: In automated tests, 0 attempts to read or change another party's Order succeed.

## Assumptions

- **Earlier design**: Creating Orders follows issue #149. Shipping and cancelling, which it
  deferred, follow the glossary.
- **Ship-by deadline**: 3 days, counted in full days without regard to weekends or holidays.
- **Out of scope**: Cancelling part of an Order, tracking and Delivered (011), Escrow (012), returns
  (013) and penalties for Merchants that cancel often.
- **Dependencies**: Features 007 and 009.
