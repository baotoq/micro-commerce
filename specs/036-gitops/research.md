# Research: Deploy from Git

**Feature**: [spec.md](spec.md) | **Plan**: [plan.md](plan.md)

Checked on 2026-12-27 with Terraform 1.17.3, Argo CD 3.6.7, kind 0.33, Kubernetes 1.37 and Aspire 17.0.2.

## R1. How the cluster is described

**Decision**: Hand-written manifests with Kustomize, one folder per component. `infra` and `marketplace/overlays/dev` are
separate Argo CD applications, so a problem in one doesn't hold up the other. ConfigMaps are generated with a hash in their
name, so changing a setting restarts the pods that read it.

**Rejected**: The Helm chart that Aspire generates, used at first. It puts everything in one namespace and one release,
and only exists as generated output, so it can't be read or changed in the repository.

**Consequence**: The AppHost and `deploy/k8s` can drift apart. `KubernetesChartTests` publishes the chart and fails when a
setting, image or secret of it is missing in `deploy/k8s`. Values aren't compared, because addresses differ.

## R1a. Who records the deployed version

**Decision**: Argo CD Image Updater commits the tags to `deploy/k8s/marketplace/overlays/dev` on `master`, where the
manifests are. The build then needs no write access to the repository, and Git holds one complete description. The commits
don't start the Deliver workflow, because it ignores `deploy/k8s`.

**Signed commits**: A ruleset on `master` requires signatures. Terraform generates a key that can only sign, and its
public half is added to the GitHub account once.

**Rejected**:

- The Deliver workflow writing to a `gitops` branch, used at first: the build could then change what is deployed.
- Image Updater writing to a branch of its own: the manifests there would fall behind `master`.
- An exception for a bot in the ruleset: weaker than signing.

**Later**: A GitHub App instead of the token and the key. GitHub signs its commits, and they show the bot instead of a
person's account. It takes more to set up, and fits a shared cluster.

## R2. Secrets

**Decision**: Terraform generates them and creates the Kubernetes Secrets. `deploy/k8s`
only names them. `KubernetesChartTests` fails when one is missing. A pod can't read a Secret in another namespace, so the
Redis password is in both.

**Rejected for now**: Encrypted secrets in Git, which need a key to manage. They fit a cluster that several people share.

**Known limit**: The passwords, the GitHub token and the signing key are readable in `terraform.tfstate`. It stays on the developer's machine.

## R3. Image versions

Each image is tagged `1.0.<run number>` of the Deliver workflow, because Image Updater picks the highest version; a
commit has no order. The commit is in the image's `org.opencontainers.image.revision` label. A moving tag such as
`latest` would let the cluster change without Git changing. The workflow fails when an image can't be pulled without
signing in.

## R4. x64 and Arm

The .NET SDK builds the API for both. `deploy/web.Dockerfile` builds the web app's static files
on the runner's own architecture, so nothing is emulated.

## R5. The registry address inside the nodes

`localhost:5001` has to mean the registry container on a node too. Instead of a script that writes into each node,
Terraform mounts containerd's `hosts.toml`. A mount path can't contain a colon, so the folder is `localhost_5001_`,
which containerd reads as `localhost:5001`.

## R6. One Terraform root

The Kubernetes and Helm providers read the address of the cluster that the same run creates. HashiCorp advises splitting
that when a cluster can be replaced underneath them. For a throwaway local cluster one `apply` is worth more; to change
the cluster itself, destroy and apply again.

## R7. Results

One machine with 4 cores, with the images from GHCR already on the nodes. Argo CD read a local Git server, which the
workflow's own steps had filled.

| Check | Result |
|-------|--------|
| New cluster | Both applications healthy within a minute; sign-in as `buyer` works |
| Browser telemetry, web app in `dev` to dashboard in `infra` | `POST /otlp/v1/traces` answers 200 |
| Redis scaled to 0 by hand | Back within 6 s |
| New images `1.0.10` in the registry, commits in Git still at `1.0.1` or at a full commit as the tag | Image Updater commits both tags at its next look; Argo CD deploys the commit 2.5 minutes later without a refresh |
| A Git server that, like the ruleset, refuses unsigned commits | Accepts the signed commit. After a refused push, Image Updater tries again 2 minutes later |
| `terraform apply` without a token | Image Updater is removed, the Marketplace keeps running |
| Cluster from the first version of 036, `terraform apply` again | Moves to the two namespaces in about 1.5 minutes. **The data of the old namespace is deleted** |

With the first version of 036, before the namespaces: a second `terraform plan` had no changes, a new image tag rolled out
and its commit reverted brought the previous version back, and `-var gitops=false` removed Argo CD and the Marketplace.

For Image Updater, the images came from the cluster's own registry instead of GHCR.

Without a refresh, Argo CD looks at Git every 2 to 3 minutes.

**Known limit**: As in 031, API copies restart a few times on a first deploy, until PostgreSQL and Temporal are there.
