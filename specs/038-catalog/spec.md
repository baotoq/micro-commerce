# Catalog

What the shop sells and for how much. Python with FastAPI and SQLAlchemy, on PostgreSQL.

## Scenarios

1. A visitor searches "mug" and sees the Published Products that match, best match first.
2. A visitor chooses a Category and sees the Products in it and in its child Categories.
3. A visitor opens a Product and sees its images, description and price. Whether it is sold out comes from Inventory; if
   Inventory is down, the page still opens.
4. An Admin adds a Product as a Draft, gives it images, and publishes it. Only then do visitors see it.
5. Two Admins edit the same Product. The second to save is told that it changed.
6. A visitor looks at a mug and sees up to four other Products from the same Category.
7. An Admin tries to delete a Category that has Products or children, and is refused.

## Requirements

- **FR-001**: A Product MUST have a name, one Category without children, one price in whole đồng, and 0 to 9 images in order.
- **FR-002**: A Product MUST be Draft or Published. Visitors MUST NOT see Drafts, also not by ID.
- **FR-003**: Search MUST look at name and description, and need every word.
- **FR-004**: Lists MUST be paged, with at most 100 Products per page.
- **FR-005**: Saving a Product MUST need the version that was read.
- **FR-006**: Categories MUST form a tree in which siblings have different names.
- **FR-007**: Checkout MUST be able to read the current name and price of up to 50 Products in one gRPC call. A Draft or unknown
  Product is missing from the answer.
- **FR-008**: A Product page MUST be able to ask for up to four recommendations: other Published Products of its Category,
  newest first. It never waits for them.
- **FR-009**: Only an Admin MAY change anything.
- **FR-010**: The home page MUST answer within 500 ms at the 95th percentile with 10,000 Products.
