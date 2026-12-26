# Quickstart: Traffic Overview

1. Run `aspire run`. The `clickhouse` resource becomes Healthy.
2. Sign in as `merchant`, open a Shop and publish a Product.
3. In a private window, search for a word of its name three times and open the Product from the results.
4. As the Merchant, open **Merchant Centre > Traffic**. Within seconds it shows the view, the Product and the
   keyword.

**Existing dev data**: PostgreSQL is recreated once with `wal_level=logical`. Its data volume is kept.

## Look at the replication

```sql
-- PostgreSQL: the slot ClickHouse reads from, and whether it still holds its WAL
SELECT slot_name, active, wal_status FROM pg_replication_slots;

-- ClickHouse (user traffic, password under Parameters > clickhouse-password)
SELECT count() FROM traffic.product_views;
```

**Start the copy again**: run `DROP DATABASE traffic` in ClickHouse, then restart the API. It subscribes again
with a full snapshot. This is needed if `wal_status` is `lost` (ClickHouse was away for more than 1 GB of WAL),
or if a migration changes the replicated tables.

## Which suite verifies what

| Requirement | Suite |
|---|---|
| FR-001 to FR-008, FR-010, SC-001, SC-003 | Functional: `TrafficEndpointsTests`, with a real ClickHouse; unit: `Domain/Traffic` |
| FR-009 | Functional: `DatabaseStartupTests` (healthy without ClickHouse), `TrafficEndpointsTests`; Vitest |
| FR-002, FR-004 in the browser, FR-006 | Vitest: `ProductPage.test.tsx`, `TrafficOverview.test.tsx` |
| AppHost wiring | Integration: `CatalogSmokeTests`, `StartupTests` |
| SC-002 | By hand on 2026-12-26: 1,004,003 views, 90 days, 37 to 70 ms per request |
