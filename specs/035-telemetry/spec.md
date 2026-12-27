# Feature Specification: Telemetry From Browser to Workflow

**Feature Branch**: `035-telemetry`

**Created**: 2026-12-27

**Status**: Implemented

**Input**: User description: "Add OpenTelemetry to Temporal, React, ClickHouse, and for the business figures."

## Overview

The API already sends traces, metrics and logs to the Aspire dashboard. A trace ends where a workflow begins,
though, and knows nothing of the browser or ClickHouse, and no metric says how the Marketplace itself is doing.
This feature fills those four gaps. It changes no API, rule, data or page.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A developer follows a Checkout through its workflow (Priority: P1)

**Acceptance Scenarios**:

1. **Given** a placed Checkout, **When** its workflow runs, **Then** the workflow, its activities and their database
   calls are in the trace of the request that placed it.
2. **Given** an approved payment, **When** the provider confirms it, **Then** the confirmation is in the trace of the
   request that started the Payment Attempt.

### User Story 2 - A developer sees what a visitor's browser saw (Priority: P1)

**Acceptance Scenarios**:

1. **Given** an open page, **When** it calls the API, **Then** one trace shows the browser's and the API's part.
2. **Given** an error that no code handles, **When** it happens in the browser, **Then** its type, place in the code
   and page are recorded.
3. **Given** a visit, **When** it ends, **Then** the page's Web Vitals are recorded.
4. **Given** a collector that is missing or down, **When** a visitor uses the web app, **Then** nothing changes for them.

### User Story 3 - A developer sees why the Traffic Overview is slow (Priority: P2)

**Acceptance Scenarios**:

1. **Given** a Merchant who opens the Traffic Overview, **When** it reads ClickHouse, **Then** each query is a span with
   its duration and the rows it read.

### User Story 4 - An operator watches the Marketplace's figures (Priority: P1)

**Acceptance Scenarios**:

1. **Given** Checkouts that are placed, Paid and Expired, **When** the metrics are read, **Then** each status has its count.
2. **Given** a confirmation that arrives five times, **When** the metrics are read, **Then** it counted once.

## Requirements *(mandatory)*

- **FR-001**: What this feature adds MUST NOT contain search text, sign-in codes, tokens, addresses or amounts. Query strings and
  error messages therefore stay in the browser.
- **FR-002**: The key of the OTLP endpoint MUST NOT reach the browser.
- **FR-003**: Metrics MUST count what was saved, not what was attempted.
- **FR-004**: Trace headers MUST go to the API only, not to other origins.
- **FR-005**: The browser MUST load the telemetry code only where a collector is configured.
- **FR-006**: All of it MUST work with `aspire run`, and all but ClickHouse, which the cluster doesn't have, on Kubernetes.

## Metrics

| Metric | Tags | Counts |
|--------|------|--------|
| `marketplace.checkouts` | `status`: AwaitingPayment, Paid, Expired | Checkouts that reached the status |
| `marketplace.orders` | | Orders: one per Merchant of a Paid Checkout |
| `marketplace.payment_attempts` | `status`: InProgress, Succeeded, Failed, Abandoned | Payment Attempts that reached the status |
| `marketplace.refunds` | `status`: Requested, Completed; `cause` | Refunds |

## Success Criteria *(mandatory)*

- **SC-001**: Placing and paying a Checkout in the browser can be followed in the dashboard without searching the logs.
- **SC-002**: The existing tests pass unchanged.

## Out of Scope

A lasting store for telemetry (the dashboard keeps it in memory), alerts, the Dapr sidecar's traces on Kubernetes, and
the Temporal server's own metrics.
