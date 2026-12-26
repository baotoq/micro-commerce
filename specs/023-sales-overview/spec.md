# Feature Specification: Sales Overview

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 20: sales figures and best-selling Products)

## Overview

A Merchant with more than a few Orders cannot see how its business is doing. This feature adds a
Sales Overview to the Merchant Centre: sales over a period, how they compare with the period before,
which Products sell best and what needs attention now.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Merchant sees its sales over a period (Priority: P1)

The Merchant picks a period and sees sales, Orders, units and the average per Order, with a chart by
day.

**Why this priority**: It answers the first question every Merchant has.

**Independent Test**: With a prepared set of Orders over 60 days, choose the last 30 and confirm
every figure against a calculation by hand.

**Acceptance Scenarios**:

1. **Given** Orders in a period, **When** the Merchant chooses it, **Then** it sees total sales,
   number of Orders, units sold and average sales per Order.
2. **Given** a chosen period, **When** figures are shown, **Then** each shows its change from the
   period of equal length before.
3. **Given** a period, **When** the chart is shown, **Then** every day has a value, including days
   without sales.

---

### User Story 2 - A Merchant sees what needs attention (Priority: P1)

The top of the page shows how many Orders are To Ship, how many are close to their deadline and how
many Return Requests await an answer.

**Why this priority**: Missing these costs the Merchant money.

**Independent Test**: Prepare two Orders To Ship, one of them due within a day, and one Return
Request. Confirm the counts and that each leads to the matching list.

**Acceptance Scenarios**:

1. **Given** open work, **When** the Merchant opens the Sales Overview, **Then** the counts are
   shown and each leads to its list.

---

### User Story 3 - A Merchant sees its best-selling Products (Priority: P2)

The Merchant sees its top 10 Products for the period by sales or by units.

**Why this priority**: It guides what to restock, after the totals are known.

**Independent Test**: Confirm that the order differs correctly between sales and units.

**Acceptance Scenarios**:

1. **Given** sales in a period, **When** the Merchant orders by sales or units, **Then** the top 10
   are shown with both figures.
2. **Given** a Product since unpublished or Removed, **When** it sold in the period, **Then** it
   still appears.

---

### Edge Cases

- No sales in the period. It says so, and nothing is divided by zero.
- The earlier period had no sales. The change is shown as "new", not as a percentage.
- An Order is Cancelled or Refunded later. It leaves the figures of the day it was Paid.
- An Order is Paid just before midnight. It counts for that day in the Marketplace's time zone.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The Merchant Centre MUST show, for a chosen period, total sales, number of Orders,
  units sold and average sales per Order.
- **FR-002**: Sales MUST be the Order line totals after discounts and without Shipping Fees, of
  Orders that are neither Cancelled nor Refunded, counted on the day the Checkout was Paid.
- **FR-003**: Commission and net earnings MUST be shown for the Orders Completed in the period,
  separately from sales.
- **FR-004**: Periods MUST include today, the last 7, 30 and 90 days, and any range of at most 366
  days.
- **FR-005**: Each figure MUST show its change from the period of equal length before.
- **FR-006**: Sales by day MUST be shown as a chart and be readable as a table.
- **FR-007**: The 10 best-selling Products MUST be shown by sales or by units, using the names at
  the time of purchase if the Product is gone.
- **FR-008**: The page MUST show the numbers of Orders To Ship, Orders due within 1 day and Return
  Requests awaiting an answer, each leading to its list.
- **FR-009**: A Merchant MUST see only its own figures. No Buyer may be identifiable.
- **FR-010**: The page MUST say how current its figures are, at most 5 minutes old. The counts in
  FR-008 MUST be current.
- **FR-011**: A day MUST be a calendar day in the Marketplace's one time zone, Vietnam time.
- **FR-012**: `CONTEXT.md` MUST gain Sales Overview and define Sales.

### Key Entities

- **Sales figure**: Sales, Orders and units of one Merchant on one day, and per Product.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: For a Merchant with 100,000 Orders, 95% of views of any period appear in under 2
  seconds.
- **SC-002**: In automated tests with prepared Orders, 100% of figures match those calculated by
  hand.
- **SC-003**: A Merchant finds its best-selling Product of the last 30 days in under 15 seconds.

## Assumptions

- **Name**: The glossary avoids "dashboard", so the page is called Sales Overview.
- **Out of scope**: Page views and conversion, forecasts, download as a file, and figures across the
  Marketplace for Platform Operators.
- **Dependencies**: Features 010 and 012. Return Requests (013) and discounts (022) count once they
  exist.
