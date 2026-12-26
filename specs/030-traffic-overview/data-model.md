# Data Model: Traffic Overview

## PostgreSQL, schema `traffic` (source of truth, append-only)

**product_views**, key `(merchant_id, viewed_at, id)`

| Column | Type | Notes |
|---|---|---|
| merchant_id | uuid | The Product's Merchant when viewed |
| viewed_at | timestamptz | Server time |
| id | uuid | `ProductViewId` |
| product_id | uuid | |
| search_keyword | varchar(200), null | The search that led here |

**product_searches**, key `(searched_at, id)`

| Column | Type | Notes |
|---|---|---|
| searched_at | timestamptz | Server time |
| id | uuid | `ProductSearchId` |
| keyword | varchar(200) | |

No column identifies the visitor (FR-008).

## ClickHouse, database `traffic`

The same two tables, replicated by `MaterializedPostgreSQL` as `ReplacingMergeTree`, sorted by the keys above.

## Value object

**SearchKeyword**: Unicode NFC, trimmed, inner whitespace collapsed, lower case; 1 to 200 characters.
