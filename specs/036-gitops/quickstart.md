# Quickstart: Deploy from Git

**Feature**: [spec.md](spec.md) | **Results so far**: [research.md, R7](research.md)

## Prerequisites

Docker, Terraform 1.11 or later and `kubectl`. Stop `aspire run` first: both use ports 5173 and 8080.

**Once per repository**: the Deliver workflow has run on `master`. If its check says that an image is private, open the
package on GitHub, choose **Package settings › Change visibility › Public**, and run the workflow again.

## Scenario 1: Create everything (US3)

```bash
cd deploy/terraform
terraform init
terraform apply
terraform output account_passwords      # buyer, merchant and operator
```

Open the Marketplace at <http://localhost:5173> and Argo CD at <http://localhost:8081>. Sign in to Argo CD as `admin`; the
`argocd_password_command` output prints the password.

## Scenario 2: Deploy and roll back (US1)

Merge a change under `src/` or `deploy/k8s/`. When the Deliver workflow is done, Argo CD deploys it within 3 minutes. **Refresh** in its UI
does it at once.

```bash
git fetch origin gitops && git switch gitops && git pull
git revert HEAD && git push             # back to the previous version
```

The next merge deploys `master` again, so revert the change there as well.

## Scenario 3: Change something by hand (US2)

```bash
kubectl -n dev scale deployment web --replicas=0
kubectl -n dev get deployment web --watch
```

Expected: 2 copies again within seconds.

## Coming from the first version

A cluster made before the namespaces `infra` and `dev` existed moves over with `terraform apply`. The old namespace
`marketplace` is deleted **with its data**: Accounts, Products and Checkouts start empty, and the passwords are new.

## Work that isn't merged

Use a cluster without Argo CD, and deploy from your machine. This needs Helm 4 and the Aspire CLI:

```bash
terraform -chdir=deploy/terraform apply -var gitops=false
aspire deploy                           # everything in one namespace, marketplace
```

Switching an existing cluster either way removes the Marketplace and its data.

## Remove everything

```bash
terraform -chdir=deploy/terraform destroy
```
