# Feature Specification: Product Reviews

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 14: Reviews and ratings)

## Overview

Buyers cannot tell a good Product from a bad one. This feature lets a Buyer who really bought a
Product, and whose Order is Completed, leave a Review with a rating from 1 to 5. Product and Shop
pages show the average, and the Merchant can reply once.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer reviews a Product they bought (Priority: P1)

From a Completed Order the Buyer rates each Product and may add a text.

**Why this priority**: Without Reviews there is nothing to show.

**Independent Test**: Complete an Order with two Products and review one. Confirm the Review appears
on that Product only, and that an Account without a Completed Order cannot review it.

**Acceptance Scenarios**:

1. **Given** a Completed Order, **When** the Buyer rates a Product in it from 1 to 5 with an
   optional text, **Then** the Review appears on the Product page.
2. **Given** a Product the Account never bought, or an Order that is not Completed, **When** it
   tries to review, **Then** it is refused.
3. **Given** a Product already reviewed for that Order, **When** the Buyer reviews it again,
   **Then** the existing Review is changed instead of adding a second one.

---

### User Story 2 - Buyers read Reviews (Priority: P1)

Anyone sees a Product's average rating and count in lists and on its page, and its Reviews, newest
first.

**Why this priority**: It is what other Buyers gain.

**Independent Test**: With ratings 5, 4 and 3, confirm 4.0 and a count of 3 in the list, on the
Product page and on the Shop page.

**Acceptance Scenarios**:

1. **Given** Reviews, **When** a visitor opens the Product, **Then** they see the average to one
   decimal, the count, how many there are per rating, and the Reviews.
2. **Given** a Review, **When** a visitor reads it, **Then** they see the rating, text, date, the
   Variant bought and a masked name.
3. **Given** no Reviews, **When** a visitor opens the Product, **Then** it says so instead of
   showing 0.

---

### User Story 3 - A Merchant replies (Priority: P2)

The Merchant answers a Review once, publicly.

**Why this priority**: Fair to Merchants, but Reviews are useful without it.

**Independent Test**: Reply as the owning Merchant and confirm it shows under the Review. Confirm
another Merchant cannot.

**Acceptance Scenarios**:

1. **Given** a Review of its Product, **When** the Merchant replies, **Then** the reply shows under
   it.
2. **Given** another Merchant's Product, **When** a Merchant tries to reply, **Then** it is refused.

---

### User Story 4 - A Platform Operator removes a Review (Priority: P3)

A Platform Operator removes an abusive Review, with its reply, and the average follows.

**Why this priority**: Needed before the Marketplace is public.

**Independent Test**: Remove one of three Reviews and confirm the average and count change
everywhere.

**Acceptance Scenarios**:

1. **Given** a Review, **When** a Platform Operator removes it, **Then** nobody sees it, it no
   longer counts, and its Buyer cannot review that Order's Product again.
2. **Given** a Merchant, **When** it tries to remove a Review, **Then** it is refused.

---

### Edge Cases

- The same Buyer bought the Product in two Orders. They may review it once per Order, and both
  count.
- An Order has two Variants of one Product. They share one Review, which names both.
- The Product is unpublished or Removed. Its Reviews are hidden with it and return if it does.
- The text contains markup or links. They are shown as plain text.
- The Buyer changes the Review after the Merchant replied. The reply stays and the Review is marked
  as edited.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A Buyer MUST be able to review each Product of their own Completed Order once, with a
  whole rating from 1 to 5 and an optional text of at most 2,000 characters.
- **FR-002**: A Review MUST be possible for 30 days after the Order is Completed, and changeable by
  its Buyer for the same time.
- **FR-003**: Reviews MUST be readable without signing in, newest first, paginated, and filterable
  by rating.
- **FR-004**: Product lists and pages MUST show the average rating and the count. Shop pages MUST
  show the same across the Shop's Products.
- **FR-005**: The Buyer's name MUST be masked. No Order, Account or address detail may be shown, to
  the Merchant either.
- **FR-006**: The owning Merchant MUST be able to reply once per Review, with at most 1,000
  characters, and to change or delete the reply. A Suspended Merchant cannot.
- **FR-007**: Platform Operators MUST be able to remove a Review with a reason. Merchants MUST NOT.
- **FR-008**: Averages and counts MUST include exactly the visible Reviews.
- **FR-009**: Text MUST be shown as plain text.
- **FR-010**: `CONTEXT.md` MUST gain Review and Rating.

### Key Entities

- **Review**: A Buyer's rating and optional text for one Product of one Completed Order, with the
  Variants bought and an optional reply.
- **Rating**: A whole number from 1 to 5.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A Buyer reviews a Product in under 1 minute.
- **SC-002**: A new, changed or removed Review is reflected in every average within 10 seconds.
- **SC-003**: In automated tests, 100% of Reviews without a matching Completed Order are refused.
- **SC-004**: The browsing speed target of feature 002 still holds with 100,000 Reviews.

## Assumptions

- **Refunded Orders**: They never complete, so they cannot be reviewed.
- **Masked name**: The first and last letter of the display name the identity provider holds.
- **Out of scope**: Images or video in Reviews, marking a Review as helpful, reporting Reviews and
  rewards for reviewing.
- **Dependencies**: Feature 012, which completes Orders.
