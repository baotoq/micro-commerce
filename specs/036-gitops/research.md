# Research: Deploy from Git

**Feature**: [spec.md](spec.md) | **Plan**: [plan.md](plan.md)

Checked on 2026-12-27 with Terraform 1.17.3, Argo CD 3.6.7, kind 0.33, Kubernetes 1.37 and Aspire 17.0.2.

## R1. Where the generated chart lives

**Decision**: A `gitops` branch that only the Deliver workflow writes to. Argo CD can't run the AppHost, so the chart
has to be generated before it reaches Git.

**Rejected**: Committing the chart to `master`. A bot would push to `master` after every merge, every pull request that
touches the AppHost would carry generated files, and the two could disagree.

## R2. Secrets

**Decision**: Terraform generates them and creates the Kubernetes Secrets. The chart is rendered without its own, whose
empty values would overwrite them. `KubernetesChartTests` fails when names or keys differ.

**Rejected for now**: Encrypted secrets in Git, which need a key to manage. They fit a cluster that several people share.

**Known limit**: The passwords are readable in `terraform.tfstate`. It stays on the developer's machine.

## R3. Image versions

Each image is tagged with the full commit. A moving tag such as `latest` would let the cluster change without Git
changing. The workflow checks that the images can be pulled without signing in before it touches the `gitops` branch.

## R4. x64 and Arm

The .NET SDK builds the API for both. Aspire's generated Dockerfile builds the web app's static files; the workflow
runs that stage on the runner's own architecture, so nothing is emulated.

## R5. The registry address inside the nodes

`localhost:5001` has to mean the registry container on a node too. Instead of a script that writes into each node,
Terraform mounts containerd's `hosts.toml`. A mount path can't contain a colon, so the folder is `localhost_5001_`,
which containerd reads as `localhost:5001`.

## R6. One Terraform root

The Kubernetes and Helm providers read the address of the cluster that the same run creates. HashiCorp advises splitting
that when a cluster can be replaced underneath them. For a throwaway local cluster one `apply` is worth more; to change
the cluster itself, destroy and apply again.

## R7. Results

One machine with 4 cores. Argo CD read a local Git server, and the images came from the local registry, because GHCR and
the `gitops` branch are filled only after the merge.

| Check | Result |
|-------|--------|
| `terraform apply`, then sign-in as `buyer` | Works; 42 s from Argo CD's first sync to healthy, images already on the nodes |
| `terraform plan` afterwards | No changes |
| Web app scaled to 0 by hand | Back at 2 after 2 s |
| Web app's Service deleted by hand | Back after 2 s |
| New image tag pushed, refresh requested | Rolled out, the new Deployment was in place after 3 s |
| That commit reverted, refresh requested | Previous version back, after 3 s |
| `terraform apply -var gitops=false` | Argo CD, the Secrets and the Marketplace are removed; the cluster and registry stay |

Without a refresh, Argo CD looks at Git every 2 to 3 minutes.

**Known limit**: As in 031, API copies restart a few times on a first deploy, until PostgreSQL and Temporal are there.
