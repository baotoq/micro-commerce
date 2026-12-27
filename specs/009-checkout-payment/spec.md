# Feature Specification: Checkout Payment

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Implemented

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 6: Payment with a simulated provider)

## Overview

A Buyer pays for a placed Checkout. One Payment covers all of its Merchants. If a Payment Attempt
fails, the Buyer can try again until the payment window closes, and at most one attempt succeeds.
Money that arrives too late is returned in full. The payment provider is simulated: it behaves like
a real one, including slow, repeated and late confirmations, but moves no real money.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer pays for a Checkout (Priority: P1)

From a Checkout Awaiting Payment the Buyer goes to the provider's page, approves, and returns to see
it is Paid.

**Why this priority**: Without it no sale ever completes.

**Independent Test**: Place a Checkout, approve the Payment, and confirm the Checkout is Paid, does
not expire when the window closes, and its units left stock.

**Acceptance Scenarios**:

1. **Given** a Checkout Awaiting Payment, **When** the Buyer pays and the provider confirms,
   **Then** the Checkout becomes Paid and its Reservations are consumed.
2. **Given** a Buyer who closes the browser right after approving, **When** the provider confirms,
   **Then** the Checkout still becomes Paid.
3. **Given** a Paid Checkout, **When** the Buyer tries to pay again, **Then** it is refused.
4. **Given** another Account's Checkout, **When** a Buyer tries to pay it, **Then** it is not found.

---

### User Story 2 - A failed Payment Attempt can be repeated (Priority: P1)

The provider declines, or the Buyer gives up on its page. The Checkout stays Awaiting Payment and
the Buyer can start another attempt while the window is open.

**Why this priority**: Declines are common, and losing the Checkout for one would lose the sale.

**Independent Test**: Decline twice, approve the third time, and confirm one Payment and three
attempts.

**Acceptance Scenarios**:

1. **Given** a declined attempt, **When** the Buyer returns, **Then** they see that it failed, how
   long is left and can try again.
2. **Given** an attempt still in progress, **When** the Buyer starts another, **Then** the earlier
   one is abandoned and at most one of them can count as successful.
3. **Given** a closed payment window, **When** the Buyer tries to start an attempt, **Then** it is
   refused.

---

### User Story 3 - A late or doubled Payment is returned (Priority: P1)

If the provider confirms after the Checkout Expired, or confirms a second attempt, the money is
refunded in full.

**Why this priority**: Keeping money for nothing is the worst failure a Marketplace can have.

**Independent Test**: Approve an attempt but delay its confirmation until the Checkout has Expired.
Confirm it stays Expired and exactly one Refund of the full amount is made.

**Acceptance Scenarios**:

1. **Given** an Expired Checkout, **When** a confirmation for it arrives, **Then** the Checkout
   stays Expired and the full amount is refunded once.
2. **Given** a Paid Checkout, **When** a second attempt is also confirmed, **Then** the second
   amount is refunded.
3. **Given** a Refund the provider cannot process right now, **When** it recovers, **Then** the
   Refund is completed without anyone acting.
4. **Given** a Refund, **When** the Buyer opens the Checkout, **Then** they see its amount and
   whether it is complete.

---

### Edge Cases

- The provider sends the same confirmation several times. It counts once.
- An abandoned attempt is confirmed while the Checkout still awaits Payment. The first confirmed
  attempt counts, abandoned or not, and any other is refunded.
- A decline arrives after a confirmation for the same attempt. The confirmation stands.
- Confirmation and expiry happen at the same moment. Exactly one wins: Paid, or Expired with a
  Refund.
- A confirmation names an amount other than the Checkout's total. It is not accepted as Payment, the
  money is refunded, and Platform Operators can see it.
- A confirmation does not come from the provider. It is refused and changes nothing.
- The provider is unreachable when an attempt starts. The Buyer is told to try again; the Checkout
  is unchanged.
- A Merchant is suspended while the Checkout awaits Payment. Paying still works.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A Buyer MUST be able to start a Payment Attempt for their own Checkout while it is
  Awaiting Payment and its window is open.
- **FR-002**: A Payment MUST be for the Checkout's exact total, covering all of its Merchants.
- **FR-003**: At most one attempt MUST count as successful for a Checkout.
- **FR-004**: A confirmed attempt MUST make the Checkout Paid, stop its expiry and consume its
  Reservations (007).
- **FR-005**: A failed or abandoned attempt MUST leave the Checkout Awaiting Payment, without
  extending the window.
- **FR-006**: Payment MUST depend on the provider's confirmation only, never on what the Buyer's
  browser reports.
- **FR-007**: Confirmations MUST be verified as coming from the provider, and repeated or
  out-of-order ones MUST have no further effect.
- **FR-008**: Money confirmed for an Expired Checkout, a Checkout already Paid or a wrong amount
  MUST be refunded in full, exactly once.
- **FR-009**: A Refund MUST be repeated until the provider accepts it, surviving restarts, without
  ever paying twice.
- **FR-010**: Every Payment, attempt and Refund MUST be traceable to its Checkout and its cause.
- **FR-011**: The Marketplace MUST NOT receive, store or log card or bank details. Those stay with
  the provider.
- **FR-012**: Buyers MUST see the state of their Payment and any Refund on the Checkout.
- **FR-013**: The simulated provider MUST be able to approve, decline, delay and repeat
  confirmations on demand, and MUST NOT be available outside development and tests.

### Key Entities

- **Payment**: The money collected once for one Checkout.
- **Payment Attempt**: One try at collecting it: in progress, succeeded, failed or abandoned.
- **Refund**: Money returned to the Buyer, with an amount, a cause and whether it is complete.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A Buyer goes from a placed Checkout to Paid in under 1 minute.
- **SC-002**: A confirmed Payment shows on the Checkout within 5 seconds.
- **SC-003**: Across 1,000 simulated Checkouts with random declines, delays, repeats and restarts,
  money received equals Paid totals plus Refunds, with no difference.
- **SC-004**: 100% of late confirmations end in exactly one full Refund.

## Assumptions

- **Simulated provider**: No real provider is chosen. The feature must be written so one can replace
  the simulation. Which one, and its contract, is a separate decision.
- **Until 010 exists**: A Paid Checkout has no Orders yet. Feature 010 adds them.
- **Out of scope**: Cash on delivery, saved payment methods, paying in instalments, Escrow (012),
  and Refunds for Cancelled or returned Orders (010 and 013), which reuse the Refund defined here.
- **Dependencies**: Feature 008.
