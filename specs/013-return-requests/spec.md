# Feature Specification: Return Requests

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 10: Return Request and Refund)

## Overview

A Buyer who receives the wrong or a broken Product can ask for their money back while it is still in
Escrow. The Merchant accepts or refuses. Silence counts as acceptance, and a refusal goes to a
Platform Operator, who decides. While the Return Request is open the Order does not complete and
nobody is paid.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer asks for a Refund and the Merchant accepts (Priority: P1)

The Buyer opens a Return Request with a reason on a Delivered Order. The Merchant accepts, and the
Buyer is refunded.

**Why this priority**: It is the protection that Escrow exists for.

**Independent Test**: Open a Return Request on a Delivered Order, accept it as the Merchant, and
confirm the Order is Refunded once and the Merchant Balance is unchanged.

**Acceptance Scenarios**:

1. **Given** a Delivered Order, **When** its Buyer opens a Return Request with a reason, **Then**
   the Order is Return Requested, its confirmation period stops and the Merchant sees the request
   with its response deadline.
2. **Given** an open Return Request, **When** the Merchant accepts it, **Then** the Order is
   Refunded and the Buyer gets the Order line total back from Escrow.
3. **Given** a Completed, Cancelled or Shipped Order, **When** the Buyer tries to open a Return
   Request, **Then** it is refused.

---

### User Story 2 - A Merchant does not answer (Priority: P1)

When the Merchant response deadline passes, the request counts as accepted.

**Why this priority**: Otherwise a Merchant could block a Refund by ignoring it.

**Independent Test**: With a deadline of a few seconds, leave a Return Request alone, restart the
Marketplace, and confirm exactly one Refund.

**Acceptance Scenarios**:

1. **Given** an unanswered Return Request, **When** the deadline passes, **Then** the Order is
   Refunded as if the Merchant accepted.
2. **Given** an answered Return Request, **When** the deadline passes, **Then** nothing happens.

---

### User Story 3 - A refusal is decided by a Platform Operator (Priority: P1)

The Merchant refuses with a reason. A Platform Operator reads both sides and decides for one.

**Why this priority**: Without a decision the money would stay in Escrow forever.

**Independent Test**: Refuse two Return Requests and decide one each way. Confirm one Refund, and
that the other Order returns to Delivered and completes after the remaining confirmation period.

**Acceptance Scenarios**:

1. **Given** an open Return Request, **When** the Merchant refuses it with a reason, **Then** it
   appears in the Platform Operators' list, oldest first, and the Order stays Return Requested.
2. **Given** a refused Return Request, **When** a Platform Operator decides for the Buyer, **Then**
   the Order is Refunded.
3. **Given** a refused Return Request, **When** a Platform Operator decides for the Merchant,
   **Then** the Order is Delivered again and its confirmation period continues with the time that
   was left.
4. **Given** a decision, **When** either side opens the Order, **Then** they see it with the
   explanation.

---

### Edge Cases

- The Buyer opens a Return Request at the moment the confirmation period lapses. Either the Order is
  Completed and the request refused, or it is open and the Order does not complete.
- The Merchant refuses at the moment the deadline passes. Exactly one counts.
- The Buyer confirms receipt while a Return Request is open. It is refused.
- The Buyer opens a second Return Request after the first was rejected. It is refused.
- The Merchant is suspended meanwhile. It can still answer.
- A Platform Operator owns the Merchant or is the Buyer in question. They cannot decide that
  request.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A Buyer MUST be able to open one Return Request per Order, only while it is Delivered,
  with a reason chosen from a list (not as described, damaged, wrong Product, something missing,
  other) and a description of at most 2,000 characters.
- **FR-002**: A Return Request MUST always cover the whole Order.
- **FR-003**: While it is open, the Order MUST be Return Requested, stay in Escrow and not complete.
- **FR-004**: The owning Merchant MUST be able to accept it, or refuse it with an explanation.
- **FR-005**: A Return Request not answered within 3 days MUST count as accepted. The length MUST be
  configurable, and this MUST survive restarts.
- **FR-006**: A refused Return Request MUST go to Platform Operators, who decide for the Buyer or
  the Merchant with an explanation. The decision is final.
- **FR-007**: Acceptance, silence or a decision for the Buyer MUST make the Order Refunded and
  return the Order line total from Escrow, exactly once. No Commission is taken.
- **FR-008**: A decision for the Merchant MUST return the Order to Delivered and continue the
  confirmation period with the time left when the request was opened.
- **FR-009**: Buyers MUST see only their own Return Requests, Merchants only those for their Orders,
  and Platform Operators all.
- **FR-010**: A Platform Operator MUST NOT decide a Return Request in which their own Account is the
  Buyer or owns the Merchant.
- **FR-011**: Each step MUST record when it happened and who caused it.
- **FR-012**: Buyers MUST be told before opening a Return Request that the Shipping Fee is not
  refunded.

### Key Entities

- **Return Request**: A Buyer's claim for a Refund of one Delivered Order: reason, description, the
  Merchant's answer, its deadline, and the decision if there was one.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A Buyer opens a Return Request in under 2 minutes.
- **SC-002**: 100% of Return Requests end in exactly one outcome in automated tests, including races
  and restarts.
- **SC-003**: 99% of unanswered Return Requests are accepted within 1 minute of their deadline.
- **SC-004**: A Platform Operator sees everything needed for a decision on one page.

## Assumptions

- **Shipping Fee**: The glossary speaks of a full Refund, but also says the Shipping Fee passes to
  the Carrier and is refunded only for an Order cancelled before shipping. This spec reads that as:
  the Order line total is refunded, the Shipping Fee is not. If the Buyer should get it back too,
  someone has to fund it, and this spec and 012 change.
- **The goods**: Sending goods back is arranged between Buyer and Merchant. The Marketplace does not
  track it, does not wait for it and does not change stock.
- **Evidence**: Text only. Images need a spec that extends object storage beyond Product images.
- **Out of scope**: Partial Refunds, exchanges, a Buyer withdrawing a request and a deadline for
  Platform Operators.
- **Dependencies**: Features 009 and 012.
