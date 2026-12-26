# Implementation Plan: Run the Marketplace on a Cluster

**Branch**: `031-kubernetes-deployment` | **Date**: 2026-12-26 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/031-kubernetes-deployment/spec.md`

## Summary

`aspire deploy` turns the AppHost into a Helm chart and installs it on a local kind cluster. In publish mode the
AppHost adds persistent volumes, probes, a native Dapr sidecar, an autoscaler for the API and two copies of the
web app. Local runs keep the model they had.

## Technical Context

**Language/Version**: C# on .NET 11

**Primary Dependencies**: New: `Aspire.Hosting.Kubernetes` 17.0.2. Tools on the developer's machine: kind,
kubectl and Helm 4.

**Storage**: One persistent volume each for PostgreSQL, Redis, Temporal, Keycloak and Azurite.

**Testing**: Functional tests for several copies starting together and for the published chart. Load and
failure checks are run by hand with the [quickstart](quickstart.md).

**Target Platform**: A local Kubernetes cluster.

**Constraints**: No secrets in the repository; local runs unchanged.

**Scale/Scope**: 2 to 6 API copies, 2 web copies, one copy of everything else.

## Constitution Check

| Principle | Check | Result |
|-----------|-------|--------|
| **I. Ubiquitous Language** | No new domain concept. | Pass |
| **II. Domain-Centred Design** | No domain change. | Pass |
| **III. Test-First, Fast and Isolated** | `ClusterStartupTests` and `KubernetesChartTests` provision their own resources. No automated test starts a cluster. | Pass, see Complexity Tracking |
| **IV. Secure by Default** | Secrets are generated on the first deploy and kept in Kubernetes Secrets. The chart output, which contains them, is git-ignored. Ports are bound to 127.0.0.1. `/health` is reachable through the web app and returns only a status word, as in local runs. | Pass |
| **V. Durable and Idempotent Processes** | A process that waits while every API copy is killed completes once (research R8). | Pass |
| **VI. Observable Behaviour** | The Aspire dashboard runs in the cluster and receives the telemetry. | Pass |
| **VII. Simplicity and Deliberate Dependencies** | One new package, part of the approved Aspire. | Pass |
| **Technology Constraints** | Kubernetes is not in the approved stack. | Amendment 1.4.0 in this change |

## Project Structure

```text
deploy/
├── cluster.sh            # kind cluster, registry, metrics-server; `delete` removes them
├── kind.yaml
└── load.mjs              # load generator that reports failed requests
src/MicroCommerce.AppHost/
├── AppHost.cs            # publish mode uses KubernetesDeployment instead of the Dapr toolkit and Azure Storage
└── KubernetesDeployment.cs
src/MicroCommerce.ApiService/Program.cs              # Database:MigrateOnStartup
src/MicroCommerce.ServiceDefaults/Extensions.cs      # HealthEndpoints:Enabled
src/MicroCommerce.Web/.env.production                # sign-in address in the built bundle
tests/MicroCommerce.FunctionalTests/{ClusterStartup,KubernetesChart}Tests.cs
```

## Complexity Tracking

| Item | Why needed | Simpler alternative rejected because |
|------|-----------|--------------------------------------|
| Load and failure checks are manual | They need a cluster, minutes of load and killed processes | An automated version would be slow and depend on timing; a flaky test is a defect (Principle III) |
