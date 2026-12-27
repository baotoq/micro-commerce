# Quickstart: Deploy from Git

**Feature**: [spec.md](spec.md) | **Results so far**: [research.md, R7](research.md)

## Prerequisites

Docker, Terraform 1.11 or later and `kubectl`. Stop `aspire run` first: both use ports 5173 and 8080.

**Once per repository**: if the Deliver workflow's check says that an image is private, open the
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

## Scenario 2: Let new versions deploy themselves (US1)

Argo CD Image Updater commits new image tags to `master`, so it needs write access. Once per machine:

1. [Create a fine-grained token](https://github.com/settings/personal-access-tokens/new): **Only select repositories** ›
   `micro-commerce`, and under **Repository permissions** only **Contents: Read and write**. Give it an expiry date.
2. Put it in `deploy/terraform/terraform.tfvars`, which Git ignores, and apply:

   ```hcl
   github_token = "github_pat_..."
   ```

3. `master` only accepts signed commits. Print the public key that Terraform made, and
   [add it to your GitHub account](https://github.com/settings/ssh/new) with the key type **Signing Key**:

   ```bash
   terraform -chdir=deploy/terraform output -raw image_updater_signing_key
   ```

   A cluster created again after `terraform destroy` has a new key.

   For another account than the repository owner's, also set `git_email` to an address of that account.

Then merge a change under `src/`. After the Deliver workflow, Image Updater finds the images within 2 minutes and commits
their tags to `deploy/k8s/marketplace/overlays/dev`. Argo CD deploys the commit within 3 more. If no commit appears:

```bash
kubectl -n argocd logs deployment/argocd-image-updater-controller | grep level=error
```

A change under `deploy/k8s` needs no build; Argo CD deploys it after the merge.

**Roll back**: revert the change on `master`, which builds a new version. Reverting only the commit with the tags doesn't
last, because Image Updater finds the newer image again.

## Scenario 3: Change something by hand (US2)

```bash
kubectl -n dev scale deployment web --replicas=0
kubectl -n dev get deployment web --watch
```

Expected: 2 copies again within seconds.

## Coming from the first version

A cluster made before the namespaces `infra` and `dev` existed moves over with `terraform apply`. The old namespace
`marketplace` is deleted **with its data**: Accounts, Products and Checkouts start empty, and the passwords are new.

The `gitops` branch is no longer used. Delete it once every cluster has been applied again.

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
