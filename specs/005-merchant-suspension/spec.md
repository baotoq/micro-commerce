# Feature Specification: Merchant Suspension

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 24: suspend and reinstate a Merchant)

## Overview

`CONTEXT.md` defines a Suspended Merchant, and feature 002 left suspension out on purpose. Today a
Platform Operator can only remove Products one at a time. This feature lets a Platform Operator
suspend a whole Merchant and reinstate it. While suspended, its Products and Shop disappear from the
Marketplace and it cannot change anything it sells. Reinstating brings everything back as it was.

It comes before the Cart so that every Buying feature can rely on one answer to "may this Merchant
sell?".

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Platform Operator suspends a Merchant (Priority: P1)

A Platform Operator finds a Merchant, suspends it with a reason, and its Products and Shop page
disappear from the Marketplace.

**Why this priority**: It is the protective action the feature exists for.

**Independent Test**: With two Merchants that have Published Products, suspend one. Confirm that its
Products are gone from browsing and search and its Shop page is not found, while the other Merchant
is unaffected.

**Acceptance Scenarios**:

1. **Given** Merchants on the Marketplace, **When** a Platform Operator opens the Merchant list,
   **Then** they see each Merchant's Shop name and whether it is suspended, and can search by Shop
   name.
2. **Given** an active Merchant, **When** a Platform Operator suspends it with a reason, **Then**
   its Products leave browsing, search and its Shop page. Opening a Product, its images or the Shop
   page directly is not found.
3. **Given** a Merchant that is already suspended, **When** it is suspended again, **Then** nothing
   changes and the original reason and time are kept.
4. **Given** an Account that is not a Platform Operator, **When** it tries to list, suspend or
   reinstate Merchants, **Then** it is refused.

---

### User Story 2 - A Suspended Merchant understands its situation (Priority: P2)

The owner of a Suspended Merchant can still sign in and read the Merchant Centre. They see that they
are suspended and why, but cannot change their Shop or Products.

**Why this priority**: Without it the Merchant only sees unexplained failures.

**Independent Test**: Suspend a Merchant, sign in as its owner, and confirm the notice is shown, the
Product list is readable and every change is refused with a message naming the suspension.

**Acceptance Scenarios**:

1. **Given** a Suspended Merchant, **When** its owner opens the Merchant Centre, **Then** they see a
   notice with the reason and the date, and can still read their Products and Shop details.
2. **Given** a Suspended Merchant, **When** its owner tries to edit the Shop, or create, edit,
   publish, unpublish or change the images of a Product, **Then** it is refused because the Merchant
   is suspended.
3. **Given** a Suspended Merchant, **When** its owner browses the Marketplace as a Buyer, **Then**
   they can do so normally.

---

### User Story 3 - A Platform Operator reinstates a Merchant (Priority: P2)

A Platform Operator reinstates a Suspended Merchant, and its Shop and Published Products return.

**Why this priority**: A suspension that cannot be undone makes every mistake permanent.

**Independent Test**: Reinstate the suspended Merchant and confirm that exactly the Products that
were Published before are visible again.

**Acceptance Scenarios**:

1. **Given** a Suspended Merchant with Published, Draft and Removed Products, **When** it is
   reinstated, **Then** only its Published Products are visible to Buyers and every status is
   unchanged.
2. **Given** a reinstated Merchant, **When** its owner opens the Merchant Centre, **Then** the
   notice is gone and they can make changes again.

---

### Edge Cases

- A Merchant saves a Product at the same moment it is suspended. Either the save finishes first and
  the Product is then hidden, or the save is refused. It is never visible to Buyers afterwards.
- A Platform Operator suspends the Merchant their own Account owns. It is allowed.
- A Platform Operator removes a Product of a Suspended Merchant. It is allowed, and the Product
  stays Removed after reinstatement.
- Suspension and reinstatement arrive in quick succession. The last action wins everywhere.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Platform Operators MUST be able to list Merchants, page through them, search by Shop
  name and filter by suspended or active.
- **FR-002**: Platform Operators MUST be able to suspend an active Merchant with a required reason
  of at most 500 characters, and to reinstate a Suspended Merchant.
- **FR-003**: Only Platform Operators MUST be able to do so.
- **FR-004**: Repeating a suspension or reinstatement MUST have no further effect.
- **FR-005**: While a Merchant is suspended, its Products, their images and its Shop page MUST be
  absent from every Buyer view and not found when opened directly.
- **FR-006**: Suspension MUST NOT change the status of any Product.
- **FR-007**: A Suspended Merchant's owner MUST be able to read their Shop details and Products.
- **FR-008**: Every change to a Suspended Merchant's Shop or Products by its owner MUST be refused
  with a message that names the suspension.
- **FR-009**: The Merchant Centre MUST show a Suspended Merchant the reason and date.
- **FR-010**: The reason MUST be visible only to Platform Operators and the Merchant's owner.
- **FR-011**: Suspension and reinstatement MUST be announced to other areas, so that later features
  can refuse new Checkouts with that Merchant's Variants.
- **FR-012**: Suspension MUST NOT affect anything already placed. A Checkout awaiting Payment and
  in-flight Orders carry on normally once those features exist, and the Merchant can still fulfil
  them.

### Key Entities

- **Suspended Merchant**: A Merchant a Platform Operator has barred from selling, with the reason
  and the time it was suspended.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A suspended Merchant's Products are gone from every Buyer view within 5 seconds.
- **SC-002**: In automated tests, 100% of Shop and Product changes by a Suspended Merchant are
  refused.
- **SC-003**: After reinstatement, 100% of previously Published Products are visible again and no
  others.
- **SC-004**: A Platform Operator can find and suspend a named Merchant in under 1 minute.

## Assumptions

- **Earlier design**: The rules follow issue #108. Its technology choices do not carry over.
- **Reason**: Issue #108 had no reason. It is added because the Merchant has to be told why.
- **Out of scope**: Timed suspensions, appeals, warning the Merchant by email (see 019) and a
  history of past suspensions (see 028).
- **Money**: Suspension does not stop a Merchant from withdrawing what it already earned. The
  glossary limits suspension to selling (see 014).
