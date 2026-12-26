# Feature Specification: Saved Addresses

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 13: address book)

## Overview

At every Checkout the Buyer types the Delivery Address again. This feature lets an Account keep
Saved Addresses, choose a default, and pick one at Checkout.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer uses a Saved Address at Checkout (Priority: P1)

The Checkout page offers the Buyer's Saved Addresses, with the default already chosen.

**Why this priority**: It is where the time is saved.

**Independent Test**: Save two addresses, open Checkout, confirm the default is chosen, pick the
other and place the Checkout. Confirm it has the picked address.

**Acceptance Scenarios**:

1. **Given** a default Saved Address, **When** the Buyer opens Checkout, **Then** it is chosen and
   its Shipping Fees are shown.
2. **Given** several Saved Addresses, **When** the Buyer picks another or types a new one, **Then**
   the Checkout uses that one.
3. **Given** a new address typed at Checkout, **When** the Buyer asks to keep it and the Checkout is
   placed, **Then** it becomes a Saved Address.
4. **Given** a placed Checkout, **When** its Saved Address is edited or deleted, **Then** the
   Checkout and its Orders keep the original.

---

### User Story 2 - A Buyer manages Saved Addresses (Priority: P2)

The Buyer adds, edits, deletes and sets the default.

**Why this priority**: Saving at Checkout is enough to start.

**Independent Test**: Add three, change the default, delete it, and confirm another becomes the
default.

**Acceptance Scenarios**:

1. **Given** no Saved Address, **When** the Buyer adds the first, **Then** it is the default.
2. **Given** several, **When** the Buyer sets another as default, **Then** exactly that one is.
3. **Given** the default is deleted, **When** others remain, **Then** the most recently used becomes
   the default.
4. **Given** an invalid address, **When** the Buyer saves it, **Then** every invalid field is named
   and nothing changes.

---

### Edge Cases

- The Account already has 10. Adding another is refused, including from Checkout, where the Checkout
  itself still succeeds.
- Two tabs set different defaults. The last one wins, and there is exactly one.
- A province leaves the official list. The Saved Address is marked and must be corrected before use.
- Another Account's Saved Address is requested directly. It is not found.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: An Account MUST be able to add, edit, delete and list its own Saved Addresses, at most
  10.
- **FR-002**: A Saved Address MUST have the same fields and rules as a Delivery Address, plus an
  optional label of at most 30 characters.
- **FR-003**: An Account with Saved Addresses MUST have exactly one default.
- **FR-004**: Checkout MUST offer the Saved Addresses with the default chosen, and still accept a
  typed address.
- **FR-005**: A Buyer MUST be able to keep an address typed at Checkout. Failing to keep it MUST NOT
  stop the Checkout.
- **FR-006**: A Checkout MUST copy the address. Later changes to the Saved Address have no effect on
  it.
- **FR-007**: Saved Addresses MUST be visible only to their Account, and MUST NOT appear in logs or
  traces.
- **FR-008**: Deleting a Saved Address MUST remove it for good.
- **FR-009**: `CONTEXT.md` MUST gain Saved Address and how it differs from a Delivery Address.

### Key Entities

- **Saved Address**: An address an Account keeps for later Checkouts, with an optional label and
  whether it is the default.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A returning Buyer goes from the Cart to a placed Checkout in under 30 seconds.
- **SC-002**: In automated tests, 0 attempts to read or change another Account's Saved Addresses
  succeed.
- **SC-003**: 100% of placed Checkouts keep their address after the Saved Address changes.

## Assumptions

- **Out of scope**: Address suggestions, maps, and checking that an address exists.
- **Dependencies**: Feature 008, and 011 for Shipping Fees by province.
