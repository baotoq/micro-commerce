# Research: Run the Marketplace on a Cluster

**Feature**: [spec.md](spec.md) | **Plan**: [plan.md](plan.md)

Checked on 2026-12-26 with Aspire 17.0.2, Helm 4.3.3, kind 0.33 and Kubernetes 1.37.

## R1. Deployment tool

**Decision**: `Aspire.Hosting.Kubernetes` with `aspire deploy`. It generates a Helm chart from the AppHost,
builds and pushes the images, and runs `helm upgrade --install`.

**Rejected**: hand-written manifests or a hand-written chart, which would be a second definition of the
Marketplace to keep in step (FR-002).

## R2. Local cluster

**Decision**: kind with three nodes, so copies land on different nodes, plus a registry container on
`localhost:5001`, which Aspire pushes to. Fixed node ports map to 5173 and 8080, so the Keycloak
realm's redirect addresses work unchanged.

**Rejected**: `kubectl port-forward`, which stays tied to one pod and dies with it, so it hides what the test
is meant to show.

## R3. Dapr

**Decision**: `daprd` as a native sidecar (an init container with `restartPolicy: Always`) and a ConfigMap
with the pub/sub component. The community toolkit's sidecar support works only for local runs, and fails a
publish when the Dapr CLI is missing, so publish mode doesn't use it.

**Rejected**: the Dapr control plane with injector annotations. Only pub/sub is used, which needs none
of the control plane.

## R4. What Aspire doesn't generate correctly

| Gap | What the AppHost does |
|-----|-----------------------|
| Volumes become `emptyDir`, so data is lost with the pod | `AddPersistentVolume` for each |
| Health checks don't become probes | Sets the probes |
| Bind mounts fail the publish | The realm file becomes a ConfigMap |
| Azure Storage would provision a real account | Azurite runs as an ordinary container |
| The typed `HorizontalPodAutoscaler` contains `metadata` inside `scaleTargetRef`, which the API server rejects; there is no `PodDisruptionBudget` type | A small `Manifest` class |
| A typed `preStop` contains empty handlers next to `sleep` | Clears them |
| The static site's proxy returns 404 for client-side routes such as `/products/{id}` | A fallback route that serves `index.html` |

## R5. Several copies and the schema

Every copy migrates on start. EF Core locks the migrations. Two copies can still both find no
Categories and seed them. The unique index on Category names makes the second one fail, and the
migrator's retry then finds the tree. `ClusterStartupTests` starts three copies on an empty database.

## R6. Environment

The API runs in Production, with migrations, health endpoints and plain-HTTP token metadata each turned on by
a named setting. Running it in Development would also have published the OpenAPI document.

The web bundle's sign-in address is fixed when it is built, so `.env.production` holds the local
cluster's address. A cluster with another address needs a build with another value.

## R7. Sign-in addresses

The browser reaches Keycloak on `localhost:8080`, the API on `keycloak-service:8080`. `KC_HOSTNAME` fixes the
issuer to the browser's address, and `KC_HOSTNAME_BACKCHANNEL_DYNAMIC` lets the API fetch the keys from the
cluster address, so tokens validate on both sides.

## R8. Results

Load: 100 requests per second to the Product list through the web app, one minute or less per row. One
machine with 4 cores ran the cluster and the load.

| What was killed | Failed requests | Recovery |
|-----------------|-----------------|----------|
| One API copy, stopped normally | 0 of 3,000 | replacement ready in 5 s |
| One API copy, `kill -9` | 3 of 6,000 (0.05%) | ready in 4 s |
| One web copy, stopped normally | 0 of 3,500 | ready in 2 s |
| One web copy, `kill -9` | 0 of 6,000 | ready in 2 s |
| PostgreSQL | 311 of 5,000 (6%), over 6 s of requests | ready in 8 s, data intact |
| Keycloak and Azurite together | 0 of 4,000 | sign-in and images work again |

- **Every API copy, while a durable process waited**: the API answered again after 11 s, and the process
  completed on time and once. The completion event also arrived.
- **Temporal and Redis, while a durable process waited**: the same, with no effect on browsing.
- **Autoscaling**: 64 connections with no rate limit took the API from 2 to 6 copies in under a minute,
  with 0 of 49,949 requests failed. It was back at 2 less than two minutes after the load stopped.

**Known limit**: an API copy that starts while Temporal is unreachable exits, and Kubernetes restarts it
until Temporal is there. That causes one restart on a first deploy. Copies that are already running are not
affected by a Temporal outage.
