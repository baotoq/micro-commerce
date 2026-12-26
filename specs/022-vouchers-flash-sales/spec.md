# Feature Specification: Vouchers and Flash Sales

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 19: Shop vouchers and flash sales)

## Overview

Merchants have no way to run a promotion except by changing prices by hand. This feature gives them
two. A Voucher takes an amount off an Order at Checkout. A Flash Sale lowers a Variant's price for a
set time and quantity. The Merchant pays for both: its Order is worth less, and Commission is taken
from the reduced amount.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Merchant creates a Voucher and a Buyer uses it (Priority: P1)

The Merchant creates a code. A Buyer enters it at Checkout and pays less for that Merchant's Order.

**Why this priority**: It is the most flexible promotion and usable alone.

**Independent Test**: Create a Voucher for 10% off, at most 50,000, from 200,000. Use it on an Order
of 300,000 and confirm the discount is 30,000 and the other Merchant's Order is unchanged.

**Acceptance Scenarios**:

1. **Given** a running Voucher, **When** the Buyer applies its code to a Checkout that meets its
   conditions, **Then** the discount is shown for that Merchant and the total drops by it.
2. **Given** a Voucher that is unknown, not started, ended, used up, already used by this Account or
   below its minimum, **When** it is applied, **Then** it is refused with that reason.
3. **Given** two Merchants in a Checkout, **When** the Buyer applies a Voucher of each, **Then**
   each reduces only its own Merchant's Order.
4. **Given** a Merchant's Vouchers, **When** the Merchant opens them, **Then** it sees how often
   each was used and can end one early.

---

### User Story 2 - A Voucher use is given back (Priority: P1)

If the Checkout expires or the Order is cancelled, the use is available again.

**Why this priority**: Losing a Voucher to a failed Payment is unfair and would be the first
complaint.

**Independent Test**: Place a Checkout with a single-use Voucher, let it expire, and confirm the
same Buyer can use it again.

**Acceptance Scenarios**:

1. **Given** a Checkout Awaiting Payment with a Voucher, **When** it expires, **Then** the use is
   given back.
2. **Given** an Order with a Voucher, **When** it is Cancelled, **Then** the Buyer gets back what
   they actually paid and the use is given back.
3. **Given** one use left, **When** two Buyers place Checkouts with it at once, **Then** exactly one
   succeeds.

---

### User Story 3 - A Merchant runs a Flash Sale (Priority: P2)

The Merchant sets a lower price for chosen Variants, with a start, an end and how many units are on
offer.

**Why this priority**: Valuable, but Vouchers already allow promotions.

**Independent Test**: Schedule a Flash Sale of 10 units starting in a few seconds. Confirm the price
changes on time, that the 11th unit costs the normal price again, and that the price returns at the
end.

**Acceptance Scenarios**:

1. **Given** a scheduled Flash Sale, **When** it starts, **Then** Buyers see the lower price, the
   normal price, how many are left and when it ends.
2. **Given** a running Flash Sale, **When** its units are sold out or it ends, **Then** the normal
   price applies.
3. **Given** a Buyer who saw the lower price, **When** it ends before they place the Checkout,
   **Then** placing is refused and the new total is shown.
4. **Given** a placed Checkout with the lower price, **When** the Flash Sale ends, **Then** the
   Checkout keeps its price.

---

### Edge Cases

- A discount is larger than the Order line total. It is limited to that total. The Shipping Fee is
  always paid.
- A percentage is not a whole amount. It is rounded down.
- A Merchant ends a Voucher while a Checkout with it awaits Payment. The Checkout keeps it.
- A line asks for more units than the Flash Sale has left. Placing is refused with that reason; the
  line is not split between two prices.
- The Merchant changes the normal price to or below the Flash Sale price. The change is refused
  until the Flash Sale ends.
- Two Flash Sales for one Variant overlap. The second is refused.
- The Merchant is suspended. Its Vouchers and Flash Sales cannot be used; those in placed Checkouts
  stand.

## Requirements *(mandatory)*

### Functional Requirements

**Vouchers**

- **FR-001**: A Merchant MUST be able to create a Voucher with a code, a discount (an amount, or 1
  to 90 percent with an optional limit), a minimum Order line total, a start, an end, a total number
  of uses and a number of uses per Account (1 by default).
- **FR-002**: A code MUST be 4 to 20 letters and digits, and unique within its Merchant ignoring
  letter case.
- **FR-003**: Once used, a Voucher MUST NOT be changed except to end it early or raise its total
  uses.
- **FR-004**: A Buyer MUST be able to apply at most one Voucher per Merchant in a Checkout.
- **FR-005**: A Voucher's discount MUST reduce its Merchant's Order line total, never below 0, and
  never the Shipping Fee.
- **FR-006**: Conditions MUST be checked again at placement, and total and per-Account limits MUST
  hold for simultaneous Checkouts.
- **FR-007**: A use MUST count from placement and be given back when the Checkout expires or the
  Order is Cancelled before shipping. It MUST NOT be given back after a Return Request.

**Flash Sales**

- **FR-008**: A Merchant MUST be able to schedule a Flash Sale for Variants of its Published
  Products, with a price below the normal one, a start, an end at most 7 days later, a number of
  units and an optional limit per Account.
- **FR-009**: A Variant MUST be in at most one Flash Sale at a time.
- **FR-010**: The Flash Sale price MUST be the Variant's price everywhere while it runs and has
  units left, and the normal price otherwise. Starting and ending MUST need no action.
- **FR-011**: Units MUST count from placement and be given back when the Checkout expires or the
  Order is Cancelled before shipping.
- **FR-012**: A Flash Sale and a Voucher MUST combine: the Flash Sale sets the price, then the
  Voucher applies.

**Money**

- **FR-013**: An Order MUST record its Order line total, its discount and what was paid. Escrow,
  Commission, Refunds and the Merchant Balance MUST use the amount after the discount.
- **FR-014**: A Merchant MUST see only its own Vouchers and Flash Sales. Buyers MUST see a Voucher
  only by its code.
- **FR-015**: `CONTEXT.md` MUST gain Voucher and Flash Sale.

### Key Entities

- **Voucher**: A Merchant's code for a discount, with conditions, limits and uses.
- **Flash Sale**: A lower price for some Variants of one Merchant, for a set time and number of
  units.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A Merchant creates a Voucher in under 2 minutes.
- **SC-002**: With 100 simultaneous Checkouts for 10 remaining uses or units, exactly 10 are used.
- **SC-003**: A Flash Sale price appears and disappears within 5 seconds of its time.
- **SC-004**: The books of feature 012 differ by 0 across 1,000 simulated Orders with discounts.

## Assumptions

- **Who pays**: The Merchant. Vouchers paid for by the Marketplace would need a new kind of money
  movement and are out of scope.
- **Finding Vouchers**: Merchants hand out codes themselves. A page listing Vouchers and collecting
  them is out of scope.
- **Out of scope**: Free shipping, discounts across Merchants, "buy one get one" and a
  Marketplace-wide Flash Sale page.
- **Dependencies**: Features 008, 010 and 012. If it grows too large in planning, User Story 3 can
  become its own feature.
