# Research: Traffic Overview

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-12-26

## R1. How rows get from PostgreSQL to ClickHouse

**Decision**: ClickHouse's own `MaterializedPostgreSQL` database engine. ClickHouse connects to
PostgreSQL as a logical replication subscriber, takes a snapshot and then follows the WAL.

**Checked by running it** on ClickHouse 26.12.8 and PostgreSQL 18:

- The snapshot and inserts arrive with `timestamptz` instants intact. An idle subscription polls less and less
  often, up to every 10 s by default, so `materialized_postgresql_backoff_max_ms` is set to 1000 for SC-001.
- Replication resumes with no lost row after ClickHouse restarts, after PostgreSQL restarts, and when
  ClickHouse starts while PostgreSQL is down.
- With a new, empty ClickHouse volume and the old replication slot left behind, creating the database
  again takes a full new snapshot.

**The catch**: the engine is still marked experimental in ClickHouse 26.12 and needs a setting to turn on.

**Alternatives considered**:

- *PeerDB*, the engine behind ClickPipes, is what ClickHouse recommends for production. Self-hosting it adds
  its own PostgreSQL catalog, Temporal, MinIO and several services. That is a lot to run for two append-only
  tables. It writes to ordinary ClickHouse tables, so it can replace the engine later without changing the
  queries much.
- *ClickPipes* is a ClickHouse Cloud service, so it can't run locally.
- *Writing to ClickHouse from the API* needs an outbox to avoid losing rows, and skips the CDC this feature
  was asked to show.

## R2. A lagging or missing ClickHouse must not fill PostgreSQL's disk

A replication slot keeps WAL until its subscriber has read it. PostgreSQL runs with
`max_slot_wal_keep_size=1GB`, so a ClickHouse that is gone for long loses its slot instead of filling the
disk. To recover, drop the `traffic` database in ClickHouse. The API creates it again with a new snapshot.

## R3. Where views and searches are recorded

**Decision**: The web app calls two public `POST` operations. `GET` stays free of side effects, so
prefetching, health checks and other API clients don't count as views.

They write to PostgreSQL, which stays the source of truth, in a new Traffic area with its own schema and
DbContext. Traffic asks Catalog about a Product through a new published contract, `IProductDirectory`, as
Catalog asks Accounts (002 R1).

## R4. Sort order

The engine sorts a ClickHouse table by the PostgreSQL primary key. `product_views` therefore has the key
`(merchant_id, viewed_at, id)`, so one Merchant's period is one range of the table, and `product_searches`
has `(searched_at, id)`.

## R5. Who configures the subscription

- The AppHost gives ClickHouse the PostgreSQL address and credentials as a *named collection* filled from
  environment variables. They never pass through the API or a SQL statement.
- The API creates the replicated database after its migrations, where it applies them itself and with
  retries, like `DatabaseMigrator`. The tables must exist first.
- The local Kubernetes cluster (031) has no ClickHouse, because Aspire can't publish the bind mounts that
  configure it. Views and searches are still recorded there; the Traffic Overview answers 503.
- ClickHouse is not part of the API's `/health`: without it, only the Traffic Overview is unavailable (FR-009).

## R6. Client and chart libraries

- `ClickHouse.Driver` 1.7.0 is ClickHouse's official .NET client. It is the only new package. The container
  runs through `AddContainer`, as Temporal does.
- The chart is one series of bars drawn as SVG in React. A chart library isn't worth a dependency here.
