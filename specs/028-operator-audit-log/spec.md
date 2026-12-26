# Feature Specification: Platform Operator Audit Log

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 26: audit log for Platform Operator actions)

## Overview

Platform Operators can suspend Merchants, remove Products and decide about money, and nobody can
tell afterwards who did what. This feature records every such action in an Audit Log that cannot be
changed.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Every action is recorded (Priority: P1)

Whatever a Platform Operator changes is recorded with who, when, what and why, without them doing
anything extra.

**Why this priority**: An action that was not recorded can never be added later.

**Independent Test**: Perform every action a Platform Operator has and confirm one Audit Entry each.
Make one action fail and confirm there is none for it.

**Acceptance Scenarios**:

1. **Given** a Platform Operator, **When** they change anything, **Then** one Audit Entry records
   their Account, the time, the action, what it concerned, the reason if there is one, and the state
   before and after.
2. **Given** an action that is refused or fails, **When** it ends, **Then** no Audit Entry says that
   it happened.
3. **Given** an Audit Entry that cannot be written, **When** the action is attempted, **Then** the
   action does not happen either.

---

### User Story 2 - A Platform Operator looks something up (Priority: P2)

A Platform Operator searches the Audit Log by person, action, time or what it concerned.

**Why this priority**: The records matter even before there is a page for them.

**Independent Test**: With entries by two Platform Operators, find everything one of them did to one
Merchant.

**Acceptance Scenarios**:

1. **Given** many Audit Entries, **When** a Platform Operator filters them, **Then** only matching
   ones are shown, newest first.
2. **Given** a Merchant or Product in the Platform Operator area, **When** it is opened, **Then**
   its Audit Entries can be reached from there.
3. **Given** an Account that is not a Platform Operator, **When** it opens the Audit Log, **Then**
   it is refused.

---

### Edge Cases

- A repeated action has no effect, for example suspending a Suspended Merchant. No Audit Entry is
  made.
- What an entry concerns was deleted since, for example a Category. The entry still shows its name
  at that time.
- A Platform Operator loses the role or their Account. Their entries stay.
- A later feature adds an action and forgets to record it. An automated check fails.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Every change made through a Platform Operator operation MUST create exactly one Audit
  Entry. Today these are creating, renaming and deleting a Category and removing a Product. Those of
  later features (suspension, Return Request decisions, Reviews, Product Reports) join as they are
  built.
- **FR-002**: An Audit Entry MUST hold the Account, the time, the action, what it concerned with its
  name at that time, the reason if there is one, and the relevant state before and after.
- **FR-003**: The action and its Audit Entry MUST both happen or neither.
- **FR-004**: Nobody MUST be able to change or delete an Audit Entry through the Marketplace,
  Platform Operators included.
- **FR-005**: Platform Operators MUST be able to view Audit Entries, newest first, paginated,
  filtered by Account, action, time and what they concern.
- **FR-006**: Only Platform Operators MUST be able to view them.
- **FR-007**: Audit Entries MUST NOT contain addresses, phone numbers, bank details, message texts
  or secrets.
- **FR-008**: Audit Entries MUST be kept for at least 2 years.
- **FR-009**: An automated check MUST fail if a Platform Operator operation that changes something
  does not record it.
- **FR-010**: `CONTEXT.md` MUST gain Audit Log and Audit Entry.

### Key Entities

- **Audit Entry**: The record of one action by one Platform Operator.
- **Audit Log**: All Audit Entries.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: In automated tests, 100% of Platform Operator operations that change something create
  exactly one Audit Entry.
- **SC-002**: With 1,000,000 Audit Entries, 95% of filtered views appear in under 2 seconds.
- **SC-003**: Anyone can find who removed a given Product, when and why in under 1 minute.

## Assumptions

- **Views are not recorded**: Only changes are. Recording who looked at what is out of scope.
- **What it does not cover**: Someone with direct access to the stored data could still change
  entries. Protecting against that is out of scope.
- **Out of scope**: Actions by Merchants or Buyers, download as a file and alerts.
- **Dependencies**: Feature 002 only. Building it before 005 means every later feature records its
  actions from the start.
