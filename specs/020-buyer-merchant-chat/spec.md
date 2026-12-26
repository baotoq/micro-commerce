# Feature Specification: Buyer and Merchant Conversations

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 17: chat between Buyer and Merchant)

## Overview

A Buyer with a question about a size or a late parcel cannot ask. This feature gives each Buyer and
Merchant one Conversation, started from a Product, a Shop or an Order.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer asks and the Merchant answers (Priority: P1)

The Buyer opens a Conversation from a Product page and writes. The Merchant answers from the
Merchant Centre.

**Why this priority**: It is the whole exchange.

**Independent Test**: With Buyer and Merchant in two browsers, send a message each way and confirm
both see them in order, without reloading.

**Acceptance Scenarios**:

1. **Given** a Product page, **When** the Buyer starts a Conversation, **Then** it opens with that
   Product attached.
2. **Given** a message, **When** it is sent, **Then** the other side sees it without reloading and
   their unread count rises.
3. **Given** an earlier Conversation with the same Merchant, **When** the Buyer starts one from
   another Product or an Order, **Then** the same Conversation continues.
4. **Given** an Account that is not part of a Conversation, **When** it opens it, **Then** it is not
   found.

---

### User Story 2 - A Conversation about an Order (Priority: P2)

Either side opens the Conversation from an Order, and the Order is attached for both.

**Why this priority**: The Merchant then knows which Order is meant.

**Independent Test**: Start from an Order as the Merchant and confirm both sides can open it from
the message.

**Acceptance Scenarios**:

1. **Given** an Order, **When** its Buyer or Merchant opens the Conversation from it, **Then** the
   Order is attached.
2. **Given** a Buyer who never wrote and never ordered, **When** a Merchant tries to write to them,
   **Then** it is refused.

---

### User Story 3 - A Merchant keeps up (Priority: P2)

The Merchant sees all Conversations, latest first, and can show only the unread ones.

**Why this priority**: Needed as soon as there are more than a few.

**Independent Test**: With five Conversations of which two are unread, confirm the order and the
filter.

**Acceptance Scenarios**:

1. **Given** several Conversations, **When** the Merchant opens them, **Then** they are ordered by
   latest message with their unread count.
2. **Given** an unread Conversation, **When** it is opened, **Then** its messages are read.

---

### Edge Cases

- The connection drops. Missed messages appear in order once it is back, and a message being sent is
  neither lost nor doubled.
- An attached Product is no longer visible. The message shows it as unavailable.
- The Merchant is suspended. Existing Conversations continue; Buyers without one cannot start one.
- An Account opens a Conversation with its own Merchant. It is refused.
- Someone sends very many messages. They are slowed down and told why.
- A message contains markup or a link. It is shown as plain text.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: There MUST be at most one Conversation per Buyer and Merchant.
- **FR-002**: A Buyer MUST be able to start one from a Published Product, a Shop page or their
  Order. A Merchant MUST be able to start one only from an Order it has with that Buyer.
- **FR-003**: A message MUST have 1 to 2,000 characters and may attach one Product of that Merchant
  or one Order between the two.
- **FR-004**: Messages MUST appear to the other side without reloading, in the order they were
  accepted, and MUST be kept exactly once.
- **FR-005**: Messages MUST NOT be editable or deletable.
- **FR-006**: Both sides MUST see their unread counts and can filter by unread.
- **FR-007**: Only the Buyer and the Merchant's owner MUST be able to read a Conversation. Platform
  Operators MUST NOT.
- **FR-008**: The Merchant MUST see the Buyer's masked name only, never an email address.
- **FR-009**: An Account MUST be limited to 20 messages per minute.
- **FR-010**: Messages MUST be shown as plain text and MUST NOT appear in logs or traces.
- **FR-011**: `CONTEXT.md` MUST gain Conversation and Message.

### Key Entities

- **Conversation**: The exchange between one Buyer and one Merchant.
- **Message**: One text from one side, with a time, an optional attached Product or Order and
  whether it was read.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: 95% of messages appear to an online recipient within 2 seconds.
- **SC-002**: In a test with 1,000 messages and random disconnections, 0 are lost, doubled or out of
  order.
- **SC-003**: In automated tests, 0 attempts to read someone else's Conversation succeed.

## Assumptions

- **Privacy**: Platform Operators cannot read Conversations. Letting them, for example to decide a
  Return Request, needs a separate decision and has to be made visible to both sides.
- **Out of scope**: Images and files, automatic answers, typing indicators, blocking an Account,
  reporting messages and several people answering for one Merchant.
- **Emails about messages**: Not sent. Feature 019 could add a kind for it.
- **Dependencies**: Feature 005, and 010 for Orders.
