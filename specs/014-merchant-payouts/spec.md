# Feature Specification: Merchant Payouts

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 11: Payout)

## Overview

A Merchant can see its Merchant Balance but cannot use it. This feature lets it withdraw money to
its bank account as a Payout. The bank is simulated. A Payout that fails puts the money back, and no
amount can be withdrawn twice.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Merchant requests a Payout (Priority: P1)

The Merchant enters its Bank Details once, then withdraws an amount up to its Merchant Balance.

**Why this priority**: It is the feature.

**Independent Test**: With a Merchant Balance of 500,000, withdraw 200,000. Confirm the balance is
300,000 at once and the Payout becomes Paid.

**Acceptance Scenarios**:

1. **Given** a Merchant with Bank Details and enough balance, **When** it requests a Payout,
   **Then** the amount leaves the Merchant Balance at once and the Payout is In Progress.
2. **Given** a Payout In Progress, **When** the bank confirms, **Then** it is Paid.
3. **Given** an amount above the Merchant Balance or below the minimum, **When** the Merchant
   requests it, **Then** it is refused and nothing changes.
4. **Given** a Merchant without Bank Details, **When** it requests a Payout, **Then** it is asked to
   enter them first.

---

### User Story 2 - A Payout fails (Priority: P1)

The bank rejects the Payout. The money returns to the Merchant Balance and the Merchant sees why.

**Why this priority**: Wrong account numbers are common, and money must never vanish.

**Independent Test**: Make the simulated bank reject a Payout. Confirm the full amount is back
exactly once and the reason is shown.

**Acceptance Scenarios**:

1. **Given** a Payout In Progress, **When** the bank rejects it, **Then** it is Failed with a reason
   and the amount is back in the Merchant Balance.
2. **Given** a bank that does not answer, **When** it recovers, **Then** the Payout is completed or
   fails, and is never paid twice.

---

### User Story 3 - A Merchant reviews its Payouts (Priority: P2)

The Merchant sees all of its Payouts with amount, status, time and the masked bank account.

**Why this priority**: Needed for bookkeeping, but not to get paid.

**Independent Test**: After one Paid and one Failed Payout, confirm both are listed and match the
balance movements.

**Acceptance Scenarios**:

1. **Given** several Payouts, **When** the Merchant opens the list, **Then** it sees its own, newest
   first.
2. **Given** another Merchant's Payout, **When** it is opened directly, **Then** it is not found.

---

### Edge Cases

- Two Payouts for the whole balance are requested at once. Exactly one succeeds.
- The Bank Details change while a Payout is In Progress. That Payout goes to the account it was
  requested for.
- The bank reports the same result twice, or a rejection after a confirmation. The first final
  result stands.
- The Merchant is suspended. It can still withdraw what it earned.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A Merchant's owner MUST be able to save and change its Bank Details: bank, account
  number and account holder's name.
- **FR-002**: Bank Details MUST be visible only to the Merchant's owner, with the account number
  masked except for its last 4 digits, and MUST NOT appear in logs or traces.
- **FR-003**: A Merchant MUST be able to request a Payout of a whole amount from 50,000 up to its
  Merchant Balance. The minimum MUST be configurable.
- **FR-004**: The amount MUST leave the Merchant Balance when the Payout is requested, as a recorded
  balance movement.
- **FR-005**: Simultaneous requests MUST NOT together exceed the Merchant Balance.
- **FR-006**: A Payout MUST go to the Bank Details saved at the time of the request.
- **FR-007**: A Payout MUST be In Progress, then Paid or Failed. A final status never changes.
- **FR-008**: A Failed Payout MUST return its full amount to the Merchant Balance exactly once and
  show a reason.
- **FR-009**: Sending a Payout to the bank MUST be repeated until there is a result, survive
  restarts and never pay twice.
- **FR-010**: Results MUST be verified as coming from the bank.
- **FR-011**: Payouts MUST be free of charge to the Merchant.
- **FR-012**: The totals of feature 012 MUST include Payouts and still add up.
- **FR-013**: The simulated bank MUST be able to confirm, reject and delay on demand, and MUST NOT
  be available outside development and tests.
- **FR-014**: `CONTEXT.md` MUST gain Bank Details and the Payout statuses.

### Key Entities

- **Payout**: One withdrawal: amount, status, the bank account used and when each status was
  reached.
- **Bank Details**: Where a Merchant's Payouts go. One set per Merchant.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A Merchant with saved Bank Details requests a Payout in under 1 minute.
- **SC-002**: Across 1,000 simulated Payouts with random failures, repeats and restarts, the books
  differ by 0.
- **SC-003**: In automated tests, 0 responses, logs or traces contain a full account number.

## Assumptions

- **Simulated bank**: No real provider is chosen, as in feature 009.
- **Suspended Merchants**: The glossary limits suspension to selling, so Payouts stay possible.
  Blocking them for suspected fraud would be a glossary change.
- **Minimum**: 50,000 is a starting value chosen here.
- **Out of scope**: Automatic or scheduled Payouts, several bank accounts, verifying the account
  holder and approval by a Platform Operator.
- **Dependencies**: Feature 012.
