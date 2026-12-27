# Implementation Plan: Continuous Integration

**Branch**: `004-ci-pipeline` | **Date**: 2026-12-27 | **Spec**: [spec.md](spec.md)

## Summary

One GitHub Actions workflow, [ci.yml](../../.github/workflows/ci.yml), builds and tests every pull request and every
change to `master`. Each suite is a check of its own.

## Decisions

- **One check to require, `CI passed`.** It fails when any other check failed or was cancelled. A suite added later is
  covered as soon as it is in that job's `needs`, without changing the repository's settings.
- **Documentation is detected in a job, not with `paths-ignore`.** GitHub never reports the checks of a workflow that
  `paths-ignore` kept from starting, so a required one would block the pull request forever (FR-008).
- **One machine per suite.** The browser tests can't delay the others (US3), and Temporal's test server misses its start
  limit when the suites share a machine.
- **Actions are pinned to a commit, and Dapr to a version and checksum**, as Deliver does. The pull request's code gets a
  read-only token, which isn't left in the checkout (FR-006, FR-007).
- **pnpm is pinned** in the web app's `package.json`, to the version Aspire already builds the image with (FR-003).
- **The suites' own reports are enough.** A short script lists the failed .NET tests in the run's summary, because the log also
  holds all the app wrote. The HTML and TRX reports, and the browser tests' redacted evidence (003), are kept for 14 days.
- **NuGet packages aren't cached.** There are no lock files to key a cache on.

## Constitution Check

| Principle | Check | Result |
|-----------|-------|--------|
| **III. Test-First, Fast and Isolated** | Nothing is retried. Two functional tests compared a time before and after PostgreSQL rounded it to microseconds; they no longer depend on the clock's precision. | Pass |
| **IV. Secure by Default** | No secrets. Forks get the same read-only run. | Pass |
| **VII. Simplicity and Deliberate Dependencies** | Only GitHub's own actions, pnpm's and golangci-lint's. | Pass |

I, II, V and VI aren't affected.
