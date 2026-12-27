# Feature Specification: Traffic Overview

**Feature Branch**: `claude/project-thread-1ld7mc`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: a dashboard for Merchants with charts of Product views and popular search
keywords, with the data moved from PostgreSQL to ClickHouse. Views are not recorded today, so that
comes first.

## Overview

A Merchant cannot see whether anyone looks at its Products, or what Buyers search for. This feature
records Product views and searches, and adds a Traffic Overview to the Merchant Centre: views by day,
the most viewed Products and the most popular search keywords.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Merchant sees views of its Products over time (Priority: P1)

The Merchant opens the Traffic Overview, picks a period and sees total views, the change from the
period before and a chart by day.

**Why this priority**: It is the first answer to "is anyone looking?". It also needs views to be
recorded, which everything else builds on.

**Independent Test**: Open a Published Product a known number of times, then confirm the total and
today's bar.

**Acceptance Scenarios**:

1. **Given** a Published Product, **When** a visitor opens its page, **Then** one Product view is
   counted for its Merchant.
2. **Given** views in a period, **When** the Merchant chooses the period, **Then** it sees the total,
   the total of the period of equal length before, and a value for every day, including days without
   views.
3. **Given** a signed-in Account that owns the Merchant, **When** it opens its own Product, **Then** no
   view is counted.
4. **Given** two Merchants, **When** either opens the Traffic Overview, **Then** it sees only its own
   views.

---

### User Story 2 - A Merchant sees its most viewed Products (Priority: P1)

The Merchant sees its 10 most viewed Products of the period.

**Why this priority**: It says which Products draw interest, from the same data as User Story 1.

**Independent Test**: View one Product twice and another once, and confirm the order and counts.

**Acceptance Scenarios**:

1. **Given** views of several Products, **When** the period is shown, **Then** at most 10 Products are
   listed, most viewed first.
2. **Given** a viewed Product since unpublished or Removed, **When** the period is shown, **Then** it is
   still listed.

---

### User Story 3 - A Merchant sees what Buyers search for (Priority: P2)

The Merchant sees the 10 most popular Search keywords across the Marketplace, and how many views of
its own Products each one led to.

**Why this priority**: It guides naming and what to list next, once views are known.

**Independent Test**: Search for a word three times, open one result, and confirm 3 searches and 1 view.

**Acceptance Scenarios**:

1. **Given** searches that differ only in letter case or spacing, **When** they are counted, **Then**
   they count as one Search keyword.
2. **Given** a Product opened from search results, **When** the period is shown, **Then** the keyword
   shows that view for the Product's Merchant only.
3. **Given** a keyword searched fewer than 3 times in the period, **When** the period is shown, **Then**
   it is not listed.

---

### Edge Cases

- The figures cannot be read. The page says so and offers a retry. Browsing, searching and the rest
  of the Merchant Centre carry on.
- Recording a view or a search fails. The visitor notices nothing.
- A visitor views a Draft, Removed or unknown Product. Nothing is counted.
- The period before had no views. The change is shown as "new", not as a percentage.
- A view just before midnight counts for that day in Vietnam time.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Opening a Published Product's page MUST count one Product view, except when the signed-in
  Account owns the Product's Merchant.
- **FR-002**: Submitting a search in the Marketplace MUST count one search. Paging or changing the
  Category MUST NOT.
- **FR-003**: A Search keyword MUST be the searched text with surrounding spaces removed, inner spaces
  collapsed and letter case ignored. Vietnamese diacritics are kept.
- **FR-004**: A Product view that came from search results MUST keep its Search keyword.
- **FR-005**: The Traffic Overview MUST show, for the last 7, 30 or 90 days including today, total views,
  the total of the period before, views by day, the 10 most viewed Products and the 10 most popular
  Search keywords.
- **FR-006**: Views by day MUST be shown as a chart and be readable as a table.
- **FR-007**: A Merchant MUST see only its own views. Search counts are Marketplace-wide.
- **FR-008**: Nothing recorded may identify the visitor: no Account, address or device. A keyword MUST
  be searched at least 3 times in the period before any Merchant sees it.
- **FR-009**: Recording and reporting MUST NOT make browsing or searching fail.
- **FR-010**: A day MUST be a calendar day in Vietnam time, as in the Sales Overview (023 FR-011).
- **FR-011**: `CONTEXT.md` MUST gain Traffic Overview, Product view and Search keyword.

### Key Entities

- **Product view**: One opening of a Published Product's page: the Product, its Merchant, when, and the
  Search keyword that led to it, if any.
- **Product search**: One submitted search: its Search keyword and when.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A view or search appears in the Traffic Overview within 10 seconds.
- **SC-002**: With 1,000,000 views recorded, a 90-day Traffic Overview is computed in under 1 second.
- **SC-003**: In automated tests, 100% of figures match the views and searches made.

## Assumptions

- **Name**: The glossary avoids "dashboard", so the page is the Traffic Overview, next to the planned
  Sales Overview (023), which leaves page views out of scope.
- **Out of scope**: Unique visitors, conversion, bot filtering, limits on inflated counts, removal of old
  records, download as a file, and figures for Platform Operators.
- **History**: Counting starts when this ships. Nothing earlier can be reconstructed.
