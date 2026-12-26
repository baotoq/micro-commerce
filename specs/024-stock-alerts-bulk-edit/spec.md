# Feature Specification: Low-stock Alerts and Bulk Editing

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 21: low-stock alerts and bulk stock editing)

## Overview

Stock drops with every Order, but a Merchant sees it only by opening each Product. This feature
shows which Variants are running low and lets the Merchant change stock and prices of many Variants
on one page.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Merchant sees what is running low (Priority: P1)

The Merchant Centre lists Variants whose Availability is at or below a threshold.

**Why this priority**: Running out loses sales, and knowing is the first step.

**Independent Test**: With a threshold of 5 and Variants at 0, 5 and 6, confirm the first two are
listed, lowest first.

**Acceptance Scenarios**:

1. **Given** a threshold, **When** Availability falls to it or below, **Then** the Variant is listed
   with its stock, reserved quantity and Availability.
2. **Given** a listed Variant, **When** its stock is raised above the threshold, **Then** it leaves
   the list.
3. **Given** a Product with its own threshold, **When** the list is made, **Then** that one counts
   instead of the Merchant's.

---

### User Story 2 - A Merchant changes many Variants at once (Priority: P1)

The Merchant edits stock and prices in one table, across Products, and saves once.

**Why this priority**: Restocking 50 Variants one Product at a time takes an hour.

**Independent Test**: Change 20 Variants of 8 Products, one with a negative stock. Confirm the 7
valid Products are saved and the eighth is unchanged with its error shown in its row.

**Acceptance Scenarios**:

1. **Given** changed rows, **When** the Merchant saves, **Then** each Product is saved or refused as
   a whole and every row shows its result.
2. **Given** units sold while the table was open, **When** the Merchant saves that Variant's stock,
   **Then** the change is refused with the current stock, and nothing is overwritten.
3. **Given** several selected rows, **When** the Merchant adds 10 to each stock or changes each
   price by a percentage, **Then** the new values are shown before saving.

---

### User Story 3 - A Merchant is told when stock runs low (Priority: P3)

The Merchant gets one Notification when a Variant reaches its threshold.

**Why this priority**: Convenient, and needs feature 019.

**Independent Test**: Sell a Variant from 6 to 4 in two Orders and confirm one Notification. Restock
and sell again, and confirm a second.

**Acceptance Scenarios**:

1. **Given** Availability above the threshold, **When** it falls to it or below, **Then** one
   Notification is sent, and no other until it was above again.

---

### Edge Cases

- A Checkout expires and Availability rises above the threshold. The Variant leaves the list.
- A Variant was removed while the table was open. Its Product is refused with that reason.
- A price change by a percentage gives a fraction or 0. It is rounded to a whole unit and never
  below 1.
- Leaving with unsaved changes. The Merchant is warned.
- A Removed Product. It is neither listed nor editable.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A Merchant MUST have one low-stock threshold, 5 by default, from 0 to 9,999, and MUST
  be able to set another for a Product.
- **FR-002**: The Merchant Centre MUST list Variants of Published and Draft Products whose
  Availability is at or below their threshold, lowest first, and show how many there are.
- **FR-003**: A Merchant MUST be able to edit stock and price of up to 200 Variants in one table,
  found by Product name, Category or low stock.
- **FR-004**: A Merchant MUST be able to add to, subtract from or set the stock, and set or change
  by a percentage the price, of all selected rows.
- **FR-005**: Saving MUST follow the rules for a single Product. Each Product is saved as a whole or
  not at all, independently of the others.
- **FR-006**: Every row MUST show whether it was saved, and if not, why. Refused rows keep what the
  Merchant typed.
- **FR-007**: A change based on outdated stock or price MUST be refused and show the current value.
- **FR-008**: One Notification MUST be sent each time a Variant falls to its threshold from above
  it.
- **FR-009**: All of this MUST act only on the signed-in Account's Merchant, and MUST be refused for
  a Suspended Merchant except reading.
- **FR-010**: `CONTEXT.md` MUST gain Low-stock Threshold.

### Key Entities

- **Low-stock Threshold**: The Availability at or below which a Variant counts as running low, for a
  Merchant or one Product.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A Merchant updates the stock of 50 Variants in under 3 minutes.
- **SC-002**: Saving 200 Variants shows every result in under 5 seconds.
- **SC-003**: In a test with Orders shipping during bulk edits, 0 stock changes are lost.
- **SC-004**: A Variant appears in the list within 10 seconds of reaching its threshold.

## Assumptions

- **Whole Products**: One Product is saved as a whole because the constitution allows one aggregate
  per change.
- **Out of scope**: Suggested reorder quantities, suppliers, several warehouses and a history of
  stock changes.
- **Dependencies**: Feature 007. User Story 3 also needs 019.
