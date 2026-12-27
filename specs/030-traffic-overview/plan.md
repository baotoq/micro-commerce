# Implementation Plan: Traffic Overview

**Branch**: `claude/project-thread-1ld7mc` | **Date**: 2026-12-26 | **Spec**: [spec.md](./spec.md)

## Summary

A new Traffic area records Product views and searches in PostgreSQL. ClickHouse replicates both tables
through logical replication, and `GET /api/merchant/traffic` reads its figures from ClickHouse. The
Merchant Centre gains a Traffic page with a chart.

```text
web app --POST--> API --> PostgreSQL (traffic) ==WAL==> ClickHouse (traffic) <--SELECT-- API <--GET-- Merchant Centre
```

## Technical Context

**Language/Version**: C# on .NET 11; TypeScript 7 and React 19

**New dependencies**: ClickHouse 26.12 (container) and `ClickHouse.Driver` 1.7.0, for the ClickHouse the
request names ([research R6](./research.md))

**Storage**: PostgreSQL schema `traffic`; ClickHouse database `traffic`

**Testing**: xUnit unit and functional tests with a real ClickHouse container, the AppHost integration
test, and Vitest

**Performance Goals**: figures within 10 s of a view; 90 days over 1,000,000 views in under 1 s

## Constitution Check

| Principle | Gate | Result |
|---|---|:-:|
| I. Ubiquitous Language | Traffic Overview, Product view and Search keyword join `CONTEXT.md`. "Dashboard" is avoided. | ✅ |
| II. Domain-Centred Design | Keyword rules live in the domain. Traffic has its own DbContext and schema, and reaches Catalog and Accounts only through published contracts, checked by the architecture tests. | ✅ |
| III. Tests | Success and refusal tests for each operation, against real PostgreSQL and ClickHouse. | ✅ |
| IV. Secure by Default | Only the two recording operations are public. The Merchant comes from the token. Queries are parameterised. Credentials come from the AppHost. | ✅ |
| V. Durable and Idempotent | Replication resumes from its slot, and `ReplacingMergeTree` absorbs rows delivered twice. | ✅ |
| VI. Observable | Search text and credentials are not logged. ClickHouse appears in the Aspire dashboard with a health check. | ✅ |
| VII. Simplicity and Dependencies | One new package. No chart library, no message broker, no PeerDB stack. | ✅ |
| Technology Constraints | ClickHouse is new, so the constitution is amended to **1.5.0** in this pull request. | ⚠️ amendment |

## Project Structure

```text
src/MicroCommerce.AppHost/ClickHouse/          # named collection and user settings
src/MicroCommerce.Domain/Traffic/              # ProductView, ProductSearch, SearchKeyword, IDs
src/MicroCommerce.ApiService/Features/Catalog/ProductDirectory.cs
src/MicroCommerce.ApiService/Features/Traffic/ # endpoints, report queries, replication setup, Data/
src/MicroCommerce.Web/src/merchant/            # TrafficOverview, ViewsChart
```

Documents: [research.md](./research.md), [data-model.md](./data-model.md),
[contracts/http-api.md](./contracts/http-api.md), [quickstart.md](./quickstart.md), [tasks.md](./tasks.md).

## Complexity Tracking

| Deviation | Why needed | Simpler alternative rejected because |
|---|---|---|
| A second database for two tables that PostgreSQL could aggregate at this size | The feature exists to try CDC into ClickHouse | Aggregating in PostgreSQL would leave out what was asked for |
| An experimental ClickHouse engine | It needs no extra services | PeerDB needs several ([research R1](./research.md)) |
