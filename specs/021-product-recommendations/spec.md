# Feature Specification: Similar and Recently Viewed Products

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 18: similar and recently viewed Products)

## Overview

A Buyer who opens a Product that is not quite right has to search again. This feature shows similar
Products on each Product page and remembers what the Buyer viewed recently.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer sees similar Products (Priority: P1)

A Product page shows up to 12 other Products like it, from any Merchant.

**Why this priority**: It helps every visitor, signed in or not.

**Independent Test**: With several mugs and one lamp, open a mug and confirm that other mugs are
shown and the lamp is not.

**Acceptance Scenarios**:

1. **Given** other Products in the same Category, **When** a visitor opens a Product, **Then** up to
   12 are shown, those with the most similar name first.
2. **Given** fewer than 12 in that Category, **When** the page is shown, **Then** Products from
   sibling Categories follow.
3. **Given** no similar Product, **When** the page is shown, **Then** the section is left out.

---

### User Story 2 - A Buyer returns to what they viewed (Priority: P2)

The Marketplace home page shows the Products the Buyer viewed last.

**Why this priority**: Useful for returning Buyers only.

**Independent Test**: View three Products, open the home page and confirm they are shown, latest
first. Sign in on another device and confirm the same.

**Acceptance Scenarios**:

1. **Given** viewed Products, **When** the Buyer opens the home page, **Then** up to 20 are shown,
   latest first, each once.
2. **Given** a visitor who is not signed in, **When** they view Products, **Then** these are
   remembered on that device only.
3. **Given** a history, **When** the Buyer clears it, **Then** it is gone for good.

---

### Edge Cases

- A viewed or similar Product is no longer visible to Buyers. It is left out.
- A Merchant views its own Product. It is not added.
- A visitor signs in after viewing Products. Those from the device join the Account's history.
- Finding similar Products fails or is slow. The Product page is shown without them.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A Product page MUST show up to 12 similar Products: same leaf Category first, then
  sibling Categories, ordered by how similar the name is.
- **FR-002**: Similar Products MUST be visible to Buyers, have an available Variant and not include
  the Product itself. At most 4 may come from its own Merchant.
- **FR-003**: Loading or failing to load them MUST NOT delay or break the Product page.
- **FR-004**: The last 20 different Products an Account viewed MUST be remembered and shown on the
  home page.
- **FR-005**: For visitors who are not signed in, they MUST be remembered on the device only and
  never sent to be stored.
- **FR-006**: On sign-in, the device's history MUST join the Account's and be removed from the
  device.
- **FR-007**: A Buyer MUST be able to clear the history. Entries MUST be deleted after 90 days.
- **FR-008**: The history MUST be visible only to its Account.
- **FR-009**: `CONTEXT.md` MUST gain Similar Products and Recently Viewed.

### Key Entities

- **Recently Viewed**: An Account's last viewed Products, with the time of each.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: With 10,000 Products, similar Products are shown in under 1 second for 95% of page
  views.
- **SC-002**: In a prepared set of 50 Products, at least 80% of the similar Products shown are
  judged relevant by a person.
- **SC-003**: In automated tests, a Product hidden from Buyers appears in 0 recommendations.

## Assumptions

- **Simple rules**: Similarity uses Category and name only. Learning from what Buyers do, or a
  language model, is out of scope.
- **Out of scope**: "Often bought together", personalised home pages and paid placement.
- **Dependencies**: Features 002 and 005 only.
