# Feature Specification: The Luma Design System

**Feature Branch**: `034-luma`

**Created**: 2026-12-27

**Status**: Implemented

**Input**: User description: "Look for a few design systems to apply. Luma it is."

## Overview

The web app takes the look of shadcn/ui's Luma style: rounder shapes, filled fields, soft shadows and a blue main
colour instead of green. It adds no page and changes no rule, API or data.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Every page has the Luma look (Priority: P1)

**Independent Test**: Open every page in light and dark, on a phone and on a desktop.

**Acceptance Scenarios**:

1. **Given** any page, **When** it opens, **Then** its buttons, fields, cards, tables and dialogs share the Luma style.
2. **Given** the dark theme, **When** a page shows a chosen option or image, **Then** its outline is clearly visible.
3. **Given** a screen 390 pixels wide, **When** a Merchant opens Shop profile, **Then** its tab is in view.

## Requirements *(mandatory)*

- **FR-001**: Every page MUST use the Luma components and colours, in light and dark.
- **FR-002**: Text on buttons, menus and links MUST have a contrast of at least 4.5 to 1.
- **FR-003**: Accessible names and keyboard use MUST stay as they were.

## Success Criteria *(mandatory)*

- **SC-001**: The browser journeys pass unchanged.
- **SC-002**: No package is added.

## Out of Scope

The preset's own icon set, and new pages or features.
