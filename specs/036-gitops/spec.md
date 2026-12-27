# Feature Specification: Deploy from Git

**Feature Branch**: `036-gitops`

**Created**: 2026-12-27

**Status**: Draft

**Input**: User description: "I want it to be the GitHub standard, with Argo CD, HCL, Terraform and so on." (translated
from Vietnamese). The user chose a local cluster to start with.

## Overview

Since 031, a developer deploys the Marketplace to a local cluster by running a command, from whatever is on their
machine. Nothing records what runs there, and what is changed by hand stays changed.

With this feature Git decides what runs. A change merged to `master` reaches the cluster without anyone deploying it,
and the cluster itself is described in the repository.

The people who use this feature are the developers of MicroCommerce.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A merged change deploys itself (Priority: P1)

A developer merges a pull request. The cluster runs the new version a few minutes later.

**Independent Test**: Merge a visible change and wait, without touching the cluster.

**Acceptance Scenarios**:

1. **Given** a running cluster, **When** a change to the Marketplace is merged, **Then** it is built, recorded in Git
   and deployed.
2. **Given** a change to documentation only, **When** it is merged, **Then** nothing is deployed.
3. **Given** a deployed version, **When** its change is reverted on `master`, **Then** a version without it is built and
   deployed.

---

### User Story 2 - Git wins over changes by hand (Priority: P1)

**Independent Test**: Scale or delete something in the cluster and watch it come back.

**Acceptance Scenarios**:

1. **Given** a deployed Marketplace, **When** someone changes or deletes a part of it by hand, **Then** it is put back
   as Git describes it.
2. **Given** the API has scaled up with load, **When** the cluster is compared with Git, **Then** the extra copies are
   left alone.

---

### User Story 3 - One command creates the cluster (Priority: P1)

**Independent Test**: On a machine without a cluster, run the documented commands, then sign in.

**Acceptance Scenarios**:

1. **Given** no cluster, **When** the developer applies the definition, **Then** the cluster, the deployment tool and
   the Marketplace start without another manual step.
2. **Given** a cluster, **When** the definition is applied again, **Then** nothing changes, passwords included.
3. **Given** work that isn't merged, **When** the developer wants it on a cluster, **Then** they can still deploy it
   from their machine to a cluster without the deployment tool.

### Edge Cases

- **An image the cluster can't pull**: The new pods don't start, and the old ones keep serving. The workflow fails and names the image.
- **Two merges in quick succession**: They are delivered in order; the last one wins.
- **No GitHub token**: The cluster runs the image tags that are in Git, and doesn't follow new ones.
- **A secret added to the AppHost only**: A test fails, because the cluster wouldn't have it.

## Requirements *(mandatory)*

- **FR-001**: What runs in the cluster MUST be recorded in Git, with the exact version of each image.
- **FR-002**: Infrastructure and the Marketplace's own services MUST be in separate namespaces and files, one folder per
  component. A setting, image or secret that the AppHost has and they lack MUST fail a test.
- **FR-003**: The cluster MUST fetch what it runs, and record new image versions in Git itself. Nothing outside it may
  need access to it, and the build MUST NOT write to the repository.
- **FR-004**: Secrets MUST be generated per cluster, except the GitHub token, and MUST NOT reach Git.
- **FR-005**: The deployment tool MUST be limited to this repository and those namespaces, and in its own
  namespace to the list of images to follow.
- **FR-006**: The images MUST run on x64 and Arm machines.
- **FR-007**: What is specific to a local cluster MUST be kept apart from the rest.
- **FR-008**: `aspire run` MUST behave as before.

## Success Criteria *(mandatory)*

- **SC-001**: A merged change runs in the cluster within 20 minutes, with no manual step.
- **SC-002**: A change by hand is undone within a minute.
- **SC-003**: From no cluster to a working sign-in takes one command after the one-time setup.

## Assumptions

- **Local cluster**: Chosen by the user. A cloud cluster may follow.
- **Environments**: One, `dev`. Infrastructure is shared, so a second environment needs its own databases first.
- **Out of scope**: Tests on pull requests (004), encrypted secrets in Git, a second environment, gradual rollouts.
