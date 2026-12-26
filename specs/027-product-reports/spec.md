# Feature Specification: Product Reports

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 25: Buyers report Products, moderation queue)

## Overview

Platform Operators can remove a Product, but only if they come across it. This feature lets any
Account report a Published Product, and gives Platform Operators one list to work through.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - An Account reports a Product (Priority: P1)

From a Product page a signed-in Account reports it with a reason.

**Why this priority**: Without Product Reports there is nothing to work through.

**Independent Test**: Report a Product and confirm the thank-you message, that it stays visible, and
that a second report by the same Account is refused.

**Acceptance Scenarios**:

1. **Given** a Published Product, **When** an Account reports it with a reason, **Then** the Product
   Report is recorded and the Product stays visible.
2. **Given** an open Product Report by the same Account, **When** it reports the Product again,
   **Then** it is told that it already did.
3. **Given** a visitor who is not signed in, **When** they report, **Then** they are asked to sign
   in and return to the page.

---

### User Story 2 - A Platform Operator works through the list (Priority: P1)

The Platform Operator sees reported Products, most reported first, reads the reasons, and removes
the Product or dismisses the Product Reports.

**Why this priority**: A report nobody handles is worthless.

**Independent Test**: With Products reported 3 times and once, confirm the order. Remove one and
dismiss the other, and confirm the list is empty.

**Acceptance Scenarios**:

1. **Given** open Product Reports, **When** a Platform Operator opens the list, **Then** each
   Product appears once with the number of reports, their reasons and the date of the first.
2. **Given** a reported Product, **When** it is removed, **Then** it is Removed and all of its open
   Product Reports are closed as upheld.
3. **Given** a reported Product, **When** the Product Reports are dismissed, **Then** it stays
   visible and leaves the list. A new report brings it back.
4. **Given** an Account that is not a Platform Operator, **When** it opens the list, **Then** it is
   refused.

---

### Edge Cases

- Two Platform Operators handle the same Product at once. The first decision counts, and the second
  is told.
- A new report arrives while a Platform Operator is dismissing. It is not dismissed unread.
- The Product was unpublished or changed since. The list says so and it can still be handled.
- The Product is removed without using the list. Its Product Reports close as upheld.
- An Account reports its own Product. It is refused.
- An Account reports very many Products. It is limited to 20 a day.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A signed-in Account MUST be able to report a Published Product, except its own, with a
  reason from a list (prohibited, counterfeit, misleading, offensive, other) and an optional text of
  at most 1,000 characters. "Other" requires the text.
- **FR-002**: An Account MUST have at most one open Product Report per Product and at most 20 new
  ones a day.
- **FR-003**: Reporting MUST NOT by itself change or hide a Product.
- **FR-004**: Platform Operators MUST see each Product with open Product Reports once, most reports
  first, then oldest, and can filter by reason.
- **FR-005**: Platform Operators MUST be able to remove the Product, or dismiss the Product Reports
  they have seen, with a note.
- **FR-006**: A decision MUST close exactly the Product Reports it covers and record who decided and
  when.
- **FR-007**: The Merchant MUST NOT learn that its Product was reported or by whom. If the Product
  is removed, it learns only that.
- **FR-008**: The reporting Account MUST be visible to Platform Operators only.
- **FR-009**: `CONTEXT.md` MUST gain Product Report.

### Key Entities

- **Product Report**: One Account's notice about one Product: reason, text, time, and whether it is
  open, upheld or dismissed.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: An Account reports a Product in under 30 seconds.
- **SC-002**: A Platform Operator handles a reported Product in under 1 minute, without leaving the
  list except to view it.
- **SC-003**: In automated tests, 0 responses to a Merchant reveal a Product Report.

## Assumptions

- **No automatic hiding**: Any number of reports only raises a Product in the list, so that rivals
  cannot take a Product down.
- **Out of scope**: Reporting Shops, Reviews or messages, telling the reporting Account the outcome,
  and appeals.
- **Dependencies**: Feature 002 only.
