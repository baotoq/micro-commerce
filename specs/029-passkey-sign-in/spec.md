# Feature Specification: Passkey Sign-In

**Feature Branch**: `claude/project-thread-65flkp`

**Created**: 2026-12-26

**Status**: Draft

**Input**: Sign in with a passkey (a fingerprint or Face ID) instead of a password.

## Overview

Every Account signs in with a password today. This feature lets an Account add a passkey, which its
device unlocks with a fingerprint, a face or a PIN, and sign in with that instead. The password keeps
working.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - An Account adds a passkey (Priority: P1)

A signed-in Account chooses **Add a passkey**, confirms on its device and returns to the Marketplace.

**Why this priority**: Nobody can sign in with a passkey before adding one.

**Independent Test**: Sign in with the password, add a passkey, and confirm the Marketplace says it was
added.

**Acceptance Scenarios**:

1. **Given** a signed-in Account, **When** it adds a passkey and its device confirms, **Then** it returns
   to the Marketplace, still signed in, and is told the passkey was added.
2. **Given** a signed-in Account on the passkey page, **When** it cancels, **Then** it returns to the
   Marketplace, still signed in, and is not told that a passkey was added.

---

### User Story 2 - An Account signs in with its passkey (Priority: P1)

The sign-in page offers the passkey next to the password.

**Why this priority**: It is the point of the feature.

**Independent Test**: With a passkey added, sign out, choose the passkey on the sign-in page, and confirm
the same Account is signed in with no password typed.

**Acceptance Scenarios**:

1. **Given** a signed-out Account with a passkey, **When** it signs in with the passkey, **Then** it is
   signed in as itself without typing a username or password.
2. **Given** any Account, **When** it signs in with its password, **Then** that works as before.

---

### Edge Cases

- The device or browser has no passkey support. The password still works.
- The Account signed in a while ago. It is asked to confirm who it is before it can add a passkey.
- The device is lost. The Account signs in with its password and removes the passkey on the identity
  provider's account page.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A signed-in Account MUST be able to add a passkey from the Marketplace, and more than one.
- **FR-002**: The sign-in page MUST offer signing in with a passkey, without a username typed first.
- **FR-003**: Using a passkey MUST require the device to verify the person, by fingerprint, face or PIN.
- **FR-004**: Password sign-in MUST keep working for every Account, with or without a passkey.
- **FR-005**: The Marketplace MUST NOT receive or store passkeys. The identity provider owns them.
- **FR-006**: Cancelling MUST leave the Account signed in and unchanged.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: An Account with a passkey signs in without typing anything.
- **SC-002**: Every existing sign-in test still passes.

## Assumptions

- **Out of scope**: Requiring passkeys, removing passwords, and listing or removing passkeys inside the
  Marketplace.
- **Dependencies**: Feature 001 (sign-in through the identity provider) and 003 (browser tests).
