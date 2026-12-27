# Tasks: Deploy from Git

**Input**: [spec.md](spec.md), [plan.md](plan.md), [research.md](research.md)

- [x] T001 Amend the constitution (1.11.0)
- [x] T002 [US3] Terraform for the cluster, registry, metrics-server, Secrets and Argo CD; remove `cluster.sh`
- [x] T003 [US1] The chart from the AppHost on the `gitops` branch (replaced by T008)
- [x] T004 [US1] Deliver workflow
- [x] T005 [US2] Checks on a kind cluster, recorded in research R7
- [x] T006 README and quickstart
- [x] T007 [US1] After the merge: the first run of the Deliver workflow, and a deploy from GHCR
- [x] T008 Namespaces `infra` and `dev` with Kustomize, and tests that compare them with the AppHost
- [x] T009 [US1] Argo CD Image Updater commits the image tags; the workflow only builds, and the `gitops` branch is retired
- [ ] T010 [US1] After the merge: the first tag commit on GitHub, signed and deployed
