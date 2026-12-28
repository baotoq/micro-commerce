# Media

Takes image files in and gives them out in the size that a page needs. Rust with axum, on Azure Blob Storage (Azurite locally).

## Scenarios

1. An Admin uploads a photo of 8 MB. The Product list shows it as a small file, the Product page as a large one.
2. An Admin uploads a text file named `photo.jpg`, and is refused.
3. Someone uploads an image that is small as a file but enormous once unpacked. It is refused, and the service stays up.
4. A browser asks for the same image again and needs no download.

## Requirements

- **FR-001**: It MUST accept JPEG, PNG and WebP up to 10 MB, judged by the content and not by the name.
- **FR-002**: It MUST refuse images of more than 25 megapixels before unpacking them.
- **FR-003**: Each image MUST be kept as WebP in the widths 320, 800 and 1600, never larger than the original.
- **FR-004**: Data hidden in the photo, such as where it was taken, MUST be removed.
- **FR-005**: An upload MUST return an ID. The file behind an ID never changes, so browsers and proxies MAY keep it for a year.
- **FR-006**: Only an Admin MAY upload or delete. Anyone MAY read.
- **FR-007**: The number of images resized at once MUST be limited, so that memory stays below 384 MB.
- **FR-008**: Deleting an image that is gone MUST succeed.

Which Product an image belongs to is Catalog's business. An uploaded image that is never used stays; cleaning up comes when it
matters.

25 megapixels is a phone's usual photo at its largest, and the largest image that fits in that memory once unpacked.
