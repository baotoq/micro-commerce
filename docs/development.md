# Development

Install the tools and start the shop first: [Run the shop](running.md). The engineering rules are in
[the constitution](../.specify/memory/constitution.md), and the domain vocabulary is in [CONTEXT.md](../CONTEXT.md).

## Layout

```text
.devcontainer/                       # a container with every tool; install.sh also prepares cloud sessions
.githooks/                           # format before a commit, lint before a push
.github/workflows/                   # ci.yml tests, devcontainer.yml tries the dev container on Arm, deliver.yml builds what Argo CD deploys
global.json                          # SDK 11.0.101, Microsoft.Testing.Platform runner
MicroCommerce.slnx
Directory.Build.props                # nullable, warnings as errors, Sonar's analyzer
Directory.Packages.props             # every package version, pinned centrally

src/                                     # each service also has an openapi.yaml, generated from its code
├── aspire/                              # starts everything locally; belongs to no service
│   ├── MicroCommerce.AppHost/           # postgres, redis, temporal, keycloak, azurite, embeddings, flags, dapr pubsub, checkout, notifications and payment + sidecars, cart, inventory, catalog, media, mailpit, gateway, web
│   ├── MicroCommerce.ServiceDefaults/   # what every C# service needs: sign-in, HTTP, gRPC between services, telemetry, health, migrations
│   ├── MicroCommerce.IntegrationTests/  # whole AppHost, Aspire.Hosting.Testing
│   ├── MicroCommerce.E2ETests/          # whole AppHost in a real browser, Playwright; also starts the shop for e2e/
│   ├── e2e/                             # browser tests in TypeScript, for Playwright's UI mode
│   ├── MicroCommerce.ToolingTests/      # the Helm chart and the manifests; what the browser tests may keep
│   └── Testing/                         # what the tests of the C# services share; each service has its own next to it
├── cart/                                # Cart, in C# with FastEndpoints: what each Buyer wants to buy (own database)
│   ├── MicroCommerce.Cart/              # endpoints, gRPC calls and the clients of Catalog and Inventory; Domain/ holds the rules, Data/ EF Core
│   ├── MicroCommerce.Cart.Tests/
│   └── proto/                           # its gRPC contract, which its callers generate their client from
├── catalog/                             # Catalog, in Python with FastAPI: Categories, Products, search and recommendations (own database)
│   ├── catalog/                         # domain.py holds the rules; http.py and grpc_api.py let others in; migrations/ with Alembic
│   ├── proto/                           # its gRPC contract, which its callers generate their client from
│   └── tests/
├── chassis/                             # what every Go service needs: sign-in, HTTP server, telemetry, PostgreSQL, Temporal, and tools for their tests
├── checkout/                            # Checkout, in Go with Kratos v3: Orders, and the saga that sees each through (own database)
│   ├── cmd/server/                      # starts it; the tests of the whole service
│   └── internal/                        # biz (rules), saga (Temporal), data (PostgreSQL, the other services, Dapr), service, server, contracts (generated)
├── flags/                               # the feature flags, which are turned while the shop runs
├── gateway/                             # the API gateway: Envoy's configuration, and the script that fills in the addresses
├── inventory/                           # Inventory, in C# with FastEndpoints: stock, Availability and Reservations (own database)
│   ├── MicroCommerce.Inventory/         # laid out as Cart
│   ├── MicroCommerce.Inventory.Tests/
│   └── proto/
├── media/                               # Media, in Rust with axum: takes image files in, and gives them out in three sizes (own blob container)
├── notifications/                       # Notifications, in Go with Kratos v3: Notifications and emails (own database)
│   ├── api/                             # its API in protobuf, and the code generated from it
│   ├── cmd/server/                      # starts it
│   └── internal/                        # biz (rules), data (PostgreSQL, Keycloak, SMTP), jobs (Temporal), service, server, conf
├── payment/                             # Payment, in TypeScript with Fastify: Payment Attempts, Refunds and the simulated provider (own database)
│   ├── migrations/                      # plain SQL, run at the start
│   ├── proto/                           # its gRPC contract, which its callers generate their client from
│   └── src/                             # payment.ts holds the rules; Node runs the files as they are, without a build
└── web/                                 # the web app: React, Vite and TypeScript (pnpm), Tailwind CSS
    ├── public/                          # served as it is: icons, the manifest that makes it installable, the service worker and its offline page
    └── src/components/                  # shared components; ui/ holds shadcn/ui's

deploy/
├── k8s/                             # what Argo CD deploys, with Kustomize
│   ├── infra/                       # namespace infra: PostgreSQL, Redis, Temporal, Keycloak and its realm, storage, Mailpit, dashboard
│   └── marketplace/                 # base/ with the gateway, the services and the web app; overlays/dev/ for namespace dev
├── terraform/                       # OpenTofu: the local cluster (kind), Argo CD, KEDA and the Secrets
├── web.Dockerfile
├── load.mjs                         # load generator: requests to Inventory
└── events.mjs                       # the same with events for Notifications
```

## Migrations

Migrations are applied at startup in Development. To add one to a C# service:

```bash
dotnet ef migrations add <Name> --project src/cart/MicroCommerce.Cart -o Data/Migrations
dotnet ef migrations add <Name> --project src/inventory/MicroCommerce.Inventory -o Data/Migrations
```

The other services apply their own at startup: Catalog from `src/catalog/catalog/migrations/versions`, Payment from `src/payment/migrations`,
Checkout from `src/checkout/internal/data/migrations`, and the notification service from `src/notifications/internal/data/migrations`.

## OpenAPI files

Each service describes the HTTP API that the web app calls in an `openapi.yaml` in its folder, such as `src/cart/openapi.yaml`.
The web app reaches Catalog, Inventory, Checkout and Payment through the gateway with their name in front: `/api/orders` of Checkout is `/api/checkout/orders` there.
The files are generated from the code, so don't edit them. After changing an endpoint, write its service's file again and commit it:

| Service | Command |
|---------|---------|
| Cart | `UPDATE_OPENAPI=1 dotnet test --project src/cart/MicroCommerce.Cart.Tests -- --filter-class '*OpenApiTests'` |
| Inventory | `UPDATE_OPENAPI=1 dotnet test --project src/inventory/MicroCommerce.Inventory.Tests -- --filter-class '*OpenApiTests'` |
| Catalog | `src/catalog/generate.sh` |
| Checkout | `go -C src/checkout generate ./...` |
| Notifications | `go -C src/notifications generate ./...` |
| Payment | `pnpm --dir src/payment generate` |
| Media | `(cd src/media && UPDATE_OPENAPI=1 cargo test --test openapi)` |

CI fails when a file no longer matches its service. Cart, Inventory and Media need a refusal's status and description next to the
endpoint, Checkout in `internal/service/openapi_test.go`, and Payment in `src/schemas.ts`.

## Feature flags

A flag is for giving something new to a few visitors first, or for turning something off without a deployment. A setting that
doesn't change while the shop runs is an environment variable instead.

Services ask through [OpenFeature](https://openfeature.dev), which has the same few calls in every language, and only the line that names the provider
knows of flagd. To add a flag, put it in `src/flags/flags.json`, and ask for it as `src/catalog/catalog/flags.py` does. Test both of its
sides. Take it out again once everyone has the feature and nobody needs to turn it off.

## Notification service API

It is defined in `api/notifications/v1/notifications.proto`, and its settings in `internal/conf/conf.proto`. After changing either,
generate the code and `openapi.yaml` again and commit them:

```bash
cd src/notifications && go generate ./...
```

## Catalog's contract

What other services ask of Catalog is defined in `src/catalog/proto`. After changing it, generate the code again and commit it:

```bash
src/catalog/generate.sh
cd src/checkout && go generate ./...
```

The second line also follows a change to the contracts of Cart, Inventory and Payment. .NET generates its code when it builds.

## Web app components

The web app uses [shadcn/ui](https://ui.shadcn.com/docs/components) on Base UI. Add a component from
`src/web` with `pnpm dlx shadcn add <component>`; it is copied into `src/components/ui`. Colours
are the variables in `src/index.css`, for light and dark, so use classes such as `bg-primary`, never fixed colours.

The style is shadcn/ui's Luma, set in `components.json`, so a new component arrives in it. Use `bg-primary` for filled
surfaces, and `text-brand` or `border-brand` for text and lines, because the primary colour is too dark for those in the
dark theme.

## Web app state

| What | Where |
|------|-------|
| Anything the API returned | [TanStack Query](https://tanstack.com/query/latest). Each area lists its queries in `queries.ts`; change data with `useMutation`, then update or invalidate the query. |
| Shared state that only the browser knows (theme, the Delivery Address being typed) | A [Zustand](https://zustand.docs.pmnd.rs) store. Persist only what isn't personal. |
| State of one component | `useState` |

Never copy API data into a store. A form that saves against a `version` spreads `forForm` into its query, so a
background read can't change the version below the edits. Tests render with `renderWithQueries` from `src/test`.

## Static analysis

SonarCloud analyses every pull request. Its rules also run locally, so that a finding fails here first:

```bash
dotnet build MicroCommerce.slnx                        # C#: SonarAnalyzer.CSharp, as errors
pnpm --dir src/web lint                  # web app: TypeScript, ESLint with SonarJS, and Prettier
pnpm --dir src/payment lint              # Payment: the same
pnpm --dir src/aspire/e2e lint           # browser tests in TypeScript: the same
(cd src/catalog && uv run ruff check && uv run mypy)  # Python: ruff, and types in strict mode
for m in chassis checkout notifications; do (cd src/$m && golangci-lint run); done  # Go: linters that match Sonar's rules
(cd src/media && cargo clippy --all-targets -- -D warnings)  # Rust
```

What was already there when the rules came in is listed in the `.editorconfig` of `src/aspire` and `src/cart`,
`src/web/eslint-suppressions.json` and each `.golangci.yml`. Those lists only get shorter: fix new findings instead of adding them.
After fixing an old one in the web app, run `pnpm exec eslint . --prune-suppressions` there.

The `.editorconfig` at the root has what all files share. Each folder in `src` has its own on top of it for its language.

Two Git hooks, in `.githooks`, look only at what changed:

| When | What happens |
|------|--------------|
| `git commit` | The staged C#, Go, Rust, Python and TypeScript files are formatted. |
| `git push` | The commands above run for the parts that changed, plus `dotnet format --verify-no-changes` for C#. A finding stops the push. |

A tool that isn't installed is skipped with a message. `--no-verify` skips a hook once; CI still checks everything.

Only SonarCloud finds duplicated code, conditions that never change (S2583), and problems in CSS, HTML, shell scripts,
Dockerfiles and Kubernetes manifests.

The web app, Payment and the browser tests have two TypeScripts: `typescript-7` checks the types, and `typescript` is version 6 for typescript-eslint, which
doesn't support 7 yet.

## Tests

| Suite | Covers | Needs |
|-------|--------|-------|
| `src/cart/MicroCommerce.Cart.Tests` | The rules of a Cart and of money. The whole service on a real PostgreSQL (FastEndpoints.Testing) with signed test tokens: every endpoint, what Checkout asks with gRPC, and a Catalog or Inventory that is away | A container runtime (Testcontainers: PostgreSQL) |
| `src/inventory/MicroCommerce.Inventory.Tests` | The rules of stock and Reservations. The whole service in the same way: every endpoint, what Checkout and Cart ask with gRPC, 200 Orders racing for 10 units, and a start without a database | A container runtime (Testcontainers: PostgreSQL) |
| `src/aspire/MicroCommerce.ToolingTests` | The Helm chart that `aspire deploy` installs, and that `deploy/` keeps up with it. That no token stays in a browser trace | Nothing |
| `src/aspire/MicroCommerce.IntegrationTests` | The whole AppHost (Aspire.Hosting.Testing): every resource healthy, real Keycloak tokens against Cart and Inventory, a restart of Checkout while an Order waits, Payment, Inventory and Checkout killed in the middle of a purchase, which service the API gateway passes each path on to, that the services and their Dapr sidecars are closed to other machines, the Refund of a late payment, and the Notifications and email that follow | A container runtime, Go, Rust, uv, Node.js and the Dapr CLI (`dapr init --slim`) |
| `src/aspire/MicroCommerce.E2ETests` | What a person does in Chromium against the whole AppHost: sign-in and passkeys, a Buyer's browsing, Cart, Order and payment up to the email in Mailpit, what an Admin does with Categories, Products and Orders, and the shop on a phone without a connection | What the integration tests need, and port 5174 free. Chromium downloads itself on the first run |
| `src/aspire/e2e` (Playwright) | The browser tests in TypeScript, so far one whole purchase. The suite above runs them too, against the same shop | The same |
| `src/checkout` (Go) | The rules of an address and a total, and the saga when others are away for minutes, on Temporal's test clock. The whole service on real systems, with the other services played over real gRPC: placing, races, payment, a window that closes, late money, who may see what | A container runtime (Testcontainers: PostgreSQL and Temporal). `-short` runs the unit tests only, without one |
| `src/chassis` (Go) | Which access tokens count | Nothing |
| `src/notifications` (Go) | Unit tests: which event says what, the configuration, and faults that a real system can't be made to have. The rest run the whole service, or its store, on real systems: tokens and verified addresses from Keycloak with the dev realm, emails in Mailpit, retries, an outage and a restart, the live stream and the daily deletion | A container runtime (Testcontainers: PostgreSQL, Temporal, Keycloak and Mailpit). `-short` runs the unit tests only, without one |
| `src/media` (Rust) | What becomes of a file: sizes, formats, turned photos, hidden data, files that are huge once unpacked. The whole service on real systems: who may upload and delete, what is refused and why, several uploads at once | A container runtime (Testcontainers: Azurite and Keycloak). `--test resize` runs without one |
| `src/payment` (Vitest) | The rules: what counts, what is refunded and why. The whole service on a real PostgreSQL: gRPC and HTTP, forged and repeated confirmations, two payments at once, events that survive a broker or a process that is away | A container runtime (Testcontainers: PostgreSQL). `pnpm exec vitest run test/payment.test.ts` runs without one |
| `src/catalog` (pytest) | The rules of a Product and a Category. The whole service on a real PostgreSQL: what visitors find and what only Admins may change, edits at the same time, and the gRPC contract. Search by meaning with the real model, and without it | A container runtime (Testcontainers: PostgreSQL and Docker Model Runner, which downloads the model). `uv run pytest -m 'not integration and not performance'` runs without one |
| `src/web` (Vitest) | The home page signed out and signed in, and the search in its address; the theme and the Category dialogs; the admin area, price, image order and uploads | Nothing |

```bash
dotnet test --solution MicroCommerce.slnx             # every .NET suite
dotnet test --project src/cart/MicroCommerce.Cart.Tests             # Cart
dotnet test --project src/inventory/MicroCommerce.Inventory.Tests   # Inventory
dotnet test --project src/aspire/MicroCommerce.E2ETests    # browser tests only
pnpm --dir src/web test                 # web app unit tests
go -C src/notifications test -race ./... # notification service
go -C src/checkout test -race ./...     # Checkout
go -C src/chassis test -race ./...      # what the two share
(cd src/media && cargo test)            # Media
pnpm --dir src/payment test             # Payment
(cd src/catalog && uv run pytest)       # Catalog
```

### On every pull request

The [CI workflow](../.github/workflows/ci.yml) runs all of these on GitHub for each pull request and each change to `master`:

| Check | Runs |
|-------|------|
| `Build and format` | `dotnet build MicroCommerce.slnx`, then `dotnet format MicroCommerce.slnx --verify-no-changes` |
| `Cart tests`, `Inventory tests`, `Tooling tests`, `Integration tests`, `Browser tests` | The five .NET suites above, each on its own machine. `Browser tests` also lints and runs the ones in TypeScript |
| `Web app` | The web app's `lint`, `build` and tests |
| `Notification service`, `Checkout service`, `Go chassis` | `gofmt`, `go mod tidy`, `go generate`, `golangci-lint` and the Go tests, each on its own machine |
| `Media service` | `cargo fmt`, `clippy` and the Rust tests |
| `Payment service` | Payment's `generate`, `lint` and tests |
| `Catalog service` | Catalog's `generate.sh`, `ruff`, `mypy` and tests |
| `Container images` | Builds the images of the services and the web app, and [Trivy](https://trivy.dev) looks for known vulnerabilities in them |
| `CI passed` | Nothing: it passes when none of the others failed |

`Container images` fails on a high or critical vulnerability that has a fix, so it can turn red without a change of yours: update the
library or the base image that it names. If that isn't possible yet, add it to [`.trivyignore.yaml`](../.trivyignore.yaml) with the reason
and a date.

The run's **Summary** names each failed .NET test with its error, and keeps the report of a failed suite for 14 days; for the
browser tests that includes the screenshots and traces. A change to documentation only (`*.md`, `specs/`, `docs/`) skips the suites.
To run it for a branch without a pull request, choose **Actions › CI › Run workflow**.

To keep a red pull request from being merged, the repository's owner adds `CI passed` under **Settings › Rules › Rulesets ›
master › Require status checks to pass**. The others don't need to be listed.

### Integration tests

They start the AppHost with `--EphemeralResources=true`: they use throwaway containers
on random ports and random seeded passwords, and remove everything when the run ends. They never
touch your dev containers or data.

### Browser tests

They run next to your own `aspire run`, with their own throwaway containers. Run one journey (`SignIn`, `Buyer`,
`Admin` or `Phone`) or one test, and set `HEADED=1` to watch the browser:

```bash
dotnet test --project src/aspire/MicroCommerce.E2ETests -- --filter-trait "Journey=Admin"
HEADED=1 dotnet test --project src/aspire/MicroCommerce.E2ETests -- --filter-method "*An_admin_publishes_a_product*"
```

The newer ones are written in TypeScript, in `src/aspire/e2e`. To run, watch and replay them step by step in Playwright's
[UI mode](https://playwright.dev/docs/test-ui-mode):

```bash
pnpm --dir src/aspire/e2e ui             # starts a shop, then opens the window; close the window to remove the shop
pnpm --dir src/aspire/e2e test           # the same tests without a window
```

`MicroCommerce.E2ETests` starts the shop for them and hands over its addresses and passwords (`TypeScriptTests.cs`), so
`npx playwright test` alone doesn't work. While the window is open you can change a test and run it again without a restart.
`PLAYWRIGHT_ARGS` passes other options to Playwright, for example `PLAYWRIGHT_ARGS=--headed pnpm --dir src/aspire/e2e test`.
All tests share one shop, also at the same time, so each makes its own Accounts and Products. Write new browser tests here.

The HTML report is in `TestResults/`. A failed test also leaves a screenshot and a trace in `TestResults/e2e/`, which
the report names. Replay a trace with `npx playwright show-trace <zip>`. Tokens and passwords are
removed from it.

### Performance checks

The performance checks only run when asked for: a Cart with 50 lines, and the shop with 10,000 Products.

```bash
dotnet test --project src/cart/MicroCommerce.Cart.Tests --explicit only
(cd src/catalog && uv run pytest -m performance)
```

The restart test also runs on its own for the 10-run reliability check:

```bash
for i in $(seq 10); do dotnet test --project src/aspire/MicroCommerce.IntegrationTests -- --filter-method "*After_a_restart*" || break; done
```

## Claude Code in the cloud

[`.claude/hooks/session-start.sh`](../.claude/hooks/session-start.sh) prepares a cloud session: it starts Docker, and runs the
dev container's [`install.sh`](../.devcontainer/install.sh), which installs whatever of [the prerequisites](running.md#prerequisites) the image lacks and the packages of every service. It takes under a minute the first time and a few seconds after that. On your own machine
it does nothing.

- **A session on this repository** runs it by itself, as a SessionStart hook.
- **A thread of a claude.ai project** [doesn't run a repository's hooks](https://code.claude.com/docs/en/cloud-environments#install-dependencies-with-a-sessionstart-hook).
  Set this once as the **Setup script** of its cloud environment. The result is cached, so later threads start with everything installed:

  ```bash
  #!/bin/bash
  set -e
  script=micro-commerce/.claude/hooks/session-start.sh
  [ -f "$script" ] || exit 0
  CLAUDE_CODE_REMOTE=true "$script" --without-docker
  # The cache keeps files only, so each session still has to start Docker.
  mkdir -p ~/.claude
  echo 'Before the first build or test in micro-commerce, run its .claude/hooks/session-start.sh: it starts Docker.' >~/.claude/CLAUDE.md
  ```

A new tool or service must be added to `install.sh`. It reads the versions from the files that already pin them.
