# MicroCommerce

A Marketplace built on .NET 11, Aspire, FastEndpoints, EF Core with PostgreSQL, ClickHouse, Temporal,
Dapr, Keycloak and a React + Vite web app. The domain vocabulary is in [CONTEXT.md](CONTEXT.md) and the
engineering rules are in [the constitution](.specify/memory/constitution.md).

## Prerequisites

| Tool | Version | Check |
|------|---------|-------|
| .NET SDK | 11.0.101 (pinned in `global.json`) | `dotnet --version` |
| Aspire CLI | 17.0 | `aspire --version` |
| Node.js and pnpm | Node 24 or later, pnpm | `node -v && pnpm -v` |
| Container runtime | Docker or Podman | `docker info` or `podman info` |
| Dapr CLI and runtime | 1.19 or later | `dapr --version` |

One-time setup:

```bash
dapr init --slim                      # installs daprd only; no containers
pnpm --dir src/MicroCommerce.Web install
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
with its Dapr sidecar, and the web app. In Development the API also seeds a starter Category tree.
Then:

- **Dashboard**: the URL that `aspire run` prints. Every resource should become Running or Healthy.
- **Web app**: <http://localhost:5173>.
- **API reference (Scalar)**: `<apiservice-url>/scalar/v1`, in Development only. The OpenAPI
  document is at `<apiservice-url>/openapi/v1.json`.
- **Temporal UI**: the `ui` endpoint of the `temporal` resource.
- **Dev sign-in**: the seeded Accounts are `buyer`, `merchant` (no Merchant yet: open one with
  **Open your Shop**) and `operator` (a Platform Operator). Their passwords are generated on the
  first run and kept in user secrets. Find them in the dashboard under **Parameters**:
  `dev-buyer-password`, `dev-merchant-password` and `dev-operator-password`. Once signed in, choose
  **Add a passkey** to sign in with a fingerprint, face or PIN the next time.

Dev runs keep their containers and data volumes between runs. Keycloak imports the realm only when
it doesn't have it yet, so after editing `src/MicroCommerce.AppHost/Realms/micro-commerce-realm.json`,
delete the Keycloak container and its volume. **Coming from before 029?** The realm now has passkeys turned
on (and, since 002, the `merchant` user), so delete them once.

The Traffic Overview (Product views and Search keywords, replicated from PostgreSQL to ClickHouse) is walked
through in [specs/030-traffic-overview/quickstart.md](specs/030-traffic-overview/quickstart.md).

The Catalog (open a Merchant, list Products, browse, Categories, moderation) is walked through in
[specs/002-product-catalog/quickstart.md](specs/002-product-catalog/quickstart.md).

A signed-in Buyer fills a Cart and places a Checkout, which holds the stock for 15 minutes. A Temporal
workflow, `checkout-{id}`, then expires it and releases the stock. Paying isn't built yet. These settings
of the ApiService change it:

| Setting | Default | Meaning |
|---------|---------|---------|
| `Buying:PaymentWindow` | `00:15:00` | How long a Checkout can await payment |
| `Buying:ReservationGrace` | `00:05:00` | How much longer its stock stays held if nothing releases it |
| `Buying:ShippingFee` | `30000` | The flat Shipping Fee per Merchant |

A Merchant schedules a Flash Sale under **Merchant Centre › Flash Sales**. It starts and ends by the
clock, and Product pages that are already open show the price, the countdown and what is left without a
reload.

## Run on Kubernetes

The same AppHost deploys to a local [kind](https://kind.sigs.k8s.io/) cluster, where the API scales from
2 to 6 copies with load. It needs Docker, `kubectl`, `kind` and Helm 4, and the ports `aspire run` uses
(5173 and 8080), so stop that first.

```bash
deploy/cluster.sh          # three nodes, an image registry and metrics-server
aspire deploy              # builds the images, generates the Helm chart and installs it
```

Then open <http://localhost:5173>. To put load on it, kill copies and see what survives, follow
[the quickstart](specs/031-kubernetes-deployment/quickstart.md). `deploy/cluster.sh delete` removes everything.

The cluster has no ClickHouse, so the Traffic Overview reports itself as unavailable there.

## Layout

```text
global.json                          # SDK 11.0.101, Microsoft.Testing.Platform runner
MicroCommerce.slnx
Directory.Build.props                # nullable, warnings as errors
Directory.Packages.props             # every package version, pinned centrally

src/
├── MicroCommerce.AppHost/           # Aspire: postgres, clickhouse, redis, temporal, keycloak, azurite, dapr pubsub, apiservice + sidecar, web
│   ├── ClickHouse/                  # where ClickHouse finds PostgreSQL; values come from ${ENV}
│   └── Realms/                      # Keycloak dev realm; passwords are ${ENV} placeholders
├── MicroCommerce.ServiceDefaults/   # OpenTelemetry, health checks, service discovery, resilience
├── MicroCommerce.Domain/            # aggregates, value objects and typed IDs; references only Vogen
├── MicroCommerce.ApiService/
│   ├── Features/                    # vertical slices: endpoints, validators, workflows, handlers
│   │   ├── Accounts/                # Merchants (own DbContext, schema accounts)
│   │   ├── Buying/                  # Carts, Checkouts and the payment window (own DbContext, schema buying)
│   │   ├── Catalog/                 # Categories, Products, images, Marketplace, Reservations, Flash Sales (own DbContext, schema catalog)
│   │   └── Traffic/                 # Product views, searches, Traffic Overview (own DbContext, schema traffic)
│   └── Infrastructure/              # Data (EF Core), Messaging (Dapr), Mapping (Mapperly), OpenApi
└── MicroCommerce.Web/               # React + Vite + TypeScript (pnpm), Tailwind CSS
    └── src/components/              # shared components; ui/ holds shadcn/ui's

deploy/                              # local Kubernetes cluster (kind) and a load generator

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

## Tests

| Suite | Covers | Needs |
|-------|--------|-------|
| `tests/MicroCommerce.UnitTests` | Domain rules, validators, the Mapperly response mappings, request context, exception handling, activities with NSubstitute doubles, and the workflow on Temporal's time-skipping test server | No database, container or running service. The Temporal test server binary is downloaded on first use and cached. |
| `tests/MicroCommerce.FunctionalTests` | Every endpoint in process (FastEndpoints.Testing) with signed test tokens: success, validation, 401 and 403. Also the inbox de-duplication, and the workflow against a real Temporal server. Also the Helm chart that `aspire deploy` installs | A container runtime (Testcontainers: PostgreSQL, ClickHouse, Temporal and Azurite) |
| `tests/MicroCommerce.IntegrationTests` | The whole AppHost (Aspire.Hosting.Testing): every resource healthy, real Keycloak tokens against `/api/me`, the sample process end to end through the real Dapr sidecar, and an API restart while a process or a Checkout waits | A container runtime and the Dapr CLI (`dapr init --slim`) |
| `tests/MicroCommerce.E2ETests` | What a person does in Chromium against the whole AppHost: sign-in and passkeys, a Buyer's browsing, Cart and Checkout, a Merchant's Shop, Products, Flash Sales and Traffic Overview, and the Platform Operator area | What the integration tests need, and port 5174 free. Chromium downloads itself on the first run |
| `src/MicroCommerce.Web` (Vitest) | The home page signed out, signed in, and with the API unreachable; the theme and the Category dialogs; the Variant grid, price, image order and authenticated image helpers | Nothing |

```bash
dotnet test --solution MicroCommerce.slnx             # every .NET suite
dotnet test --project tests/MicroCommerce.UnitTests   # unit tests only
dotnet test --project tests/MicroCommerce.E2ETests    # browser tests only
pnpm --dir src/MicroCommerce.Web test                 # web app unit tests
```

Integration tests start the AppHost with `--EphemeralResources=true`: they use throwaway containers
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
tests, so they only run when asked for:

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
