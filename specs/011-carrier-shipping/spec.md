# Feature Specification: Carrier and Shipping Fee

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 8: Carrier and Shipping Fee)

## Overview

Until now every Order costs the same flat Shipping Fee and disappears from view once Shipped. This
feature brings in the Carrier. It quotes the Shipping Fee from the parcel's weight and the origin
and destination provinces, gives each Shipped Order a tracking number, and reports its progress
until it is Delivered. Like the payment provider, the Carrier is simulated.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer sees the real Shipping Fee before buying (Priority: P1)

On the Checkout page, choosing a province shows the Carrier's fee for each Shop, and the total
includes them.

**Why this priority**: The fee is part of what the Buyer agrees to pay.

**Independent Test**: For the same Cart, quote to the Merchant's own province and to a distant one,
and with a heavier quantity. Confirm each fee follows the published rates and is the one charged
when the Checkout is placed.

**Acceptance Scenarios**:

1. **Given** a Cart from two Merchants, **When** the Buyer enters a Delivery Address, **Then** they
   see one Shipping Fee per Merchant, from that Merchant's parcel weight, its Pickup Address
   province and the destination province.
2. **Given** a quoted fee, **When** the Buyer places the Checkout, **Then** that fee is frozen for
   the Order.
3. **Given** a fee that changed since the Buyer saw it, **When** they place the Checkout, **Then**
   it is refused and the new total is shown.

---

### User Story 2 - An Order is tracked until Delivered (Priority: P1)

When the Merchant ships an Order it gets a tracking number. Buyer and Merchant follow its progress
until the Carrier reports it Delivered.

**Why this priority**: Delivered is what later starts the confirmation period and pays the Merchant.

**Independent Test**: Ship an Order, let the simulated Carrier report two steps and then delivery,
and confirm both sides see each step and the Order becomes Delivered.

**Acceptance Scenarios**:

1. **Given** an Order To Ship, **When** the Merchant marks it Shipped, **Then** it is registered
   with the Carrier and shows a tracking number.
2. **Given** a Shipped Order, **When** the Carrier reports progress, **Then** Buyer and Merchant see
   each step with its time.
3. **Given** a Shipped Order, **When** the Carrier reports delivery, **Then** the Order becomes
   Delivered with that time.

---

### User Story 3 - A Merchant's Pickup Address works for quoting (Priority: P2)

A Merchant picks its province from the official list, so that its parcels can be quoted.

**Why this priority**: Existing free-text provinces cannot be quoted reliably, but only a few
Merchants exist.

**Independent Test**: As a Merchant with an unrecognised province, confirm the Merchant Centre asks
for a correction, and that after it Buyers can check out.

**Acceptance Scenarios**:

1. **Given** a Merchant editing its Pickup Address, **When** it chooses a province, **Then** only
   provinces on the official list can be saved.
2. **Given** a Merchant whose saved province is not on the list, **When** a Buyer opens Checkout
   with its Variants, **Then** those lines cannot be bought and the reason is shown, and the
   Merchant Centre asks the Merchant to correct it.

---

### Edge Cases

- The Carrier cannot quote right now. The Buyer is told to try again, and no Checkout is placed with
  a guessed fee.
- The Carrier is unavailable when the Merchant ships. The Order is Shipped, and its tracking number
  follows once the Carrier recovers.
- A report arrives twice, or progress arrives after delivery. The Order stays Delivered.
- A report names an unknown tracking number or does not come from the Carrier. It is refused.
- A parcel is heavier than the Carrier accepts. The Buyer sees that the quantity is too heavy for
  one parcel.
- Weight or Pickup Address change after placement. The frozen fee stands.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The Shipping Fee MUST be the Carrier's quote for one parcel per Merchant, from its
  total weight and the origin and destination provinces. It replaces the flat fee of feature 008.
- **FR-002**: A parcel's weight MUST be the sum of each Variant's weight times its quantity.
- **FR-003**: Buyers MUST see each Shipping Fee before placing a Checkout. It is frozen at
  placement.
- **FR-004**: Placement MUST be refused if a fee cannot be quoted, or differs from the one the Buyer
  saw.
- **FR-005**: Shipping an Order MUST register its parcel with the Carrier exactly once and give it a
  tracking number. This MUST be repeated until it succeeds.
- **FR-006**: The Carrier's reports MUST be shown to Buyer and Merchant in the order they happened.
- **FR-007**: A delivery report MUST make a Shipped Order Delivered. No Buyer or Merchant can set
  Delivered.
- **FR-008**: Reports MUST be verified as coming from the Carrier. Repeated and out-of-order ones
  MUST NOT move an Order backwards.
- **FR-009**: The province of a Pickup Address and a Delivery Address MUST come from the same
  official list.
- **FR-010**: A Pickup Address MUST use a ward in place of a district, and existing Merchants MUST
  be asked to complete theirs.
- **FR-011**: The Carrier MUST receive only what delivery needs: both addresses, recipient, phone,
  weight and an Order reference.
- **FR-012**: The simulated Carrier MUST publish its rates, let a developer advance a parcel on
  demand, and MUST NOT be available outside development and tests.
- **FR-013**: `CONTEXT.md` MUST be updated for the changed Pickup Address and the new term Tracking
  Number.

### Key Entities

- **Carrier**: The logistics provider that quotes and delivers. There is one.
- **Shipping Fee**: The Carrier's price for one Order.
- **Tracking Number**: The Carrier's reference for one Order's parcel.
- **Tracking step**: One report about a parcel, with a time and a description.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: 95% of quotes for a Cart from 20 Merchants are shown in under 2 seconds.
- **SC-002**: In automated tests, 100% of fees equal the Carrier's published rate for that weight
  and route.
- **SC-003**: A report is visible to both sides within 10 seconds.
- **SC-004**: In a test with random repeats, delays and reordering, every parcel ends Delivered
  exactly once.

## Assumptions

- **Simulated Carrier**: No real Carrier is chosen. Its rates are a simple table by weight step and
  by same or different province.
- **One Order, one parcel**: As the glossary says.
- **Delivery always succeeds**: The glossary has no status for a lost, refused or undeliverable
  parcel. They are out of scope and need a glossary decision first.
- **Out of scope**: Choosing between Carriers or speeds, printing labels, pickup appointments and
  free shipping offers.
- **Dependencies**: Features 008 and 010. It changes feature 002's Pickup Address.
