# Feature Specification: Pages That Remember

**Feature Branch**: `033-client-state`

**Created**: 2026-12-27

**Status**: Implemented

**Input**: User description: "Add Zustand, and TanStack too."

## Overview

Every page asks the API for everything each time it opens, and forgets it when it closes. Going back to the home
page shows an empty grid again, and a Buyer who leaves the Checkout form to look at the Cart types the Delivery
Address twice. This feature lets the web app remember what it already has. It changes no API, rule or data.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A visitor goes back without waiting (Priority: P1)

**Acceptance Scenarios**:

1. **Given** a page that was open before, **When** the visitor returns to it, **Then** it shows what it held at once,
   and what changed since appears by itself.
2. **Given** an open page, **When** the visitor comes back to its browser tab, **Then** it reads its data again.
3. **Given** a Buyer who changes the Cart on any page, **When** it succeeds, **Then** the header's count follows.
4. **Given** an API that fails for a moment, **When** a page reads from it, **Then** it tries twice more before it says so.

### User Story 2 - A Buyer types the Delivery Address once (Priority: P1)

**Acceptance Scenarios**:

1. **Given** a Buyer who typed a Delivery Address, **When** they open the Cart and return, **Then** it is still there.
2. **Given** a placed Checkout, **When** the Buyer checks out again, **Then** the form starts empty.

### User Story 3 - A Merchant's edits are safe (Priority: P1)

**Acceptance Scenarios**:

1. **Given** a Merchant who is editing a Product or the Shop, **When** it changes elsewhere, **Then** their edits stay,
   and saving reports the conflict as before.

## Requirements *(mandatory)*

- **FR-001**: Prices and Availability MUST be read again whenever a page opens, even when it shows what it held.
- **FR-002**: The Delivery Address MUST NOT be written to the browser's storage.
- **FR-003**: A refusal by the API (4xx) MUST be shown at once, without another attempt.

## Success Criteria *(mandatory)*

- **SC-001**: The browser journeys pass unchanged.

## Out of Scope

Data that survives a reload, optimistic changes, and search terms in the address bar.
