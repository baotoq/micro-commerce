# Tasks: Traffic Overview

**Input**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md)

## Setup

- [X] T001 Try `MaterializedPostgreSQL` through restarts and a lost volume (research R1)
- [X] T002 Amend the constitution to 1.5.0 and add the glossary terms
- [X] T003 Add `ClickHouse.Driver`, the `clickhouse` resource and logical replication to the AppHost

## User Story 1: views over time

- [X] T004 `ProductView`, `TrafficPeriod` and their unit tests
- [X] T005 `TrafficDbContext` and its migration
- [X] T006 `IProductDirectory` in Catalog, and the area boundary tests
- [X] T007 `POST /marketplace/products/{id}/views`
- [X] T008 `TrafficReplication` and `GET /merchant/traffic`
- [X] T009 Traffic page with the chart; the Product page records views

## User Story 2: most viewed Products

- [X] T010 Top Products in the report and on the page

## User Story 3: Search keywords

- [X] T011 `SearchKeyword`, `ProductSearch` and their unit tests
- [X] T012 `POST /marketplace/searches`; the search form records searches, and links carry the keyword
- [X] T013 Top keywords in the report and on the page

## Checks

- [X] T014 Functional tests against a real ClickHouse; the smoke test through the AppHost
- [X] T015 Browser run with 1,000,000 views (SC-002)
