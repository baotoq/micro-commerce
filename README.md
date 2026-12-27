# MicroCommerce

A Marketplace built on .NET 11, Aspire, FastEndpoints, EF Core with PostgreSQL, ClickHouse, Temporal,
Dapr, Keycloak and a React + Vite web app, with a notification service in Go on Kratos. The domain vocabulary is in [CONTEXT.md](CONTEXT.md) and the
engineering rules are in [the constitution](.specify/memory/constitution.md).

## Prerequisites

| Tool | Version | Check |
|------|---------|-------|
| .NET SDK | 11.0.101 (pinned in `global.json`) | `dotnet --version` |
| Aspire CLI | 17.0 | `aspire --version` |
| Node.js and pnpm | Node 24 or later, pnpm 10.30.1 (pinned in the web app's `package.json`) | `node -v && pnpm -v` |
| Go | 1.27.5 or later (`brew install go`) | `go version` |
| golangci-lint | 2.16.0 ([install](https://golangci-lint.run/docs/welcome/install/local/)) | `golangci-lint version` |
| Container runtime | Docker or Podman | `docker info` or `podman info` |
| Dapr CLI and runtime | 1.19 or later | `dapr --version` |

One-time setup:

```bash
dapr init --slim                           # installs daprd only; no containers
pnpm --dir src/MicroCommerce.Web install   # also turns on the Git hooks
```

**Podman users** need these environment variables in their shell profile. Aspire and
Testcontainers don't see a shell `docker` alias.

```bash
export ASPIRE_CONTAINER_RUNTIME=podman
export DOCKER_HOST="unix://$(podman machine inspect --format '{{.ConnectionInfo.PodmanSocket.Path}}')"
export TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE=/var/run/docker.sock
```

## Run

```bash
aspire run
```

This starts PostgreSQL, ClickHouse, Redis, Temporal, Keycloak (with the `micro-commerce` realm imported), Azure
Blob Storage as the Azurite emulator (`storage` and `blobs`, for Product images), the ApiService
with its Dapr sidecar, the notification service with its own, Mailpit, and the web app. In Development the API also seeds a starter Category tree.
Then:

- **Dashboard**: the URL that `aspire run` prints. Every resource should become Running or Healthy.
  **Traces** follow a click from the browser (`web-browser`) through the API, its database and ClickHouse calls and
  the Temporal workflows. **Metrics** has the Marketplace's own figures under `apiservice` › `MicroCommerce.Buying`,
  such as Checkouts by status and failed Payment Attempts ([035](specs/035-telemetry/spec.md)).
- **Web app**: <http://localhost:5173>.
- **API reference (Scalar)**: `<apiservice-url>/scalar/v1`, in Development only. The OpenAPI
  document is at `<apiservice-url>/openapi/v1.json`.
- **Emails**: the `mailpit` resource shows every email the Marketplace sends. None leaves your machine.
- **Temporal UI**: the `ui` endpoint of the `temporal` resource.
- **Dev sign-in**: the seeded Accounts are `buyer`, `merchant` (no Merchant yet: open one with
  **Open your Shop**) and `operator` (a Platform Operator). Their passwords are generated on the
  first run and kept in user secrets. Find them in the dashboard under **Parameters**:
  `dev-buyer-password`, `dev-merchant-password` and `dev-operator-password`. Once signed in, choose
  **Add a passkey** to sign in with a fingerprint, face or PIN the next time.

Dev runs keep their containers and data volumes between runs. Keycloak imports the realm only when
it doesn't have it yet, so after editing `deploy/k8s/infra/keycloak/realms/micro-commerce-realm.json`,
delete the Keycloak container and its volume. **Coming from before 029?** The realm now has passkeys turned
on (and, since 002, the `merchant` user), so delete them once. **Coming from before 019?** The same goes: without the
notification service's client, no email is sent.

The Traffic Overview (Product views and Search keywords, replicated from PostgreSQL to ClickHouse) is walked
through in [specs/030-traffic-overview/quickstart.md](specs/030-traffic-overview/quickstart.md).

The Catalog (open a Merchant, list Products, browse, Categories, moderation) is walked through in
[specs/002-product-catalog/quickstart.md](specs/002-product-catalog/quickstart.md).

A signed-in Buyer fills a Cart and places a Checkout, which holds the stock for 15 minutes. A Temporal
workflow, `checkout-{id}`, then expires it and releases the stock, unless the Buyer pays first.

**Pay** leads to a simulated payment provider: no real money moves. Its page approves or declines, and can
confirm late or several times, to see what the Marketplace makes of it. Approve after the 15 minutes, or pay
twice, and the money comes back as a Refund, which Platform Operators see under **Platform operations ›
Refunds**. The simulated provider exists in Development and the local cluster only.

These settings of the ApiService change it:

| Setting | Default | Meaning |
|---------|---------|---------|
| `Buying:PaymentWindow` | `00:15:00` | How long a Checkout can await payment |
| `Buying:ReservationGrace` | `00:05:00` | How much longer its stock stays held if nothing releases it |
| `Buying:ShippingFee` | `30000` | The flat Shipping Fee per Merchant |
| `Payments:ConfirmationKey` | generated by the AppHost | Signs the payment provider's confirmations |
| `SimulatedProvider:Enabled` | `true` in Development | Whether the simulated payment provider exists |
| `SimulatedProvider:ConfirmationUrl` | set by the AppHost | Where it sends its confirmations: the ApiService itself |

A Merchant schedules a Flash Sale under **Merchant Centre › Flash Sales**. It starts and ends by the
clock, and Product pages that are already open show the price, the countdown and what is left without a
reload.

A Merchant creates Vouchers under **Merchant Centre › Vouchers** and hands out their codes. A Buyer types one
at Checkout, at most one per Shop.

The bell tells an Account what happened to its Checkouts and Products, at once and without a reload. Under **See all and choose
your emails** it turns off the emails that aren't about money ([019](specs/019-notifications/plan.md)).

## Run on Kubernetes

The Marketplace also runs on a local [kind](https://kind.sigs.k8s.io/) cluster, where the API scales from 2 to 6 copies
with load. Its own services are in the namespace `dev`, and what they need, such as PostgreSQL and Keycloak, in `infra`.

Git decides what runs there. [deploy/k8s](deploy/k8s) describes it with [Kustomize](https://kustomize.io/). After a merge
to `master`, the Deliver workflow pushes the images to GHCR.
[Argo CD Image Updater](https://argocd-image-updater.readthedocs.io/) in the cluster commits their tags to that folder, and
[Argo CD](https://argo-cd.readthedocs.io/) deploys it.

It needs Docker, Terraform 1.11 or later and `kubectl`, and the ports `aspire run` uses (5173 and 8080), so stop
that first.

```bash
terraform -chdir=deploy/terraform init
terraform -chdir=deploy/terraform apply                      # the cluster, Argo CD and the Marketplace
terraform -chdir=deploy/terraform output account_passwords   # to sign in
```

Image Updater needs a GitHub token and a signing key:
[set them up once](specs/036-gitops/quickstart.md#scenario-2-let-new-versions-deploy-themselves-us1). Without a token the
cluster stays on the image tags that are in Git.

Then open <http://localhost:5173>, or Argo CD at <http://localhost:8081>. [The quickstart](specs/036-gitops/quickstart.md)
shows how to roll back and how to try work that isn't merged with `aspire deploy`. To put load on it, kill copies and see
what survives, follow [031's quickstart](specs/031-kubernetes-deployment/quickstart.md) from scenario 2.
`terraform -chdir=deploy/terraform destroy` removes everything.

A setting, image or Secret added to the AppHost also goes in `deploy/k8s` or `deploy/terraform/secrets.tf`; a test fails
until it does.

The cluster has no ClickHouse, so the Traffic Overview reports itself as unavailable there. Mailpit catches the emails there
too: `kubectl -n infra port-forward service/mailpit 8025`, then open <http://localhost:8025>.

## Layout

```text
.githooks/                           # format before a commit, lint before a push
.github/workflows/                   # ci.yml tests, deliver.yml builds what Argo CD deploys
global.json                          # SDK 11.0.101, Microsoft.Testing.Platform runner
MicroCommerce.slnx
Directory.Build.props                # nullable, warnings as errors, Sonar's analyzer
Directory.Packages.props             # every package version, pinned centrally

src/
├── MicroCommerce.AppHost/           # Aspire: postgres, clickhouse, redis, temporal, keycloak, azurite, dapr pubsub, apiservice and notifications + sidecars, mailpit, web
│   └── ClickHouse/                  # where ClickHouse finds PostgreSQL; values come from ${ENV}
├── MicroCommerce.ServiceDefaults/   # OpenTelemetry, health checks, service discovery, resilience
├── MicroCommerce.Domain/            # aggregates, value objects and typed IDs; references only Vogen
├── MicroCommerce.ApiService/
│   ├── Features/                    # vertical slices: endpoints, validators, workflows, handlers
│   │   ├── Accounts/                # Merchants (own DbContext, schema accounts)
│   │   ├── Buying/                  # Carts, Checkouts, Vouchers, Payments and Refunds (own DbContext, schema buying)
│   │   ├── Catalog/                 # Categories, Products, images, Marketplace, Reservations, Flash Sales (own DbContext, schema catalog)
│   │   ├── SimulatedProvider/       # stands in for a payment provider; development only
│   │   └── Traffic/                 # Product views, searches, Traffic Overview (own DbContext, schema traffic)
│   └── Infrastructure/              # Data (EF Core), Messaging (Dapr), Mapping (Mapperly), OpenApi
├── MicroCommerce.Notifications/     # Go and Kratos v3: Notifications and emails (own schema notifications)
│   ├── api/                         # its API in protobuf, and the code generated from it
│   ├── cmd/server/                  # starts it
│   └── internal/                    # biz (rules), data (PostgreSQL, Keycloak, SMTP), jobs (Temporal), service, server, conf
└── MicroCommerce.Web/               # React + Vite + TypeScript (pnpm), Tailwind CSS
    └── src/components/              # shared components; ui/ holds shadcn/ui's

deploy/
├── k8s/                             # what Argo CD deploys, with Kustomize
│   ├── infra/                       # namespace infra: PostgreSQL, Redis, Temporal, Keycloak and its realm, storage, Mailpit, dashboard
│   └── marketplace/                 # base/ with the API, the notification service and the web app; overlays/dev/ for namespace dev
├── terraform/                       # the local cluster (kind), Argo CD and the Secrets
├── web.Dockerfile
└── load.mjs                         # load generator

tests/
├── MicroCommerce.UnitTests/         # no infrastructure
├── MicroCommerce.FunctionalTests/   # API in process, Testcontainers
├── MicroCommerce.IntegrationTests/  # whole AppHost, Aspire.Hosting.Testing
├── MicroCommerce.E2ETests/          # whole AppHost in a real browser, Playwright
└── load/                            # k6
```

## Migrations

Migrations are applied at startup in Development. Each area has its own DbContext, schema and
migrations. To add one:

```bash
cd src/MicroCommerce.ApiService
dotnet ef migrations add <Name> --context AppDbContext      -o Infrastructure/Data/Migrations
dotnet ef migrations add <Name> --context AccountsDbContext -o Features/Accounts/Data/Migrations
dotnet ef migrations add <Name> --context BuyingDbContext   -o Features/Buying/Data/Migrations
dotnet ef migrations add <Name> --context CatalogDbContext  -o Features/Catalog/Data/Migrations
dotnet ef migrations add <Name> --context TrafficDbContext  -o Features/Traffic/Data/Migrations
```

The notification service applies its own at startup, from `src/MicroCommerce.Notifications/internal/data/migrations`.

## Notification service API

It is defined in `api/notifications/v1/notifications.proto`, and its settings in `internal/conf/conf.proto`. After changing either,
generate the code again and commit it:

```bash
cd src/MicroCommerce.Notifications && go generate ./...
```

## Web app components

The web app uses [shadcn/ui](https://ui.shadcn.com/docs/components) on Base UI. Add a component from
`src/MicroCommerce.Web` with `pnpm dlx shadcn add <component>`; it is copied into `src/components/ui`. Colours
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
pnpm --dir src/MicroCommerce.Web lint                  # web app: TypeScript, and ESLint with SonarJS
(cd src/MicroCommerce.Notifications && golangci-lint run)  # Go: linters that match Sonar's rules
```

What was already there when the rules came in is listed in `.editorconfig`, `src/MicroCommerce.Web/eslint-suppressions.json`
and `src/MicroCommerce.Notifications/.golangci.yml`. Those lists only get shorter: fix new findings instead of adding them.
After fixing an old one in the web app, run `pnpm exec eslint . --prune-suppressions` there.

Two Git hooks, in `.githooks`, look only at what changed:

| When | What happens |
|------|--------------|
| `git commit` | The staged C# and Go files are formatted. The web app has no formatter. |
| `git push` | The commands above run for the parts that changed, plus `dotnet format --verify-no-changes` for C#. A finding stops the push. |

A tool that isn't installed is skipped with a message. `--no-verify` skips a hook once; CI still checks everything.

Only SonarCloud finds duplicated code, conditions that never change (S2583), and problems in CSS, HTML, shell scripts,
Dockerfiles and Kubernetes manifests.

The web app has two TypeScripts: `typescript-7` compiles it, and `typescript` is version 6 for typescript-eslint, which
doesn't support 7 yet.

## Tests

| Suite | Covers | Needs |
|-------|--------|-------|
| `tests/MicroCommerce.UnitTests` | Domain rules, validators, the Mapperly response mappings, request context, exception handling, activities with NSubstitute doubles, and the workflow on Temporal's time-skipping test server | No database, container or running service. The Temporal test server binary is downloaded on first use and cached. |
| `tests/MicroCommerce.FunctionalTests` | Every endpoint in process (FastEndpoints.Testing) with signed test tokens: success, validation, 401 and 403. Also the inbox de-duplication, and the workflow against a real Temporal server. Also the Helm chart that `aspire deploy` installs | A container runtime (Testcontainers: PostgreSQL, ClickHouse, Temporal and Azurite) |
| `tests/MicroCommerce.IntegrationTests` | The whole AppHost (Aspire.Hosting.Testing): every resource healthy, real Keycloak tokens against `/api/me`, the sample process end to end through the real Dapr sidecar, an API restart while a process or a Checkout waits, and the Notifications and email that follow | A container runtime, Go and the Dapr CLI (`dapr init --slim`) |
| `tests/MicroCommerce.E2ETests` | What a person does in Chromium against the whole AppHost: sign-in and passkeys, a Buyer's browsing, Cart, Checkout and payment up to the email in Mailpit, a Merchant's Shop, Products, Flash Sales, Vouchers and Traffic Overview, and the Platform Operator area | What the integration tests need, and port 5174 free. Chromium downloads itself on the first run |
| `src/MicroCommerce.Notifications` (Go) | Unit tests: which event says what, the configuration, and faults that a real system can't be made to have. The rest run the whole service, or its store, on real systems: tokens and verified addresses from Keycloak with the dev realm, emails in Mailpit, retries, an outage and a restart, the live stream and the daily deletion | A container runtime (Testcontainers: PostgreSQL, Temporal, Keycloak and Mailpit). `-short` runs the unit tests only, without one |
| `src/MicroCommerce.Web` (Vitest) | The home page signed out, signed in, and with the API unreachable; the theme and the Category dialogs; the Variant grid, price, image order and authenticated image helpers | Nothing |

```bash
dotnet test --solution MicroCommerce.slnx             # every .NET suite
dotnet test --project tests/MicroCommerce.UnitTests   # unit tests only
dotnet test --project tests/MicroCommerce.E2ETests    # browser tests only
pnpm --dir src/MicroCommerce.Web test                 # web app unit tests
go -C src/MicroCommerce.Notifications test -race ./... # notification service
```

### On every pull request

The [CI workflow](.github/workflows/ci.yml) runs all of these on GitHub for each pull request and each change to `master`:

| Check | Runs |
|-------|------|
| `Build and format` | `dotnet build MicroCommerce.slnx`, then `dotnet format MicroCommerce.slnx --verify-no-changes` |
| `Unit tests`, `Functional tests`, `Integration tests`, `Browser tests` | The four .NET suites above, each on its own machine |
| `Web app` | The web app's `lint`, `build` and tests |
| `Notification service` | `gofmt`, `golangci-lint` and the Go tests |
| `CI passed` | Nothing: it passes when none of the others failed |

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
`Merchant` or `PlatformOperator`) or one test, and set `HEADED=1` to watch the browser:

```bash
dotnet test --project tests/MicroCommerce.E2ETests -- --filter-trait "Journey=Merchant"
HEADED=1 dotnet test --project tests/MicroCommerce.E2ETests -- --filter-method "*A_merchant_publishes_a_product*"
```

The HTML report is in `TestResults/`. A failed test also leaves a screenshot and a trace in `TestResults/e2e/`, which
the report names. Replay a trace with `npx playwright show-trace <zip>`. Tokens are removed from it, and it never
contains a password.

### Performance checks

The performance checks (Marketplace with 10,000 Products, Cart and placement with 50 lines) are explicit
tests, so they only run when asked for. So is the one that pays 1,000 Checkouts at random and compares the money:

```bash
dotnet test --project tests/MicroCommerce.FunctionalTests --explicit only
```

The restart test (`Category=Restart`) also runs on its own for the 10-run reliability check:

```bash
for i in $(seq 10); do dotnet test --project tests/MicroCommerce.IntegrationTests -- --filter-trait "Category=Restart" || break; done
```

### Load test

[tests/load/flash-sale.js](tests/load/flash-sale.js) lets 200 Buyers race for 10 Flash Sale units while 50
people keep reloading the Product page. It fails unless exactly 10 are sold and the p95 stays within the
specs. It creates hundreds of Accounts, so run it against a throwaway Marketplace. Start one:

```bash
aspire run -- --EphemeralResources=true --FixedPorts=true
```

Then, with `keycloak-password` from the dashboard's **Parameters**:

```bash
export KEYCLOAK_ADMIN_PASSWORD=...
docker run --rm --network host -v "$PWD/tests/load:/load:ro" \
  -e API_URL=http://localhost:5455 -e KEYCLOAK_URL=https://localhost:8080 \
  -e KEYCLOAK_ADMIN_PASSWORD -e K6_INSECURE_SKIP_TLS_VERIFY=true \
  grafana/k6:2.4.0 run /load/flash-sale.js
```

The first run after a start also measures the warm-up, so go by the second one. `BUYERS`, `UNITS` and
`VIEWERS` change the size.
