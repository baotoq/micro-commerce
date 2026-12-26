# Feature Specification: Option Images and Image Sizes

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 23: images per Variant and automatic resizing)

## Overview

A Buyer who picks "Blue" still sees the red cover image, and every list downloads images at full
size, up to 5 MB each. This feature lets a Merchant link a Product image to an option value, and
makes the Marketplace serve images in a size that fits where they are shown.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Images load fast (Priority: P1)

Lists and Product pages show smaller versions of each image. The original is loaded only when the
Buyer enlarges it.

**Why this priority**: It helps every visitor on every page, and most on phones.

**Independent Test**: Upload a 5 MB image, open a list with it, and confirm the downloaded version
is under 100 KB and looks sharp.

**Acceptance Scenarios**:

1. **Given** an uploaded image, **When** it appears in a list, on a Product page or enlarged,
   **Then** a version suited to that place is used.
2. **Given** an image uploaded before this feature, **When** it is shown, **Then** it also has
   smaller versions.
3. **Given** a fresh upload whose smaller versions are not ready, **When** it is shown, **Then** the
   original is used.

---

### User Story 2 - A Buyer sees the chosen option (Priority: P1)

The Merchant links images to the values of one option. Picking a value shows its image.

**Why this priority**: It prevents wrong purchases and returns.

**Independent Test**: Link an image to Red and one to Blue. Pick Blue as a Buyer and confirm its
image is shown, on the Product page and later in the Cart.

**Acceptance Scenarios**:

1. **Given** a linked image, **When** the Buyer picks that option value, **Then** the image is
   shown.
2. **Given** a value without an image, **When** it is picked, **Then** the current image stays.
3. **Given** a Variant with a linked image, **When** it is in a Cart or Order, **Then** that image
   is shown instead of the cover.
4. **Given** a linked image, **When** the Merchant removes it or the option value, **Then** the link
   ends and the rest is unchanged.

---

### User Story 3 - Images give nothing away (Priority: P2)

Hidden details in a Product image, such as where it was taken, are removed.

**Why this priority**: Many Merchants photograph at home, but it is not visible to Buyers at a
glance.

**Independent Test**: Upload an image with a location in it and confirm that no version Buyers can
download contains it.

**Acceptance Scenarios**:

1. **Given** an image with a location or device details, **When** any version is downloaded,
   **Then** they are gone and the image is the right way up.

---

### Edge Cases

- The original is smaller than a target size. It is not enlarged.
- A file claims to be small but expands to an enormous image. It is refused.
- Making the smaller versions fails. The original is used, and it is tried again.
- The image is transparent. The smaller versions look the same on the page.
- The same image is linked to two values. It is allowed.
- The Product is unpublished. None of its versions can be opened by Buyers.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Each Product image MUST be available in a small version for lists (at most 400 pixels
  on its longer side), a medium one for Product pages (at most 1,000) and its original size.
- **FR-002**: Smaller versions MUST keep the proportions, never enlarge, and be made without the
  Merchant waiting.
- **FR-003**: Existing images MUST gain smaller versions without any action by Merchants.
- **FR-004**: Until they are ready, or if making them fails, the original MUST be shown.
- **FR-005**: Location, device and other hidden details MUST be removed from every version Buyers
  can download, and the orientation kept right.
- **FR-006**: Images above 50 million pixels MUST be refused.
- **FR-007**: Every version MUST follow the visibility rules of its Product. Deleting an image MUST
  delete all of its versions.
- **FR-008**: A Merchant MUST be able to link one Product image to each value of one of the
  Product's options.
- **FR-009**: Picking a linked option value MUST show its image. Carts and new Order lines MUST use
  it instead of the cover.
- **FR-010**: Removing the image, the value or the option MUST end the link and nothing else.
- **FR-011**: The limits of feature 002 (formats, 5 MB, 9 images) MUST stay.
- **FR-012**: `CONTEXT.md` MUST say that a Product image can be linked to an Option value while
  still belonging to the Product.

### Key Entities

- **Product image**: Now with smaller versions and an optional link to option values.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A page of 20 Products downloads less than 1.5 MB of images.
- **SC-002**: 95% of uploads have their smaller versions within 10 seconds.
- **SC-003**: In automated tests, 0 downloadable versions contain a location.
- **SC-004**: A Merchant links images to 5 option values in under 1 minute.

## Assumptions

- **Linked to option values, not Variants**: The glossary says images belong to the Product and not
  to a Variant. Linking to a value, such as Blue, keeps that and avoids setting the same image for
  every size.
- **Image processing**: Needs a new dependency, to be approved in the plan.
- **Out of scope**: Cropping and editing, video and removing backgrounds.
- **Dependencies**: Feature 002. The Cart and Order parts apply once 006 and 010 exist.
