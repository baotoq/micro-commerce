# Feature Specification: Buyer Cart

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 3: Cart)

## Overview

Buyers can find Products but cannot collect what they want to buy. This feature gives every Account
a Cart: a working list of Variants across any number of Merchants. As the glossary says, a Cart
holds no stock and no price. Every Cart line is read live, and a line that can no longer be bought
stays in the Cart, marked with the reason.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer adds a Variant to the Cart (Priority: P1)

A signed-in Buyer picks a Variant on a Product page, chooses a quantity and adds it to the Cart. The
Cart shows its lines grouped by Shop, each with the current price, and the total.

**Why this priority**: Nothing can be bought without it.

**Independent Test**: Add Variants from two Merchants and confirm the Cart shows both groups with
the right quantities, prices and total. Sign out, sign in again and confirm the Cart is unchanged.

**Acceptance Scenarios**:

1. **Given** a Published Product with options, **When** the Buyer picks a value for each option and
   adds the Variant, **Then** the Cart has a line for exactly that Variant.
2. **Given** a Variant already in the Cart with quantity 2, **When** the Buyer adds 3 more, **Then**
   that line has quantity 5 and no second line exists.
3. **Given** lines from two Merchants, **When** the Buyer opens the Cart, **Then** lines are grouped
   by Shop. Each shows the Product name, cover image, option values, current unit price, quantity
   and line total, and the Cart shows the overall total.
4. **Given** a visitor who is not signed in, **When** they add a Variant, **Then** they are asked to
   sign in and return to the same Product page.
5. **Given** a Cart, **When** the same Account signs in on another device, **Then** it sees the same
   Cart.

---

### User Story 2 - A Buyer changes the Cart (Priority: P1)

The Buyer changes a line's quantity or removes the line.

**Why this priority**: A Cart that only grows is not usable.

**Independent Test**: Change one line's quantity, remove another, and confirm the total follows.

**Acceptance Scenarios**:

1. **Given** a Cart line, **When** the Buyer sets its quantity from 1 to 99, **Then** the line and
   totals are updated.
2. **Given** a Cart line, **When** the Buyer removes it, **Then** it is gone.
3. **Given** a quantity below 1 or above 99, **When** it is submitted, **Then** it is refused and
   the Cart is unchanged.

---

### User Story 3 - A Buyer sees which lines cannot be bought (Priority: P2)

When something changes after a Variant was added, the Cart says so and says why.

**Why this priority**: Without it the problem appears only at Checkout, where it is more
frustrating.

**Independent Test**: Put four Variants in a Cart. Then unpublish one Product, suspend another's
Merchant, lower a third's stock and leave the fourth. Confirm three lines are marked with the right
reason and only the fourth counts in the total.

**Acceptance Scenarios**:

1. **Given** a line whose Product is unpublished or Removed, whose Merchant is suspended, or whose
   Variant no longer exists, **When** the Buyer opens the Cart, **Then** the line is marked as
   unavailable.
2. **Given** a line whose quantity is above the Variant's Availability, **When** the Buyer opens the
   Cart, **Then** it is marked as not having enough left and shows how many can be bought.
3. **Given** a marked line, **When** the Variant becomes buyable again, **Then** the mark disappears
   without any action.
4. **Given** a price change, **When** the Buyer opens the Cart, **Then** the current price is shown.
5. **Given** an Account that owns a Merchant, **When** one of its own Variants is in its Cart,
   **Then** the line is marked as its own Product and cannot be bought.

---

### Edge Cases

- The Buyer adds a Variant that is not buyable, for example because the Product was unpublished
  while the page was open. It is treated as not found.
- The Buyer adds more than is available. It is accepted and the line is marked, because a Cart holds
  no stock.
- The Cart already has 50 lines. Adding another Variant is refused; raising a quantity still works.
- Adding would take a line above 99. It is refused and the quantity is unchanged.
- The same Cart is changed from two tabs at once. No change is lost silently: the second one is
  applied on top or refused.
- A total too large to show exactly. The Cart reports the problem instead of a wrong number.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Every Account MUST have at most one Cart. It MUST persist across sessions and devices.
- **FR-002**: Cart operations MUST require sign-in and act only on the signed-in Account's Cart. No
  Account or Platform Operator can see another's.
- **FR-003**: A Buyer MUST be able to add a currently buyable Variant with a quantity. Adding a
  Variant that is already there MUST increase its quantity.
- **FR-004**: A Buyer MUST be able to set a line's quantity and remove a line.
- **FR-005**: A line's quantity MUST be 1 to 99, and a Cart MUST hold at most 50 lines.
- **FR-006**: A Cart MUST NOT store a price or reserve stock. Price, name, options and Availability
  MUST be read live on every view.
- **FR-007**: The Cart MUST group lines by Shop and show each line's total and the overall total of
  the lines that can be bought.
- **FR-008**: A line that cannot be bought MUST stay in the Cart, marked with one reason:
  unavailable, not enough left, or the Account's own Product. It MUST NOT count in the total.
- **FR-009**: A mark MUST disappear by itself once its cause is gone.
- **FR-010**: Adding or raising a quantity above Availability MUST be accepted and marked, not
  refused.
- **FR-011**: A line for a Variant that no longer exists MUST still be shown as unavailable and be
  removable.
- **FR-012**: The web app MUST show the number of Cart lines on every Marketplace page when signed
  in.
- **FR-013**: Buyers MUST see Availability only where a line lacks enough, and never stock.

### Key Entities

- **Cart**: An Account's working list of Variants, one per Account.
- **Cart line**: One Variant in a Cart with the quantity wanted.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A signed-in Buyer adds a Variant from its Product page in under 10 seconds.
- **SC-002**: A Cart with 50 lines from 20 Merchants is shown in under 1 second for 95% of views.
- **SC-003**: In automated tests, every reason in FR-008 is marked correctly and clears when its
  cause ends.
- **SC-004**: In automated tests, 0 attempts to read or change another Account's Cart succeed.

## Assumptions

- **Earlier design**: The rules and limits follow issue #146.
- **No guest Cart**: A Cart belongs to a signed-in Account, as the glossary says.
- **Out of scope**: Choosing only some lines to check out, saving for later (see 018), Reservations
  (007), Checkout (008), Shipping Fees and discounts.
- **Dependencies**: Product pages (002) and the suspension state (005).
