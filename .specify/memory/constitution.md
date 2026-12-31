<!--
Sync Impact Report
- Version: 1.24.0 → 1.25.0 (MINOR: feature flags)
- Why: search by meaning can be turned off, or given to a share of the visitors, while the shop runs (specs/038-catalog, FR-015).
- Templates: none affected.
-->
# MicroCommerce Constitution

## Core Principles

### I. Ubiquitous Language

`CONTEXT.md` is the glossary of the shop and the source of truth for domain terms.

- Code, specs, API routes, UI text, tests and commit messages MUST use the glossary's terms, such as
  Account, Admin, Product, Reservation and Order. They MUST NOT use the terms the glossary lists under
  _Avoid_, such as User, Customer, SKU or Basket.
- A new domain concept, or a change of meaning to an existing one, MUST update `CONTEXT.md` in the same
  change that introduces it.
- Where the glossary and code disagree, the glossary wins and the code is the defect.

**Rationale**: A shop has many near-synonyms (order, checkout, purchase, payment, refund). One shared
vocabulary keeps specs, code and conversations about the same thing.

### II. Domain-Centred Design

- Business rules MUST live in the domain layer, inside aggregates and value objects. They MUST NOT
  live in endpoints, handlers, mappers or database configuration.
- The domain layer MUST NOT depend on persistence, transport, messaging, workflow or web frameworks.
- An aggregate is changed only through its own methods, which enforce its invariants. One transaction
  changes one aggregate. Other aggregates react through domain or integration events.
- Every entity identifier MUST be its own strongly typed value, so that one entity's ID cannot be
  passed where another's is expected. Raw `Guid`, `string` or `int` IDs are allowed only at the
  API and database edges, with explicit conversion there.
- Each bounded area (for example Catalog, Inventory, Payment) owns its data. Another area MUST NOT
  read or write it directly. It goes through a published contract or event. The areas, and how they talk to each other,
  are in `specs/037-shop`.

**Rationale**: The rules, such as Reservations, deadlines and all-or-nothing
Orders, are the product. Keeping them isolated and explicit makes them testable and safe to change.

### III. Test-First, Fast and Isolated Tests (NON-NEGOTIABLE)

- Every behaviour change MUST come with automated tests that fail without it. Tests for a user
  story's acceptance scenarios are written before or together with its implementation, never after
  the merge.
- Unit tests MUST run with no database, network, container or clock dependency. Collaborators are
  replaced with test doubles, and time is injected.
- Integration tests MUST provision their own isolated, disposable infrastructure and clean it up.
  They MUST NOT depend on a developer's running environment or on each other's order.
- Every backend operation MUST have at least one integration test covering its success path and its
  authorisation refusal.
- A flaky test is a defect. It is fixed or removed, never retried until it passes.

**Rationale**: Money and stock rules break silently. Tests that are fast and deterministic get run,
and tests that get run catch regressions.

### IV. Secure by Default

- Every backend operation MUST require an authenticated Account unless it is explicitly marked
  public, such as Storefront browsing. Authorisation for roles (Buyer, Admin) is checked on the server for every request.
- Request-scoped context, such as the signed-in Account, its role and correlation data, MUST come
  from the validated credential and request context. It MUST NOT come from fields in the request
  body. Commands and queries carry only client-provided input.
- All input and external data MUST be validated at the trust boundary before it reaches the domain.
- Secrets, tokens and connection strings MUST NOT appear in source, configuration files, logs, tests
  or commit messages. Local values come from the local orchestration or user secrets.
- Passwords and sign-in flows are delegated to the identity provider. The services never store
  credentials.

**Rationale**: A shop moves other people's money. One endpoint that trusts a body-supplied `accountId` is
enough to let one Buyer act on another Buyer's Orders.

### V. Durable and Idempotent Processes

- Time-based lifecycle rules MUST run as durable workflows that survive process restarts. This covers
  the payment window and similar rules. They MUST NOT run as in-memory timers or polling loops.
- Workflow and event-handler side effects MUST be idempotent. Delivering the same message or
  repeating the same activity more than once has the same effect as doing it once.
- State changes that must be announced to other areas are published as events and assume
  at-least-once delivery. A handler MUST tolerate duplicates and out-of-order arrival.
- Money movements (Payment, Refund) MUST be traceable to the event or workflow
  step that caused them.

**Rationale**: Deadlines and payments outlive any single process. Lost or doubled timers become lost
stock, double refunds or Orders that never complete.

### VI. Observable Behaviour

- Application code logs only through `ILogger<T>` in .NET and `log/slog` in Go, with structured message templates or
  attributes and never string interpolation.
- Logs, traces and metrics MUST NOT contain secrets, tokens or personal data, such as addresses,
  emails or payment details.
- Every service MUST emit traces and metrics, report its health, and appear in the local orchestration
  dashboard.
- Errors returned to clients use one consistent problem-details format and do not leak stack traces
  or internals.

**Rationale**: Distributed flows across Checkout, Payment, Orders and workflows can only be debugged
from correlated, structured telemetry.

### VII. Simplicity and Deliberate Dependencies

- Build what the current spec needs. Speculative abstractions, layers and configuration options
  MUST NOT be added. Duplication is preferred over the wrong abstraction.
- A new third-party dependency MUST be approved before it is added. All package versions are pinned:
  .NET's centrally in `Directory.Packages.props`, Go's in the service's `go.mod`.
- Before writing new infrastructure or conventions, an existing pattern in the repository MUST be
  reused.
- Each deviation from these principles MUST be justified in the plan's Complexity Tracking table.

**Rationale**: Every dependency and abstraction is maintained forever. A small, consistent codebase
is cheaper to change than a clever one.

## Technology Constraints

The approved stack. Changing an item here is a constitution amendment.

- **.NET**: .NET 11 and C#, with nullable reference types enabled and warnings
  treated as errors.
- **Local orchestration**: .NET Aspire. One AppHost command starts every component.
- **Cluster deployment**: Kubernetes with Kustomize, in `deploy/k8s`: infrastructure in the namespace `infra`, the
  shop's own services in one namespace per environment. Local clusters (kind) only, until a spec justifies
  more. Terraform creates the cluster, and Argo CD deploys to it what `master` says. GitHub Actions pushes the images
  to GHCR; it can't write to the repository or reach a cluster. Argo CD Image Updater commits the new image tags. For
  work that isn't merged, `aspire deploy` installs a Helm chart generated from the AppHost; a test keeps the two in
  step.
- **Backend operations**: FastEndpoints, with validators in the endpoint's file and ProblemDetails
  errors. OpenAPI is browsable through Scalar.
- **Services**: one language each. C# for Cart and Inventory, Go for Checkout and Notifications, Python with FastAPI and
  SQLAlchemy for Catalog, TypeScript with Fastify for Payment, Rust with axum for Media. Each has a folder in `src`, with its
  contract and its tests in it, and a database of its own. Tests of the whole shop are in `src/aspire`.
- **C# services**: one project each, with its rules in the folder `Domain`. What every one of them needs, such as sign-in, gRPC
  between services, telemetry, health and migrations, is in `src/aspire/MicroCommerce.ServiceDefaults`. It knows nothing of the
  shop, just as `src/chassis` for Go.
- **Calls between services**: gRPC, defined in protobuf. They go directly, not through the API gateway.
- **API gateway**: Envoy, with a static configuration in `src/gateway`. It knows addresses and no rule of the shop. It refuses
  access tokens that are false or expired; each service still checks them and decides who may do what. It
  limits how often someone can ask for what is expensive.
- **Go services**: Kratos v3, with APIs defined in protobuf. pgx on PostgreSQL with goose migrations, in a schema or database
  of the service's own. What every one of them needs, such as sign-in, telemetry, health and migrations, is in the module
  `src/chassis`. It knows nothing of the shop: no rule, no contract and no name of a service.
- **Rust services**: axum, with `tracing` sent over OTLP. Clippy's warnings count as errors.
- **TypeScript services**: Fastify, on a Node version that runs TypeScript as it is, so there is no build. `pg` on PostgreSQL
  with plain SQL migrations (node-pg-migrate). `tsc` in strict mode and ESLint with SonarJS, whose warnings count as errors.
- **Python services**: FastAPI, on the Python and with the packages that uv pins. SQLAlchemy (async, on psycopg) maps the domain's
  own classes, so these know nothing of the database, and Alembic migrates it. ruff formats and lints, and mypy checks types in
  strict mode; what they find counts as an error.
- **Email**: SMTP. Local runs send to Mailpit, which delivers nothing.
- **Persistence**: EF Core on PostgreSQL. Schema changes go through migrations.
- **Embeddings**: EmbeddingGemma, run locally by Docker Model Runner, and kept in PostgreSQL with pgvector. Only Catalog uses
  them, for search by meaning. No paid AI API.
- **Feature flags**: OpenFeature in the code, and flagd with `src/flags/flags.json` behind it. Only for what is turned while the
  shop runs.
- **Typed identifiers**: Vogen.
- **Durable workflows**: Temporal.
- **Asynchronous messaging**: Dapr (pub/sub).
- **Caching**: Redis, only where a spec justifies it.
- **Object storage**: Azure Blob Storage, run locally as the Azurite emulator through Aspire.
  Only Media uses it, until a spec justifies more.
- **Identity**: Keycloak (OpenID Connect). Backends validate JWT bearer tokens.
- **Web app**: React with Vite, Tailwind CSS, and shadcn/ui on Base UI. Its components are copied into the
  repository, and only those in use. TanStack Query owns what the API returned; Zustand owns shared state that
  only the browser knows. Nothing is in both.
- **Telemetry**: OpenTelemetry, sent over OTLP to the Aspire dashboard. The browser sends its part through the
  web server.
- **Testing**: xUnit v3, NSubstitute for test doubles, Shouldly for assertions and Testcontainers for
  integration infrastructure. Go services use the standard `testing` package and Testcontainers, TypeScript services
  Vitest and Testcontainers, Python services pytest and Testcontainers. Browser end-to-end tests use Playwright.
  New ones are written in TypeScript for its own runner, in `src/aspire/e2e`; the older ones are in .NET. A .NET test starts the
  shop for both.

## Development Workflow

- Work is specified before it is built, with Spec Kit: `/speckit-specify`, then `/speckit-plan`,
  then `/speckit-tasks`, then `/speckit-implement`. Each plan MUST pass the Constitution Check before
  design starts and again after design.
- Each ticket or feature goes on its own short-lived branch off `master` and lands through a pull
  request that is squash-merged. `master` MUST always build and pass all tests.
- A pull request MUST include its tests, updates to `CONTEXT.md` for any new domain terms, and
  migrations for any schema change.
- Reviewers MUST check each pull request against this constitution. A violation is either fixed or
  recorded with justification in the plan's Complexity Tracking table.

## Governance

- This constitution overrides other project practices and guidance. Where a feature spec or plan
  conflicts with it, the constitution wins until it is amended.
- **Amendments** are made in a pull request that edits this file, explains the reason and updates
  any affected templates or guidance in the same change.
- **Versioning** follows semantic versioning:
  - MAJOR for removing or redefining a principle in a way that is not backward compatible.
  - MINOR for adding a principle or section, or materially expanding guidance.
  - PATCH for clarifications and wording.
- **Compliance**: `/speckit-plan` runs the Constitution Check gate. `/speckit-analyze` flags
  violations in spec, plan and tasks. Code review confirms them before merge.

**Version**: 1.25.0 | **Ratified**: 2026-11-04 | **Last Amended**: 2026-12-31
