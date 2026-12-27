# Feature Specification: Notifications

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: In progress. The events that exist today are built; Orders, Returns and Payouts follow with their features

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 16: in-app and email notifications)

## Overview

Buyers and Merchants learn about changes only by looking. This feature tells them. Each event
creates a Notification in the web app and, for the important ones, an email.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - An Account sees its Notifications (Priority: P1)

A bell shows how many are unread. Opening one marks it read and leads to what it is about.

**Why this priority**: Everything else builds on it, and it needs no email.

**Independent Test**: Ship an Order and confirm its Buyer gets one unread Notification that leads to
that Order.

**Acceptance Scenarios**:

1. **Given** an event for an Account, **When** it happens, **Then** the Account has one unread
   Notification and the count rises.
2. **Given** an unread Notification, **When** the Account opens it, **Then** it is read and the
   related page is shown.
3. **Given** many, **When** the Account marks all as read, **Then** the count is 0.

---

### User Story 2 - Important events are also emailed (Priority: P2)

Events that need attention or concern money also arrive by email.

**Why this priority**: Deadlines pass while people are away, but the web app comes first.

**Independent Test**: Pay a Checkout and confirm the Merchant gets one email naming the Order and
the ship-by deadline, without the Delivery Address.

**Acceptance Scenarios**:

1. **Given** an event marked for email, **When** it happens, **Then** exactly one email is sent.
2. **Given** an email service that is down, **When** it recovers, **Then** the email is sent. The
   event itself was never delayed.

---

### User Story 3 - An Account chooses what is emailed (Priority: P3)

The Account turns off emails by kind.

**Why this priority**: The first emails are few and important.

**Independent Test**: Turn off emails for shipping progress, ship an Order, and confirm the
Notification appears but no email is sent.

**Acceptance Scenarios**:

1. **Given** a kind turned off, **When** such an event happens, **Then** no email is sent and the
   Notification still appears.
2. **Given** kinds about money, **When** the Account opens the settings, **Then** they are shown as
   always on.

---

### Edge Cases

- The same event is delivered twice. There is one Notification and one email.
- An event is outdated on arrival, for example a payment reminder for a Checkout already Paid.
  Nothing is sent.
- One Checkout creates Orders for five Merchants. Each Merchant gets one, the Buyer one for the
  Checkout.
- An Account has no verified email address. Only the Notification is created.
- What a Notification is about can no longer be opened. The Notification still reads sensibly.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The Marketplace MUST create Notifications for these events, once the feature behind
  each exists:

  | For | Event | Email | Can be turned off |
  |-----|-------|-------|-------------------|
  | Buyer | 5 minutes left to pay a Checkout | Yes | Yes |
  | Buyer | Checkout Paid | Yes | No |
  | Buyer | Checkout Expired | No | n/a |
  | Buyer | Order Shipped or Delivered | Yes | Yes |
  | Buyer | Order Cancelled | Yes | No |
  | Buyer | Refund complete | Yes | No |
  | Buyer | A Flash Sale starts on a Product in the Cart | No | n/a |
  | Buyer | Return Request answered or decided | Yes | No |
  | Merchant | New Order To Ship | Yes | Yes |
  | Merchant | 1 day left to ship an Order | Yes | Yes |
  | Merchant | Order Cancelled by the Buyer or the deadline | Yes | Yes |
  | Merchant | Return Request opened or decided | Yes | No |
  | Merchant | Payout Paid or Failed | Yes | No |
  | Merchant | Product Removed, Merchant suspended or reinstated | Yes | No |

- **FR-002**: An event MUST create at most one Notification and one email per Account.
- **FR-003**: A Notification MUST have a title, a short text, a time, whether it is read and what it
  leads to.
- **FR-004**: An Account MUST see only its own, newest first, paginated, with the number unread.
- **FR-005**: An Account MUST be able to mark one or all as read.
- **FR-006**: A failure to notify MUST NOT delay or undo the event. Emails MUST be repeated until
  accepted, for at most 24 hours.
- **FR-007**: Emails MUST go only to the verified address of the Account's sign-in.
- **FR-008**: Notifications and emails MUST NOT contain addresses, phone numbers or bank details.
- **FR-009**: Reminders MUST survive restarts and MUST NOT be sent when no longer relevant.
- **FR-010**: An Account MUST be able to turn off emails by kind where the table allows it.
- **FR-011**: Notifications MUST be deleted 90 days after they were created.
- **FR-012**: In development every email MUST be readable locally and none may leave the machine.
- **FR-013**: `CONTEXT.md` MUST gain Notification.

### Key Entities

- **Notification**: One message to one Account about one event.
- **Email preference**: Whether an Account wants emails of one kind.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: 95% of Notifications appear within 5 seconds of the event, without reloading the page.
- **SC-002**: 95% of emails are handed to the email service within 1 minute.
- **SC-003**: With every event delivered twice in tests, there are 0 duplicates.
- **SC-004**: An outage of the email service affects 0 Checkouts, Orders or Payments.

## Assumptions

- **Email service**: A new dependency, to be approved in the plan. Local development uses a
  stand-in.
- **Language**: The language of the web app. Translations are out of scope.
- **Out of scope**: Text messages, push messages to phones, marketing emails and digests.
- **Dependencies**: Feature 008 at least. Events are added as 009 to 014 land.
