# Feature Specification: Wishlist and Followed Shops

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 15: wishlist and following a Shop)

## Overview

Buyers who are not ready to buy have no way to remember what they liked. This feature adds a
Wishlist of Products and lets a Buyer follow Shops to see what they newly publish.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer keeps Products in a Wishlist (Priority: P1)

The Buyer marks a Product anywhere it appears and finds it again in their Wishlist.

**Why this priority**: It is the simplest and most used part.

**Independent Test**: Add two Products, sign in on another device, confirm both are there, and
remove one.

**Acceptance Scenarios**:

1. **Given** a Published Product, **When** the Buyer adds it, **Then** it is in their Wishlist and
   marked everywhere they see it.
2. **Given** a Product in the Wishlist, **When** the Buyer removes it, **Then** it is gone.
3. **Given** a Wishlist, **When** the Buyer opens it, **Then** each Product shows its current price
   and whether it is available, newest addition first.
4. **Given** a visitor who is not signed in, **When** they add a Product, **Then** they are asked to
   sign in and return to the same page.

---

### User Story 2 - A Buyer follows a Shop (Priority: P2)

The Buyer follows a Shop and sees new Products from all the Shops they follow in one list.

**Why this priority**: It brings Buyers back, but builds on Shops they already know.

**Independent Test**: Follow two of three Shops, publish a Product in each, and confirm only the two
followed ones appear.

**Acceptance Scenarios**:

1. **Given** a Shop page, **When** the Buyer follows it, **Then** the page says so and the number of
   followers rises by one.
2. **Given** followed Shops, **When** the Buyer opens the list, **Then** they see those Shops'
   Published Products, newest first.
3. **Given** a followed Shop, **When** the Buyer stops following, **Then** its Products leave the
   list.

---

### Edge Cases

- A Product in the Wishlist is unpublished, Removed or its Merchant suspended. It stays as
  unavailable, without details Buyers may not see, and returns by itself.
- A followed Shop's Merchant is suspended. It is shown as unavailable and returns by itself.
- The same Product is added twice, or a Shop followed twice. Nothing changes.
- The Wishlist has 200 Products. Adding another is refused.
- A Buyer opens their own Shop. They cannot follow it.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: An Account MUST be able to add Published Products to its one Wishlist, at most 200,
  and remove them.
- **FR-002**: A Wishlist MUST hold Products, not Variants, and reserve nothing.
- **FR-003**: Prices and Availability MUST be read live.
- **FR-004**: A Product that Buyers may no longer see MUST stay as unavailable, showing only that it
  is unavailable and when it was added.
- **FR-005**: An Account MUST be able to follow and stop following any Shop except its own, at most
  500.
- **FR-006**: The followed list MUST show Published Products of followed Shops, newest first,
  paginated.
- **FR-007**: A Shop page MUST show how many Accounts follow it. Who they are MUST NOT be shown to
  anyone.
- **FR-008**: Wishlist and followed Shops MUST be visible only to their Account.
- **FR-009**: Lists, Product pages and Shop pages MUST show a signed-in Buyer what they already
  added or follow.
- **FR-010**: Repeating an action MUST have no further effect.
- **FR-011**: `CONTEXT.md` MUST gain Wishlist and Follow, and keep Wishlist distinct from Cart,
  which today lists it as a word to avoid.

### Key Entities

- **Wishlist**: An Account's list of Products it likes, with when each was added.
- **Follow**: An Account's interest in one Shop.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Adding a Product or following a Shop takes one action and shows within 1 second.
- **SC-002**: A Wishlist of 200 Products opens in under 1 second for 95% of views.
- **SC-003**: A newly Published Product appears in its followers' list within 10 seconds.
- **SC-004**: In automated tests, 0 attempts to read another Account's Wishlist or followed Shops
  succeed.

## Assumptions

- **Out of scope**: Several or shared Wishlists, telling a Merchant who likes its Products, and
  messages about price drops (019 could add them).
- **Dependencies**: Features 002 and 005. It can be built before the Cart.
