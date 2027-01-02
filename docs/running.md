# Run the shop

What it is and how it fits together is in [the README](../README.md); how to change it is in [Development](development.md).

## Prerequisites

Either open the [dev container](#dev-container), which has everything below, or install it yourself:

| Tool | Version | Check |
|------|---------|-------|
| .NET SDK | 11.0.101 (pinned in `global.json`) | `dotnet --version` |
| Aspire CLI | 17.0 | `aspire --version` |
| Node.js and pnpm | Node 26 or later, pnpm 10.30.1 (pinned in each `package.json`) | `node -v && pnpm -v` |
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

[`.devcontainer`](../.devcontainer/devcontainer.json) describes a container with every tool above, for Intel and Arm. You only need Docker, and VS Code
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
  All of this is in [`src/gateway/envoy.yaml`](../src/gateway/envoy.yaml); after changing it, restart the resource `gateway`.
- **Search by meaning**: type "đồ mặc mùa đông" and find a coat. The resource `embeddings` runs the model on your machine. The first
  start downloads its image and the model (278 MB); its log says when it is ready. It takes about 400 MB of memory while someone
  searches and gives it back after five minutes. To do without: `aspire run -- --SearchByMeaning=false`, and remove the
  container `embeddings-…` if there already is one.
  [How it works](../specs/038-catalog/spec.md#how-search-by-meaning-works).
- **Feature flags**: a flag turns a part of the shop on or off while it runs. [`src/flags/flags.json`](../src/flags/flags.json) has the
  only one so far, `search-by-meaning`. [Try it](#turn-a-feature-flag).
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
delete the Keycloak container and its volume.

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
| Catalog | `FLAGS_ADDRESS` | | Where flagd gives out the feature flags, as `host:port`. Without it, every flag is on |
| Cart | `Cart:ShippingFee` | `30000` | The Shipping Fee that the Cart shows: the same as Checkout's |
| Cart | `Catalog:` and `Inventory:`, each with `Address` and `Token` | | Where the service's gRPC is, and what proves that Cart calls |
| Cart, Inventory | `Grpc:Port`, `Grpc:Token` | | Where other services call it, and what a caller proves itself with |

The bell tells an Account what happened to its Orders, at once and without a reload. Under **See all and choose
your emails** it turns off the emails that aren't about money.

## Turn a feature flag

1. Search for "đồ mặc mùa đông" and find a coat by its meaning. It needs a Published Product such as "Wool overcoat".
2. In [`src/flags/flags.json`](../src/flags/flags.json), change the two numbers to `["on", 0]` and `["off", 100]`, and save. Don't restart anything.
3. Search again after two seconds. The coat is gone: search only looks at words now.
4. Try `["on", 10]` and `["off", 90]`. About one browser in ten finds the coat, and always the same ones. A private window counts as
   another browser. If you raise the number, those who had it keep it.

The resource `flags` is [flagd](https://flagd.dev). It looks at the file every second and sends it to Catalog. If the file has a mistake, its log says so
and the last good flags stay. In a trace, the event `feature_flag.evaluation` on Catalog's span says what the flag was for that search.
Change the numbers and nothing else to turn a flag off: `"state": "DISABLED"` means that there is no such flag, and then Catalog leaves the feature on.

## After an update

Your local data comes from an older version when you pulled one of these changes:

- **Coming from when the C# projects were directly in `src`?** Aspire names containers and volumes after the AppHost's path, so the shop starts empty once. Before you start it, delete the old containers, which still hold the ports, and the `temporal-data` volume, which would be shared.
- **Coming from when Cart and Inventory were one API?** They were in `micro-commerce-db`, as was Notifications. Each has a database of its own now and starts empty, so set the stock of your Products again. You can drop the old database.
- **Coming from when the API had the Orders?** They were in its database: Checkout has a database of its own and starts empty.
- **Coming from when the API had the Products?** They were in its database: Catalog has a database of its own and starts empty, with a few Categories.
- **Coming from when there were Merchants?** Delete them once: the realm now has the `admin` Account and role.
- **Coming from when it had a Traffic Overview?** ClickHouse is gone: delete its container and the `clickhouse-data` volume.

## On a phone

The web app installs like an app: on a phone it gets an icon on the home screen and opens without the address bar
([how it works](../specs/045-phone/spec.md)). On the computer that runs the shop, use the install button in Chrome's address bar.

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

Git decides what runs there. [deploy/k8s](../deploy/k8s) describes it with [Kustomize](https://kustomize.io/). After a merge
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
[set them up once](kubernetes.md#let-new-versions-deploy-themselves). Without a token the
cluster stays on the image tags that are in Git.

Then open <http://localhost:5173>, or Argo CD at <http://localhost:8081>. [The guide](kubernetes.md)
shows how to roll back, how to try work that isn't merged with `aspire deploy`, and how to put load on it, kill copies and
see what survives.
`terraform -chdir=deploy/terraform destroy` removes everything.

A setting, image or Secret added to the AppHost also goes in `deploy/k8s` or `deploy/terraform/secrets.tf`; a test fails
until it does.

Mailpit catches the emails there too: `kubectl -n infra port-forward service/mailpit 8025`, then open <http://localhost:8025>.
