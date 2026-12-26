# Feature Specification: Product Import and Export

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 22: Product import and export as CSV)

## Overview

A Merchant that already sells elsewhere has to type every Product by hand. This feature lets it
export its Products to a CSV file, edit them in a spreadsheet, and import new and changed ones after
checking what will happen.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A Merchant imports Products (Priority: P1)

The Merchant uploads a file, sees what would be created or changed and every error, and then
confirms.

**Why this priority**: It removes the biggest obstacle to joining the Marketplace.

**Independent Test**: Import a file with 3 valid Products, one of them with 6 Variants, and one
invalid Product. Confirm the preview, then that exactly the 3 exist as Draft.

**Acceptance Scenarios**:

1. **Given** a file, **When** it is uploaded, **Then** the Merchant sees how many Products would be
   created, changed or refused, with row and reason for each error, and nothing is saved yet.
2. **Given** a preview, **When** the Merchant confirms, **Then** the valid Products are saved, new
   ones as Draft, and the refused ones are not.
3. **Given** a running import, **When** the Merchant leaves and returns, **Then** they see its
   progress or result.
4. **Given** errors, **When** the import is done, **Then** the Merchant can download just the
   refused rows with their reasons.

---

### User Story 2 - A Merchant exports Products (Priority: P1)

The Merchant downloads all of its Products in the same format.

**Why this priority**: It is the easiest way to learn the format and to edit existing Products.

**Independent Test**: Export, import the unchanged file, and confirm the preview reports no changes.

**Acceptance Scenarios**:

1. **Given** a Merchant with Products, **When** it exports, **Then** the file has one row per
   Variant, with all fields an import accepts.
2. **Given** an exported file with one price changed, **When** it is imported, **Then** exactly that
   Product is changed and keeps its status and Variant identities.

---

### User Story 3 - A Merchant starts from a template (Priority: P3)

The Merchant downloads a file with the columns, an example and the list of leaf Categories.

**Why this priority**: The export covers it for anyone with at least one Product.

**Independent Test**: Import the template unchanged and confirm that its example is valid.

**Acceptance Scenarios**:

1. **Given** the template, **When** it is opened, **Then** it explains every column and has a valid
   example.

---

### Edge Cases

- The file is not CSV, has missing columns, or is not readable text. It is refused as a whole with
  that reason.
- A Product changed between preview and confirmation. It is refused rather than overwritten.
- Rows of one Product contradict each other, for example in the description. The Product is refused
  with both rows named.
- A file names a Product of another Merchant. It is refused as not found.
- A value begins with a character a spreadsheet would run as a formula. The export makes it
  harmless, and importing it back gives the original.
- The Marketplace restarts during an import. It continues, and no Product is created twice.
- A second import is started while one runs. It is refused.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: A Merchant MUST be able to export all of its Products except Removed ones as a CSV
  file with one row per Variant.
- **FR-002**: A Merchant MUST be able to import a CSV file of at most 5 MB, 1,000 Products and 5,000
  rows.
- **FR-003**: The file MUST carry the Product identifier (empty for a new one), name, description,
  Category, options, option values, price, stock and weight.
- **FR-004**: An import MUST first show a preview, without saving anything, and MUST save only after
  the Merchant confirms.
- **FR-005**: Every error MUST name its row, column and reason. All errors MUST be reported, not
  only the first.
- **FR-006**: Imported Products MUST follow the same rules as those entered by hand. New ones MUST
  be Draft, and an existing one MUST keep its status and images.
- **FR-007**: Each Product MUST be saved as a whole or not at all, independently of the others.
- **FR-008**: Products missing from the file MUST NOT be changed or deleted.
- **FR-009**: An import MUST run in the background, show its progress, survive restarts and create
  each Product once.
- **FR-010**: A Product changed since the preview MUST be refused.
- **FR-011**: Exported values MUST NOT be able to run as formulas in a spreadsheet.
- **FR-012**: Import and export MUST act only on the signed-in Account's Merchant. A Suspended
  Merchant can export but not import.
- **FR-013**: Uploaded files and results MUST be visible only to that Merchant and be deleted after
  7 days.
- **FR-014**: Vietnamese text MUST survive a round trip through common spreadsheet programs.

### Key Entities

- **Product Import**: One uploaded file with its preview, its progress and a result per Product. A
  new term for `CONTEXT.md`.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A Merchant lists 100 Products from a prepared file in under 10 minutes.
- **SC-002**: A preview of 1,000 Products is ready in under 30 seconds, and the import finishes in
  under 2 minutes.
- **SC-003**: Exporting and importing an unchanged file changes 0 Products.
- **SC-004**: In automated tests with a restart at any point, 0 Products are doubled.

## Assumptions

- **Images**: Not part of the file. Fetching them from addresses in a file has security risks that
  need their own decision. Merchants add images afterwards.
- **Storage**: Uploaded files need temporary storage. Object storage is approved for Product images
  only, so the plan must amend the constitution or keep the files elsewhere.
- **Out of scope**: Excel files, imports from other marketplaces, scheduled imports and publishing
  in bulk.
- **Dependencies**: Features 002 and 005 only.
