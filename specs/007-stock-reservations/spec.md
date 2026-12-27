# Feature Specification: Stock Reservations

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 4: Reservation)

## Overview

Two Buyers must not be able to buy the last unit. This feature lets the Marketplace hold stock of a
Variant for a placed Checkout. A Variant's Availability becomes its stock less what active
Reservations hold, and every place that shows Availability follows. Checkout (008) is the first to
use it, so this feature adds the rules and what Buyers and Merchants see, but no new action for
either.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Stock is held for a Checkout, all or nothing (Priority: P1)

When a Checkout is placed, the units it needs are held for it until its Payment window closes.
Either every line can be held or none is.

**Why this priority**: It prevents overselling, the reason the feature exists.

**Independent Test**: Try to reserve the last unit of a Variant for two Checkouts at the same moment
and confirm exactly one succeeds. Reserve two Variants of which one is short and confirm nothing is
held.

**Acceptance Scenarios**:

1. **Given** a Variant with stock 5, **When** 2 units are reserved, **Then** its Availability is 3
   and its stock is still 5.
2. **Given** one unit left, **When** two Checkouts try to reserve it at once, **Then** exactly one
   succeeds.
3. **Given** several lines of which one is short or not buyable, **When** they are reserved
   together, **Then** nothing is held, and each failing line is named with its reason.
4. **Given** a Reservation for a Checkout, **When** the same request is repeated, **Then** nothing
   more is held.

---

### User Story 2 - A Reservation ends (Priority: P1)

A Reservation is released when its Checkout expires, and consumed when its Checkout is Paid. One that was
never paid for stops counting by itself.

**Why this priority**: Stock that is never given back is lost to the Merchant.

**Independent Test**: Reserve units and let the deadline pass without any further action. Confirm
that Availability recovers. Then reserve, consume for a paid Checkout, and check that stock dropped by
the quantity and Availability did not change.

**Acceptance Scenarios**:

1. **Given** an active Reservation, **When** it is released, **Then** Availability rises by its
   quantity.
2. **Given** a Reservation whose Checkout was never paid, **When** its deadline passes, **Then** it
   no longer reduces Availability, even if nothing released it.
3. **Given** a Checkout Paid in time, **When** that is handled only after the Reservation's deadline,
   **Then** its units still leave stock.
4. **Given** an active Reservation, **When** its Checkout is Paid, **Then** stock drops by the quantity
   and the Reservation ends, leaving Availability unchanged.
5. **Given** a Reservation that already ended, **When** it is released or consumed again, **Then**
   nothing changes.

---

### User Story 3 - Buyers see Availability, Merchants see both (Priority: P2)

Buyers see what they can buy now. In the Merchant Centre, each Variant shows its stock and how much
of it is reserved.

**Why this priority**: A Merchant that sees stock 5 while Buyers see "unavailable" will think it is
a fault.

**Independent Test**: Reserve all units of a Variant. Confirm it shows as unavailable to Buyers, and
that the Merchant sees the stock and the reserved quantity.

**Acceptance Scenarios**:

1. **Given** a Variant whose units are all reserved, **When** a Buyer views its Product, a list or a
   Cart containing it, **Then** it shows as unavailable or not having enough left.
2. **Given** a Variant with reserved units, **When** its Merchant opens the Product, **Then** they
   see its stock and its reserved quantity.
3. **Given** 4 reserved units, **When** the Merchant lowers stock to 2, **Then** it is saved, the
   Reservations stand, and Availability is 0.

---

### Edge Cases

- A Merchant edits options so that a reserved Variant disappears. The edit is allowed. Its
  Reservations can still be released or consumed, and consuming changes no stock.
- A Product is unpublished or Removed, or its Merchant suspended, after a Reservation was made. The
  Reservation stands.
- Two Checkouts reserve the same Variants in a different order. Both finish; neither blocks the
  other forever.
- Stock is lowered below what is reserved. Availability is 0, never negative.
- A Checkout is Paid after stock was lowered below its quantity. Stock becomes 0, never negative.
- A Merchant saves stock at the same moment a Checkout is Paid. Neither change is lost: a Merchant who read
  the stock before the sale is asked to reload.
- Units bought in a Flash Sale stay counted as sold, and against the Account's limit, once they are Paid.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The Marketplace MUST be able to reserve quantities of several Variants for one
  Checkout, all or nothing, until a given deadline.
- **FR-002**: A failed attempt MUST name every failing line and its reason: not buyable, or not
  enough left.
- **FR-003**: The total reserved by successful attempts MUST NOT exceed a Variant's stock at that
  time, whatever the number of simultaneous attempts.
- **FR-004**: A Variant's Availability MUST be its stock less its active Reservations, and at least
  0.
- **FR-005**: A Reservation MUST be active until it is released, consumed or, while its Checkout is
  not Paid, its deadline passes.
- **FR-006**: A Paid Checkout's Reservations MUST be consumed, also when their deadline has passed
  meanwhile.
- **FR-007**: Releasing MUST return the units to Availability.
- **FR-008**: Consuming MUST lower stock by the reserved quantity and end the Reservation.
- **FR-009**: Repeating any of these operations MUST have no further effect.
- **FR-010**: Reserving MUST NOT change stock. Only a Paid Checkout and the Merchant do.
- **FR-011**: Reservations MUST NOT prevent a Merchant from editing a Product, its Variants or
  stock.
- **FR-012**: Browsing, Product pages, Shop pages and the Cart MUST use Availability as defined
  here.
- **FR-013**: The Merchant Centre MUST show each Variant's stock and reserved quantity.
- **FR-014**: No Buyer or Merchant MUST be able to create or end a Reservation directly.

### Key Entities

- **Reservation**: Units of one Variant held for one Checkout, with a quantity and, until the
  Checkout is Paid, a deadline.
- **Availability**: A Variant's stock less its active Reservations.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: In a test with 100 simultaneous attempts for 10 units, exactly 10 units are reserved.
- **SC-002**: An ended Reservation is reflected in what Buyers see within 5 seconds.
- **SC-003**: In automated tests, repeating any operation changes Availability in 0 cases.
- **SC-004**: The browsing speed target of feature 002 (95% of requests under 1 second with 10,000
  Products) still holds.

## Assumptions

- **Earlier design**: The rules follow issue #147 and the earlier decision that the Catalog owns
  stock and Reservations.
- **Consuming** (changed on 2026-12-27): First specified for when the Order ships. Now it happens when the
  Checkout is Paid, so that stock is right before shipping exists. An Order cancelled before shipping
  must therefore put its units back into stock (010), since there is no Reservation left to release.
- **Out of scope**: Placing a Checkout (008), paying (009), shipping and cancelling (010).
- **Dependencies**: Feature 006, so that the Cart follows Availability.
