# Feature Specification: A Web App That Looks Like a Shop

**Feature Branch**: `032-ui-refresh`

**Created**: 2026-12-27

**Status**: Implemented

**Input**: User description: "The UI is ugly. Put shadcn/ui and Tailwind on it."

## Overview

The web app has no stylesheet: every page shows the browser's default fonts, links and buttons, and the header
pushes the page's content down with technical details. This feature gives every existing page one visual design,
in light and dark, on a phone and on a desktop. It adds no page and changes no rule, API or data.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Buyer shops on a page that looks finished (Priority: P1)

**Independent Test**: Browse, open a Product, fill the Cart and place a Checkout.

**Acceptance Scenarios**:

1. **Given** any page, **When** it opens, **Then** the header is one bar with the navigation and the Account's menu.
2. **Given** a Product without an image, **When** it is listed, **Then** a placeholder takes the image's place.
3. **Given** a Product with several images, **When** the Buyer chooses a thumbnail, **Then** that image is shown large.
4. **Given** a screen 390 pixels wide, **When** any page opens, **Then** only wide tables scroll sideways, not the page.

### User Story 2 - Anyone reads the pages in light or dark (Priority: P2)

**Acceptance Scenarios**:

1. **Given** a visitor who never chose, **When** a page opens, **Then** it follows the system's setting.
2. **Given** a visitor who chose a theme, **When** they come back, **Then** their choice is kept.

### User Story 3 - Merchants and Platform Operators work in the same design (Priority: P2)

**Acceptance Scenarios**:

1. **Given** a Merchant who saves a Product or the Shop, **When** it succeeds, **Then** a short message confirms it.
2. **Given** a Platform Operator who adds or renames a Category, **When** they choose it, **Then** a dialog of the
   web app asks for the name, not one of the browser.
3. **Given** a Platform Operator who deletes a Category or removes a Product, **When** they choose it, **Then** nothing
   happens until they confirm.

## Requirements *(mandatory)*

- **FR-001**: Every page MUST use the same components, colours and type.
- **FR-002**: Every page MUST work in light and dark.
- **FR-003**: Fields, buttons and links MUST keep their accessible names, and everything MUST be usable by keyboard.
- **FR-004**: The API's status MUST be shown only when the API can't be reached.
- **FR-005**: The Account ID and the Platform Operator role MUST be in the Account's menu, not on every page.

## Success Criteria *(mandatory)*

- **SC-001**: The browser journeys pass, changed only where the Account's menu moved something.
- **SC-002**: No page uses the browser's own prompt or confirm dialogs.

## Out of Scope

Animated page transitions, a client-side cache, and a currency symbol: the Marketplace has one unnamed currency.
