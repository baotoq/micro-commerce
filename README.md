# MicroCommerce

A simple online shop of seven small services in five languages, each with its own database: see [the specs](specs/README.md).

| Service | Does | Written in |
|---------|------|------------|
| Catalog | Products, Categories, search by word and by meaning, recommendations | Python, FastAPI |
| Cart | What a Buyer wants to buy | C#, FastEndpoints |
| Inventory | Stock, and the units held for Orders | C#, FastEndpoints |
| Checkout | Orders, and the saga that sees each through | Go, Kratos |
| Payment | Payment Attempts and Refunds, simulated | TypeScript, Fastify |
| Notifications | The bell and the emails | Go, Kratos |
| Media | Product images | Rust, axum |

Around them are a React web app, PostgreSQL, Temporal, Dapr on Redis, and Keycloak. Aspire starts everything. The domain vocabulary is in [CONTEXT.md](CONTEXT.md) and the
engineering rules are in [the constitution](.specify/memory/constitution.md).

## Prerequisites

Either open the [dev container](#dev-container), which has everything below, or install it yourself:

| Tool | Version | Check |
|------|---------|-------|
| .NET SDK | 11.0.101 (pinned in `global.json`) | `dotnet --version` |
| Aspire CLI | 17.0 | `aspire --version` |
| Node.js and pnpm | Node 24 or later, pnpm 10.30.1 (pinned in each `package.json`) | `node -v && pnpm -v` |
| Go | 1.27.5 or later (`brew install go`) | `go version` |
| Rust | 1.100.1 through [rustup](https://rustup.rs), which installs the version that `src/media` names | `rustup --version` |
| uv | 0.11.32 ([install](https://docs.astral.sh/uv/getting-started/installation/)), which downloads the Python that `src/catalog` names | `uv --version` |
| golangci-lint | 2.16.0 ([install](https://golangci-lint.run/docs/welcome/install/local/)) | `golangci-lint version` |
| Container runtime | Docker or Podman | `docker info` or `podman info` |
| Dapr CLI and runtime | 1.19 or later | `dapr --version` |

One-time setup:

```bash
dapr init --slim                           # installs daprd only; no containers
pnpm --dir src/web install   # also turns on the Git hooks
```

**Podman users** need these environment variables in their shell profile. Aspire and
Testcontainers don't see a shell `docker` alias.

```bash
export ASPIRE_CONTAINER_RUNTIME=podman
export DOCKER_HOST="unix://$(podman machine inspect --format '{{.ConnectionInfo.PodmanSocket.Path}}')"
export TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE=/var/run/docker.sock
```

### Dev container

[`.devcontainer`](.devcontainer/devcontainer.json) describes a container with every tool above, for Intel and Arm. You only need Docker, and VS Code
with the [Dev Containers](https://marketplace.visualstudio.com/items?itemName=ms-vscode-remote.remote-containers) extension:

1. Stop what else uses the ports 5173 and 8080, such as `aspire run` outside the container or the local cluster.
2. Run **Dev Containers: Reopen in Container** from the command palette. The first time takes a few minutes.
3. Run `aspire run` in VS Code's terminal, and open the same addresses as [without the container](#run).

- **Memory**: give Docker 10 GB or more (Docker Desktop › Settings › Resources). The running shop takes about 6 GB, and up to 9 GB while Media compiles.
- **Its own Docker** runs inside, so the shop starts empty there, next to the one you may have outside. The data and the passwords
  stay when you rebuild the container.
- **The dashboard** has a certificate that your browser doesn't know, so it warns you once. Keycloak uses plain HTTP in here for that reason.
- **On a Mac**, **Dev Containers: Clone Repository in Container Volume** is faster than opening a folder of the Mac.
- After a lockfile or a version changed, run `.devcontainer/install.sh`, or rebuild the container.

### Claude Code in the cloud

[`.claude/hooks/session-start.sh`](.claude/hooks/session-start.sh) prepares a cloud session: it starts Docker, and runs the
dev container's [`install.sh`](.devcontainer/install.sh), which installs whatever of the above the image lacks and the packages of every service. It takes under a minute the first time and a few seconds after that. On your own machine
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

## Run

```bash
aspire run
```

This starts PostgreSQL, Redis, Temporal, Keycloak (with the `micro-commerce` realm imported), Azure
Blob Storage as the Azurite emulator (`storage` and `blobs`, for images), Cart, Inventory,
Catalog, Media, Mailpit, the API gateway, the web app, and Checkout, Payment and the notification service with a Dapr sidecar each. The first start compiles Media,
which takes a few minutes; until then only the images are missing. In Development Catalog starts with a few Categories.
Then:

- **Dashboard**: the URL that `aspire run` prints. Every resource should become Running or Healthy.
  **Traces** follow a click from the browser (`web-browser`) through the API gateway (`gateway`) and the services, their database calls and
  the Temporal workflows. Placing an Order and paying for it are two traces: the span `RunWorkflow:SeeThrough` links them, and
  appears once the workflow has ended. **Metrics** has the shop's own figures under `checkout` › `MicroCommerce.Checkout`,
  such as Orders by status, and under `payment` › `MicroCommerce.Payment`, such as failed Payment Attempts.
- **The shop**: <http://localhost:5173>. That is the API gateway, Envoy: it passes each path under `/api` on to the service that answers it,
  and everything else to the web app. Its log in the dashboard has a line per request, such as `GET /api/cart -> cart 200 in 12 ms (via_upstream)`.
  It also refuses a false or expired access token. Each service still checks the token itself and decides who has to sign in.
  One address can search 60 times a minute and one Account can place 10 Orders a minute; after that the gateway answers 429 for a while.
  All of this is in [`src/gateway/envoy.yaml`](src/gateway/envoy.yaml); after changing it, restart the resource `gateway`.
- **Search by meaning**: type "đồ mặc mùa đông" and find a coat. The resource `embeddings` runs the model on your machine. The first
  start downloads its image and the model (278 MB); its log says when it is ready. It takes about 400 MB of memory while someone
  searches and gives it back after five minutes. To do without: `aspire run -- --SearchByMeaning=false`, and remove the
  container `embeddings-…` if there already is one.
  [How it works](specs/038-catalog/spec.md#how-search-by-meaning-works).
- **API reference (Scalar)**: `/scalar/v1` on Cart's and Inventory's addresses, in Development only. The OpenAPI
  document is at `/openapi/v1.json`. Catalog's own is at `<catalog-url>/openapi.json`.
- **Emails**: the `mailpit` resource shows every email the shop sends. None leaves your machine.
- **Temporal UI**: the `ui` endpoint of the `temporal` resource.
- **Dev sign-in**: the seeded Accounts are `buyer` and `admin`, who runs the shop under **Admin**. Their passwords are generated on the
  first run and kept in user secrets. Find them in the dashboard under **Parameters**:
  `dev-buyer-password` and `dev-admin-password`. Once signed in, choose
  **Add a passkey** to sign in with a fingerprint, face or PIN the next time.

Dev runs keep their containers and data volumes between runs. Keycloak imports the realm only when
it doesn't have it yet, so after editing `deploy/k8s/infra/keycloak/realms/micro-commerce-realm.json`,
delete the Keycloak container and its volume. **Coming from when the C# projects were directly in `src`?** Aspire names containers
and volumes after the AppHost's path, so the shop starts empty once. Before you start it, delete the old containers, which still hold
the ports, and the `temporal-data` volume, which would be shared. **Coming from when Cart and Inventory were one
API?** They were in `micro-commerce-db`, as was Notifications. Each has a database of its own now and starts empty, so set the stock of your
Products again. You can drop the old database. **Coming from when the API had the Orders?** They were in its database:
Checkout has a database of its own and starts empty. **Coming from when the API had the Products?** They were in its database: Catalog has a database
of its own and starts empty, with a few Categories. **Coming from when there were Merchants?** Delete them once: the realm now
has the `admin` Account and role. **Coming from when it had a Traffic Overview?** ClickHouse is gone: delete
its container and the `clickhouse-data` volume.

A new Product is a Draft with nothing in stock. An Admin sets its stock under **Admin › Products** and publishes it.

A signed-in Buyer fills a Cart and places an Order, which holds the stock for 15 minutes. A Temporal
workflow, `order-{id}`, then cancels it and releases the stock, unless the Buyer pays first.

**Pay** leads to a simulated payment provider: no real money moves. Its page approves or declines, and can
confirm late or several times, to see what the shop makes of it. Approve after the 15 minutes, or pay
twice, and the money comes back as a Refund, which Admins see under **Admin ›
Refunds**. An Admin marks a Paid Order as Delivered under **Admin › Orders**. The provider's page
exists in development only. Only Inventory, Notifications and the web app run on the local cluster so far: there are no Products there, and nothing can be bought.

These settings change it. The AppHost sets those without a default:

| Service | Setting | Default | Meaning |
|---------|---------|---------|---------|
| Checkout | `PAYMENT_WINDOW` | `900s` | How long an Order can await payment |
| Checkout | `SHIPPING_FEE` | `30000` | The flat Shipping Fee per Order |
| Checkout | `CART_`, `CATALOG_`, `INVENTORY_` and `PAYMENT_`, each with `ADDRESS` and `TOKEN` | | Where the service's gRPC is, and what proves that Checkout calls |
| Catalog | `EMBEDDINGS_URL`, `EMBEDDINGS_MODEL` | | Where the model for search by meaning answers, and its name. Without them, search only looks at words |
| Cart | `Cart:ShippingFee` | `30000` | The Shipping Fee that the Cart shows: the same as Checkout's |
| Cart | `Catalog:` and `Inventory:`, each with `Address` and `Token` | | Where the service's gRPC is, and what proves that Cart calls |
| Cart, Inventory | `Grpc:Port`, `Grpc:Token` | | Where other services call it, and what a caller proves itself with |

The bell tells an Account what happened to its Orders, at once and without a reload. Under **See all and choose
your emails** it turns off the emails that aren't about money.

## On a phone

The web app installs like an app: on a phone it gets an icon on the home screen and opens without the address bar
([how it works](specs/045-phone/spec.md)). On the computer that runs the shop, use the install button in Chrome's address bar.

Browsers only allow this, and signing in, over HTTPS or on `localhost`. So an Android phone gets the shop through its USB cable, as its
own `localhost`, and no port is opened to the network:

1. Start the shop with `ASPIRE_DEVELOPER_CERTIFICATE_DEFAULT_HTTPS_TERMINATION=false aspire run`. Keycloak then uses plain HTTP, because the
   phone doesn't know the certificate of your computer.
2. Turn on **USB debugging** in the phone's developer options, connect it, and run
   `adb reverse tcp:5173 tcp:5173 && adb reverse tcp:8080 tcp:8080` (`brew install android-platform-tools`).
3. Open <http://localhost:5173> in Chrome on the phone, then choose **⋮ › Add to home screen**.

An iPhone can't do this over its cable. It needs the shop on an HTTPS address, which there isn't yet.

## Run on Kubernetes

The shop also runs on a local [kind](https://kind.sigs.k8s.io/) cluster, where Inventory scales from 2 to 6 copies
with load. Its own services are in the namespace `dev`, and what they need, such as PostgreSQL and Keycloak, in `infra`.

Git decides what runs there. [deploy/k8s](deploy/k8s) describes it with [Kustomize](https://kustomize.io/). After a merge
to `master`, the Deliver workflow pushes the images to GHCR.
[Argo CD Image Updater](https://argocd-image-updater.readthedocs.io/) in the cluster commits their tags to that folder, and
[Argo CD](https://argo-cd.readthedocs.io/) deploys it.

It needs Docker, Terraform 1.11 or later and `kubectl`, and the ports `aspire run` uses (5173 and 8080), so stop
that first.

```bash
terraform -chdir=deploy/terraform init
terraform -chdir=deploy/terraform apply                      # the cluster, Argo CD and the shop
terraform -chdir=deploy/terraform output account_passwords   # to sign in
```

Image Updater needs a GitHub token and a signing key:
[set them up once](docs/kubernetes.md#let-new-versions-deploy-themselves). Without a token the
cluster stays on the image tags that are in Git.

Then open <http://localhost:5173>, or Argo CD at <http://localhost:8081>. [The guide](docs/kubernetes.md)
shows how to roll back, how to try work that isn't merged with `aspire deploy`, and how to put load on it, kill copies and
see what survives.
`terraform -chdir=deploy/terraform destroy` removes everything.

A setting, image or Secret added to the AppHost also goes in `deploy/k8s` or `deploy/terraform/secrets.tf`; a test fails
until it does.

Mailpit catches the emails there too: `kubectl -n infra port-forward service/mailpit 8025`, then open <http://localhost:8025>.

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
│   ├── MicroCommerce.AppHost/           # postgres, redis, temporal, keycloak, azurite, embeddings, dapr pubsub, checkout, notifications and payment + sidecars, cart, inventory, catalog, media, mailpit, gateway, web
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
│   └── marketplace/                 # base/ with Inventory, the notification service and the web app; overlays/dev/ for namespace dev
├── terraform/                       # the local cluster (kind), Argo CD and the Secrets
├── web.Dockerfile
└── load.mjs                         # load generator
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
pnpm --dir src/web lint                  # web app: TypeScript, and ESLint with SonarJS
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
| `git commit` | The staged C#, Go, Rust and Python files are formatted. TypeScript has no formatter. |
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
| `src/aspire/MicroCommerce.IntegrationTests` | The whole AppHost (Aspire.Hosting.Testing): every resource healthy, real Keycloak tokens against Cart and Inventory, a restart of Checkout while an Order waits, Payment, Inventory and Checkout killed in the middle of a purchase, which service the API gateway passes each path on to, the Refund of a late payment, and the Notifications and email that follow | A container runtime, Go, Rust, uv, Node.js and the Dapr CLI (`dapr init --slim`) |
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

The [CI workflow](.github/workflows/ci.yml) runs all of these on GitHub for each pull request and each change to `master`:

| Check | Runs |
|-------|------|
| `Build and format` | `dotnet build MicroCommerce.slnx`, then `dotnet format MicroCommerce.slnx --verify-no-changes` |
| `Cart tests`, `Inventory tests`, `Tooling tests`, `Integration tests`, `Browser tests` | The five .NET suites above, each on its own machine. `Browser tests` also lints and runs the ones in TypeScript |
| `Web app` | The web app's `lint`, `build` and tests |
| `Notification service`, `Checkout service`, `Go chassis` | `gofmt`, `go mod tidy`, `go generate`, `golangci-lint` and the Go tests, each on its own machine |
| `Media service` | `cargo fmt`, `clippy` and the Rust tests |
| `Payment service` | Payment's `generate`, `lint` and tests |
| `Catalog service` | Catalog's `generate.sh`, `ruff`, `mypy` and tests |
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
