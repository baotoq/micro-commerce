# Feature Specification: Run the Marketplace on a Cluster

**Feature Branch**: `031-kubernetes-deployment`

**Created**: 2026-12-26

**Status**: Draft

**Input**: User description: "Get the shop onto Kubernetes with Aspire's deployment support, then add
autoscaling and kill a few pods to see whether the app survives."

## Overview

Today the Marketplace runs only as one copy of each component on a developer's machine, started by the
local orchestration. Nobody knows whether it works with several copies of the API running at once, or
what a Buyer sees when a copy dies.

This feature deploys the whole Marketplace to a container cluster from the same definition the local
orchestration uses. The API then adds and removes copies with load, and losing any single copy of the
API or the web app is not noticed by Buyers beyond the requests it was serving at that moment.

The people who use this feature are the developers of MicroCommerce. The target is a cluster on the
developer's own machine. It is not a production environment.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A developer deploys the Marketplace with one command (Priority: P1)

A developer with an empty local cluster runs one documented command. Every component is built,
deployed and becomes healthy, and the developer signs in and browses the Marketplace in a browser.

**Why this priority**: Nothing else can be tried until the Marketplace runs on the cluster.

**Independent Test**: Create the cluster, run the deploy command, open the web app, sign in and open a
Product.

**Acceptance Scenarios**:

1. **Given** an empty cluster, **When** the developer runs the deploy command, **Then** every component
   becomes ready without another manual step.
2. **Given** a deployed Marketplace, **When** the developer signs in through the identity provider's
   page, **Then** the web app shows the signed-in Account.
3. **Given** a deployed Marketplace with data, **When** the developer deploys again, **Then** the
   data and the generated passwords are unchanged.
4. **Given** the deployment definition, **When** the developer starts the Marketplace locally instead,
   **Then** it behaves exactly as before.

---

### User Story 2 - The API scales with load (Priority: P1)

When many Buyers browse at once, more copies of the API start. When they leave, the extra copies stop.

**Why this priority**: It is the main reason to use a cluster.

**Independent Test**: Put sustained load on the Marketplace, watch the number of API copies rise,
stop the load and watch it fall back.

**Acceptance Scenarios**:

1. **Given** an idle Marketplace, **When** load stays above the scaling target, **Then** the number of
   API copies grows, up to a fixed maximum.
2. **Given** a scaled-up API, **When** the load stops, **Then** the copies fall back to the minimum.
3. **Given** several copies starting at once on an empty database, **When** they all prepare the
   schema, **Then** the schema and the starter Category tree are created exactly once.

---

### User Story 3 - The Marketplace survives losing copies (Priority: P1)

A developer kills copies of the API and the web app while Buyers browse and a durable process waits.
Browsing continues and the process still completes once.

**Why this priority**: It is the question the user asked.

**Independent Test**: Under steady load, kill copies one kind at a time, and record failed requests and
recovery time for each.

**Acceptance Scenarios**:

1. **Given** steady browsing, **When** one API copy is stopped normally, **Then** no request fails.
2. **Given** steady browsing, **When** one API copy is killed without warning, **Then** only requests in
   flight to it can fail, and a replacement becomes ready by itself.
3. **Given** a durable process waiting on its timer, **When** every API copy is killed, **Then** the
   process completes exactly once after the API is back.
4. **Given** a single-copy component such as the database is killed, **When** the cluster restarts it,
   **Then** the Marketplace recovers by itself with its data intact.

### Edge Cases

- **Database unavailable**: API copies report not ready, but are not restarted for it.
- **Restarting everything**: Components start in any order and wait for what they need.
- **Copy removed by scale-down**: It finishes its requests before it stops.

## Requirements *(mandatory)*

- **FR-001**: One documented command MUST deploy the whole Marketplace to the cluster.
- **FR-002**: The deployment MUST be generated from the definition the local orchestration uses, not
  from separately maintained deployment files.
- **FR-003**: Local runs and the test suites MUST behave as before.
- **FR-004**: Secrets MUST be generated per deployment and MUST NOT be committed.
- **FR-005**: The API MUST run at least two copies, and scale on load between a minimum and a maximum.
- **FR-006**: The web app MUST run at least two copies.
- **FR-007**: A copy MUST receive requests only while it is ready, and MUST finish its requests before a
  normal stop.
- **FR-008**: An unavailable dependency MUST make a running copy not ready, and MUST NOT make it restart.
- **FR-009**: Data in the database, identity provider, workflow server and object storage MUST survive
  a restart of that component.
- **FR-010**: The documentation MUST describe how to create the cluster, deploy, put load on it, kill
  copies and remove everything.

## Success Criteria *(mandatory)*

- **SC-001**: From an empty cluster, a developer reaches a working sign-in with the documented commands
  only.
- **SC-002**: Under sustained load the API reaches more than its minimum number of copies, and returns
  to the minimum after the load stops.
- **SC-003**: Stopping an API copy normally under steady load causes zero failed requests.
- **SC-004**: Killing an API copy without warning loses less than 1% of the requests in a one-minute
  window.
- **SC-005**: A durable process that waits while every API copy is killed completes exactly once.

## Assumptions

- **Cluster**: The user has not named one, so this targets a local cluster. A cloud cluster needs a
  registry, a public address with TLS and managed data services, and is out of scope.
- **Single-copy components**: The database, cache, workflow server, identity provider and object storage
  run as one copy each. Making them highly available is out of scope, so killing one is an outage until
  it restarts.
- **Development Accounts**: The seeded Accounts are kept, because this is a development environment.
