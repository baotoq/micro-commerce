# Feature Specification: Product Sorting and Filters

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 12: sort and filter by price and Availability)

## Overview

Buyers can search by words, Category and Shop, but the order is fixed and they cannot narrow by
price. This feature adds sorting, a price range and an "available only" filter to browsing, search
and Shop pages.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer sorts Products (Priority: P1)

The Buyer orders the list by newest, lowest price or highest price.

**Why this priority**: Comparing prices is what a shared Marketplace is for.

**Independent Test**: With Products of known prices, sort each way across two pages and confirm the
order and that no Product repeats or is missing.

**Acceptance Scenarios**:

1. **Given** a list of Products, **When** the Buyer sorts by lowest price, **Then** they are ordered
   by each Product's lowest Variant price, rising.
2. **Given** the same list, **When** the Buyer sorts by highest price, **Then** they are ordered by
   each Product's highest Variant price, falling.
3. **Given** search words and no chosen order, **When** results appear, **Then** they are ordered by
   relevance, as today.

---

### User Story 2 - A Buyer filters by price and Availability (Priority: P1)

The Buyer sets a minimum or maximum price and can hide Products with nothing available.

**Why this priority**: It is the most common way to narrow a long list.

**Independent Test**: Filter 100,000 to 200,000 with "available only" and confirm exactly the
matching Products appear.

**Acceptance Scenarios**:

1. **Given** a price range, **When** the list is shown, **Then** it has exactly the Products with at
   least one Variant priced within the range, limits included.
2. **Given** "available only", **When** the list is shown, **Then** Products whose Variants are all
   unavailable are left out.
3. **Given** both filters, **When** the list is shown, **Then** at least one Variant meets both at
   once.

---

### User Story 3 - A Buyer keeps and shares a view (Priority: P2)

Search, filters, order and page are part of the page's address.

**Why this priority**: Losing the filters after opening a Product is annoying, but browsing works.

**Independent Test**: Filter and sort, open a Product, go back, and open the address in another
browser. Confirm the same view each time.

**Acceptance Scenarios**:

1. **Given** a filtered list, **When** the Buyer opens a Product and goes back, **Then** the same
   list is shown.
2. **Given** filters in use, **When** the Buyer clears them, **Then** the full list returns.

---

### Edge Cases

- The minimum is above the maximum. The Buyer sees an error naming the fields.
- Only one limit is given. The other side is open.
- Many Products have the same price. Paging still shows each exactly once.
- Nothing matches. An empty result offers to clear the filters.
- An address contains an unknown order. It is an error, not a silent default.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Buyers MUST be able to sort by newest, lowest price, highest price and, when
  searching, relevance.
- **FR-002**: The default order MUST stay relevance when searching and newest otherwise.
- **FR-003**: Every order MUST be stable, so that paging never repeats or skips a Product while the
  Catalog is unchanged.
- **FR-004**: Buyers MUST be able to give a minimum price, a maximum price or both, in whole units.
- **FR-005**: A Product MUST match a price range if at least one of its Variants is within it,
  limits included.
- **FR-006**: Buyers MUST be able to show only Products with an available Variant. Combined with a
  price range, one Variant MUST meet both.
- **FR-007**: Sorting and filters MUST combine with search, Category, Shop and paging, on the
  Marketplace and on Shop pages.
- **FR-008**: Invalid values MUST be refused with an error naming each field.
- **FR-009**: The current view MUST be restorable from its address.
- **FR-010**: Visibility rules MUST be unchanged: only Published Products of Merchants that are not
  suspended.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: With 10,000 Published Products, 95% of requests with any combination show results in
  under 1 second.
- **SC-002**: In automated tests, paging through every order returns each matching Product exactly
  once.
- **SC-003**: A Buyer finds the cheapest available Product in a Category in under 15 seconds.

## Assumptions

- **Availability**: Uses the definition in force: stock until feature 007, stock less Reservations
  after it.
- **Out of scope**: Sorting by rating (017) or units sold, filtering by option values, and counts
  per filter.
- **Dependencies**: Feature 002 only, so it can be built at any time.
