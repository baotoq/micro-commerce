# Feature Specification: Checkout Placement

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 5: Checkout)

## Overview

A Buyer turns the Cart into a Checkout: one purchase, across every Merchant in the Cart, delivered
to one Delivery Address. Placing it is all or nothing. It freezes what was bought at which price,
holds the stock, empties the Cart and starts the payment window. If nobody pays in time, the
Checkout expires and the stock is free again. Paying is feature 009, so in this feature alone every
Checkout ends Expired.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer places a Checkout (Priority: P1)

The Buyer opens the Checkout page from the Cart, enters a Delivery Address, sees the lines per Shop
with a Shipping Fee each and the overall total, and places the Checkout.

**Why this priority**: It is the step from browsing to buying.

**Independent Test**: With Variants of two Merchants in the Cart, place a Checkout. Confirm it is
Awaiting Payment with two groups and two Shipping Fees, the Cart is empty and Availability dropped.

**Acceptance Scenarios**:

1. **Given** a Cart whose lines can all be bought, **When** the Buyer places a Checkout with a valid
   Delivery Address, **Then** it is Awaiting Payment, its stock is reserved, the Cart is empty and
   the Buyer sees until when they can pay.
2. **Given** a placed Checkout, **When** a Merchant later changes a Product's name, options or
   price, **Then** the Order lines keep what they had when it was placed.
3. **Given** an invalid Delivery Address, **When** the Buyer places the Checkout, **Then** every
   invalid field is named and nothing changes.

---

### User Story 2 - A Checkout that cannot be bought is refused as a whole (Priority: P1)

If anything in the Cart cannot be bought, or the total is not what the Buyer saw, no Checkout is
placed and the Buyer learns what to fix.

**Why this priority**: Buyers must never pay for something other than what they agreed to.

**Independent Test**: For each cause (short stock, unpublished Product, Suspended Merchant, changed
price, own Product), try to place a Checkout and confirm it is refused with that cause while Cart,
stock and Checkouts are unchanged.

**Acceptance Scenarios**:

1. **Given** a Cart with any line that cannot be bought, **When** the Buyer places the Checkout,
   **Then** it is refused, every such line is named with its reason, and nothing changes.
2. **Given** a price that changed after the Buyer saw the total, **When** they place the Checkout,
   **Then** it is refused and the new total is shown for them to agree to.
3. **Given** two Buyers and one unit left, **When** both place a Checkout at once, **Then** exactly
   one succeeds.
4. **Given** a Checkout Awaiting Payment, **When** the same Account places another, **Then** it is
   refused and pointed to the open one.

---

### User Story 3 - An unpaid Checkout expires (Priority: P1)

When the payment window closes without a Payment, the Checkout becomes Expired and its stock is
released.

**Why this priority**: Otherwise abandoned Checkouts would lock stock.

**Independent Test**: Place a Checkout with a payment window of a few seconds, restart the
Marketplace while it waits, and confirm it still expires and Availability recovers.

**Acceptance Scenarios**:

1. **Given** a Checkout Awaiting Payment, **When** the payment window closes, **Then** it is Expired
   and its Reservations are released.
2. **Given** a restart during the payment window, **When** the window closes, **Then** the Checkout
   still expires.
3. **Given** an Expired Checkout, **When** the Buyer views it, **Then** they see that it expired and
   what it held. The Cart stays as it is.

---

### User Story 4 - A Buyer finds their Checkouts (Priority: P2)

The Buyer sees their own Checkouts, newest first, with status, total and time left to pay.

**Why this priority**: A Buyer who closes the page must be able to come back and pay.

**Independent Test**: Place a Checkout, leave, return through the list and confirm the details
match. As another Buyer, confirm it cannot be opened.

**Acceptance Scenarios**:

1. **Given** several Checkouts, **When** the Buyer opens the list, **Then** they see their own,
   newest first.
2. **Given** another Account's Checkout, **When** the Buyer opens it directly, **Then** it is not
   found.

---

### Edge Cases

- The Cart is empty. Placing is refused.
- The Buyer presses the button twice, or places from two tabs. Exactly one Checkout exists.
- Placement fails half way. No Checkout exists, the Cart is unchanged, and any stock held becomes
  free again.
- The Cart changes in another tab while the Checkout page is open. The total no longer matches, so
  placement is refused.
- A Merchant is suspended, or a Product Removed, after placement. The Checkout carries on.
- The total is too large to represent exactly. Placement is refused with that reason.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A signed-in Buyer MUST be able to place a Checkout of their whole Cart to one Delivery
  Address.
- **FR-002**: A Delivery Address MUST have a recipient name, a phone number, a street address, a
  ward and a province. The province MUST come from the official list.
- **FR-003**: Placement MUST be all or nothing. If any line cannot be bought, no Checkout is placed
  and every such line is named with its reason.
- **FR-004**: Placement MUST be refused if the total differs from the one the Buyer agreed to.
- **FR-005**: An Account MUST have at most one Checkout Awaiting Payment.
- **FR-006**: Placement MUST reserve the stock of every line, freeze the Order lines and empty the
  Cart, or do none of these.
- **FR-007**: An Order line MUST keep the Product name, option values, unit price, quantity and
  Merchant it had at placement, whatever changes later.
- **FR-008**: A Checkout MUST show, per Merchant, its Order lines, their total and a Shipping Fee,
  and one overall total.
- **FR-009**: The Shipping Fee MUST be a flat 30,000 per Merchant until a Carrier quotes it (011).
  It is frozen at placement.
- **FR-010**: A Checkout MUST start Awaiting Payment with a payment window of 15 minutes. The length
  MUST be configurable.
- **FR-011**: When the window closes without a Payment, the Checkout MUST become Expired and release
  its Reservations. This MUST survive restarts and happen once.
- **FR-012**: An Expired Checkout MUST never become active again and never has Orders.
- **FR-013**: Suspending a Merchant or removing a Product MUST affect new placements only.
- **FR-014**: Buyers MUST be able to list and open their own Checkouts only. Merchants MUST NOT see
  a Checkout that is not Paid.
- **FR-015**: Delivery Addresses and phone numbers MUST NOT appear in logs or traces.

### Key Entities

- **Checkout**: One purchase by one Account, with a Delivery Address, Order lines grouped by
  Merchant, a Shipping Fee per Merchant, a total, a status and the end of its payment window.
- **Order line**: A Variant bought, frozen as it was at placement.
- **Delivery Address**: Where all of the Checkout's Orders are delivered.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A Buyer with a filled Cart places a Checkout in under 2 minutes, including typing the
  address.
- **SC-002**: 95% of placements with 50 lines from 20 Merchants finish in under 3 seconds.
- **SC-003**: In automated tests, every refusal leaves Cart, stock and Checkouts unchanged.
- **SC-004**: 99% of unpaid Checkouts are Expired within 30 seconds of their window closing, and
  100% after any restart.
- **SC-005**: No unit is sold twice in a test with 100 simultaneous Checkouts.

## Assumptions

- **Earlier design**: The rules, their order and the defaults follow issue #148.
- **Ward instead of district**: Vietnam abolished the district level and merged its provinces into
  34 units in 2025, which issue #148 also noted. The plan MUST check the list against an official
  source. The Pickup Address still has a district; feature 011 aligns it.
- **Whole Cart**: The glossary defines a Checkout as purchasing a Cart, so choosing some lines is
  out of scope.
- **Out of scope**: Payment (009), Orders (010), saved addresses (016), Vouchers (022), and a Buyer
  cancelling a Checkout before paying. They can let it expire.
- **Dependencies**: Features 005, 006 and 007.
