# Implementation Plan: Telemetry From Browser to Workflow

**Branch**: `035-telemetry` | **Date**: 2026-12-27 | **Spec**: [spec.md](spec.md)

## Summary

The API registers three more trace sources and one meter. The web app starts the OpenTelemetry browser SDK, whose
exports go through the web server to the dashboard.

## Technical Context

**Primary Dependencies**: New, all pinned: `Temporalio.Extensions.OpenTelemetry`, and for the web app
`@opentelemetry/api`, `@opentelemetry/browser-sdk` and `@opentelemetry/browser-instrumentation`.

**Testing**: A unit test for the counts. Functional tests read what the app's own providers record. A Vitest test reads
what the browser code sends to a collector. The chart test covers the address on Kubernetes.

## Decisions

- **Temporal's own interceptor** carries the trace in the workflow's headers. Workflow code stays as it is, and replays
  add no spans.
- **ClickHouse's driver already has spans**; they only had to be registered. Its default leaves the SQL out.
- **Metrics compare a Checkout before and after a save.** The aggregate stays free of telemetry (Principle II), and a
  repeated confirmation or activity changes nothing and so counts nothing. A crash between the save and the count
  loses one: the database stays the source of truth.
- **The new browser packages, not `instrumentation-fetch`**: OpenTelemetry has deprecated that one in their favour. They
  are still experimental, so only `lib/telemetry.ts` touches them.
- **Exports go to `/otlp` on the web app's own origin**, as `/api` does. Vite's proxy adds the key, and no CORS is needed.
  The dashboard gets an HTTP endpoint for it, because browsers can't speak gRPC.
- **Error messages stay out**: a message such as "… is not valid JSON" quotes the data. The type, the stack and
  the page say where to look.
- **Loaded before the first render** when it is on, or the first API calls would be missed. When it is off, it isn't
  downloaded.

## Risks

- With `aspire run`, the API's own request spans show query strings, search text included: Aspire turns .NET's
  redaction off for development. That was so before and stays on the developer's machine.
- On Kubernetes, anyone who can open the web app can send telemetry to the dashboard. That is fine for a local cluster,
  the only kind the constitution allows. A public one needs a collector with limits in between.

## Constitution Check

| Principle | Check | Result |
|-----------|-------|--------|
| **II. Domain-Centred Design** | The domain layer isn't touched. | Pass |
| **III. Test-First, Fast and Isolated** | Each user story has tests. | Pass |
| **IV. Secure by Default** | The key stays on the server. Only POST is forwarded on Kubernetes. | Pass |
| **V. Durable and Idempotent** | Repeated work counts once. | Pass |
| **VI. Observable Behaviour** | No secrets or personal data: FR-001 has tests. | Pass |
| **VII. Simplicity and Deliberate Dependencies** | The owner asked for these four. | Pass |
| **Technology Constraints** | OpenTelemetry wasn't named in the approved stack. | Amendment 1.10.0 in this change |

I isn't affected: the metrics use the glossary's terms.
