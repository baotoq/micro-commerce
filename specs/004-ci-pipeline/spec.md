# Feature Specification: Continuous Integration

**Feature Branch**: `claude/clever-edison-14uc14`

**Created**: 2026-12-26

**Status**: Implemented

**Input**: User description: "làm hết đi" (build everything on the suggested feature list; this is
item 2: set up CI again)

## Overview

The repository had no continuous integration when this was written. A pull request can be merged without anyone
knowing whether the solution builds or its tests pass, although the constitution says `master` must
always build and pass all tests. This feature checks every pull request and every change to `master`
automatically and shows the result on the pull request.

The people who use it are the developers and reviewers of MicroCommerce.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A pull request is checked automatically (Priority: P1)

A developer opens or updates a pull request. Without any action from them, the build, the formatting
check and every test suite run against it. The pull request shows one pass or fail result per check.

**Why this priority**: It is the whole point of the feature. Every later feature lands through a
pull request and relies on it.

**Independent Test**: Open a pull request with a deliberately failing unit test and confirm that the
unit test check fails while the build check passes. Fix the test, push, and confirm every check
passes.

**Acceptance Scenarios**:

1. **Given** an open pull request, **When** a commit is pushed to it, **Then** the build,
   formatting, unit, functional, integration and web app checks run against that commit.
2. **Given** a change that does not compile, is badly formatted or breaks a test, **When** the
   checks finish, **Then** the matching check is marked failed on the pull request.
3. **Given** checks running for an older commit of a pull request, **When** a newer commit is
   pushed, **Then** the older run is stopped and only the newest commit's result counts.
4. **Given** a change merged to `master`, **When** it lands, **Then** the same checks run on
   `master`.

---

### User Story 2 - A developer finds out why a check failed (Priority: P2)

A developer opens a failed check and can tell which test failed and why, without reproducing it
first.

**Why this priority**: A red result nobody can explain gets ignored.

**Independent Test**: Break one functional test, open the failed check and confirm that the test's
name, its error message and the downloadable test report are available.

**Acceptance Scenarios**:

1. **Given** a failed test check, **When** the developer opens it, **Then** they see the name and
   error of every failed test.
2. **Given** a failed browser test, **When** the developer opens the check, **Then** they can
   download the evidence the browser suite (003) records, with tokens and passwords removed.

---

### User Story 3 - The browser suite runs on pull requests (Priority: P3)

The browser end-to-end suite from feature 003 runs as its own check.

**Why this priority**: It catches the most, but it is the slowest suite and feature 003 must be
finished first.

**Independent Test**: Open a pull request that breaks the sign-in page and confirm that only the
browser check fails.

**Acceptance Scenarios**:

1. **Given** an open pull request, **When** a commit is pushed, **Then** the browser suite runs as a
   separate check that does not delay the results of the others.

---

### Edge Cases

- A pull request changes only documentation. The slow suites are skipped, and the pull request is
  still mergeable rather than waiting for checks that never run.
- A pull request comes from a fork. The checks run without access to any secret.
- A check hangs. It is stopped at its time limit and marked failed.
- A dependency cannot be downloaded. The check fails with that reason and is not reported as a test
  failure.
- A test passes only when run again. It is not retried automatically; the constitution treats it as
  a defect.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: Every pull request and every change to `master` MUST be checked automatically for
  build, formatting, unit tests, functional tests, integration tests, web app tests and the notification
  service's tests (019, added after this spec was written).
- **FR-002**: Each of these MUST report its own pass or fail result on the pull request.
- **FR-003**: The checks MUST use the tool versions the repository pins and the locked dependency
  versions. A run MUST NOT change them.
- **FR-004**: A newer commit on a pull request MUST stop runs for its older commits. Runs on
  `master` MUST NOT be stopped this way.
- **FR-005**: A failed test check MUST show the name and error of every failed test and keep a
  downloadable report for at least 7 days.
- **FR-006**: The checks MUST NOT need or expose any long-lived secret. Reports MUST NOT contain
  tokens or passwords.
- **FR-007**: The checks MUST have read-only access to the repository, except to report results.
- **FR-008**: A change to documentation only MUST NOT run the slow suites and MUST NOT block
  merging.
- **FR-009**: Every check MUST have a time limit after which it fails.
- **FR-010**: Failed tests MUST NOT be retried automatically.
- **FR-011**: The browser suite MUST run as a separate check once feature 003 is complete.
- **FR-012**: A developer MUST be able to start the checks by hand for any branch.
- **FR-013**: The README MUST say which checks run and how to run each of them locally.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: 95% of pull request runs, without the browser suite, finish within 20 minutes.
- **SC-002**: 100% of pull requests that break the build or a test show a failed check before merge.
- **SC-003**: 10 consecutive runs of the same commit give the same result.
- **SC-004**: A developer can name the failing test within 2 minutes of opening a failed check.

## Assumptions

- **Where it runs**: The repository is on GitHub, so the checks run there. An earlier pipeline
  existed before the repository was restarted, and its rules (documentation-only skip, stopping
  older runs) are carried over.
- **Required checks**: Making the checks mandatory for merging is a repository setting only its
  owner can change. This feature documents the check names to select.
- **Out of scope**: Deployment, releases, publishing container images, the explicit 10,000-Product
  performance check and code coverage thresholds.
- **Dependency**: User Story 3 needs the remaining tasks of feature 003.
