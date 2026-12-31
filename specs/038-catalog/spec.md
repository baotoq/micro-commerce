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
7. A visitor types "đồ mặc mùa đông" (winter clothes) and finds the wool overcoat, though none of these words are in its text.
8. An Admin tries to delete a Category that has Products or children, and is refused.
9. A visitor types "ao khoac", without the accents, and finds "Áo khoác dạ" (wool coat).

## Requirements

- **FR-001**: A Product MUST have a name, one Category without children, one price in whole đồng, and 0 to 9 images in order.
- **FR-002**: A Product MUST be Draft or Published. Visitors MUST NOT see Drafts, also not by ID.
- **FR-003**: Search MUST look at name and description. First come the Products that have every word, best match first.
- **FR-004**: Lists MUST be paged, with at most 100 Products per page.
- **FR-005**: Saving a Product MUST need the version that was read.
- **FR-006**: Categories MUST form a tree in which siblings have different names.
- **FR-007**: Checkout MUST be able to read the current name and price of up to 50 Products in one gRPC call. A Draft or unknown
  Product is missing from the answer.
- **FR-008**: A Product page MUST be able to ask for up to four recommendations: other Published Products of its Category,
  newest first. It never waits for them.
- **FR-009**: Only an Admin MAY change anything.
- **FR-010**: The home page and search MUST answer within 500 ms at the 95th percentile with 10,000 Products.
- **FR-011**: Then come the Products whose meaning is near to what was typed, nearest first, also when it is in another language.
  Vietnamese and English MUST both work.
- **FR-012**: Search MUST go on by words alone when the model that knows meanings is away, slow or turned off. A Product that was
  saved meanwhile is found by meaning once the model is back.
- **FR-013**: The model MUST run on the shop's own machine, so that a search costs nothing and nobody else sees it.
- **FR-014**: Words MUST also be found when they are typed without their accents. Accents that are typed count: "ban" finds "bàn"
  (table) and "bạn" (friend), but "bàn" doesn't find "bạn".
- **FR-015**: It MUST be possible to turn search by meaning on or off while the shop runs, for everyone or for a share of the browsers.
  A browser MUST get the same answer until that share changes, and keep the feature when the share grows. Products go on being
  indexed meanwhile.
- **FR-016**: What tells browsers apart MUST be random, say nothing about the Account, and stay out of logs and traces.

## How search by meaning works

An **embedding** is a list of 768 numbers that a model gives for a text. Think of it as a place on a map of meanings: texts
about similar things lie close together, whatever their words or language. "Winter clothes", "đồ mặc mùa đông" and "Wool overcoat"
are neighbours; "Gaming laptop" is far away.

1. When a Product is saved, Catalog asks the model in the background for the place of its name and description, and keeps it in the
   table `meanings`.
2. When a visitor searches, Catalog asks for the place of what they typed. PostgreSQL, with the extension pgvector, measures how
   far each Product is from it (the cosine distance).
3. Products that have the words themselves come first. This is called hybrid search: words are better at names and codes, meanings at
   everything else.

The model is Google's EmbeddingGemma (300 million parameters, stored in 4 bits each), run by Docker Model Runner. Measured on
Linux with 4 cores:

| What | How much |
|------|----------|
| Memory while someone searches | about 400 MB, of which 340 MB is the model's file, which the system can drop when it needs room |
| Memory after five quiet minutes | about 25 MB |
| The model's file | 278 MB, downloaded once |
| A search with 10,000 Products | 166 ms at the 95th percentile |
| The first search after a quiet time | about 1 second more |

### Who gets it

The feature flag `search-by-meaning` decides, in `src/flags/flags.json`: now it is on for everyone.
[How to turn it](../../docs/running.md#turn-a-feature-flag).

The web app makes up a random ID for each browser and sends it with a search, in the header `Visitor-Id`. flagd's rule turns the ID into a
number, always the same one for the same ID, and compares it with the share. So nobody has to remember who has the feature. Whoever sends no
ID shares one with all others who don't.

Catalog gets the rules from flagd and applies them itself, so a search doesn't wait for flagd. While flagd is away, the last
rules stay. If it wasn't there when Catalog started, the feature is on.

### Known limits

- What counts as near (`MIN_SIMILARITY` in `storefront.py`) was set by trying a small set of Products. Something odd can follow the
  good matches, and a Vietnamese question favours Products with a Vietnamese text a little.
- The model reads the first 500 characters of a Product.
