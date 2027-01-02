# Run on Kubernetes

The shop on a local [kind](https://kind.sigs.k8s.io/) cluster: all of it, except that search only looks at words, because the cluster doesn't run the model for
[search by meaning](../specs/038-catalog/spec.md#how-search-by-meaning-works). What is deployed is in [deploy/k8s](../deploy/k8s).

## Prerequisites

Docker with 8 GB of memory or more, [OpenTofu](https://opentofu.org/docs/intro/install/) 1.11 or later (`brew install opentofu`) and `kubectl`. Stop `aspire run` first: both use ports 5173 and 8080.

**Once per repository**: if the Deliver workflow's check says that an image is private, open the
package on GitHub, choose **Package settings › Change visibility › Public**, and run the workflow again.

## Create everything

```bash
cd deploy/terraform
tofu init
tofu apply
tofu output account_passwords      # buyer and admin
```

Open the shop at <http://localhost:5173> and Argo CD at <http://localhost:8081>. Sign in to Argo CD as `admin`; the
`argocd_password_command` output prints the password.

To buy something, sign in as `admin`, and under **Admin › Products** add a Product, set its stock and publish it. Then buy it as `buyer`.

**Coming from a cluster without Catalog?** PostgreSQL makes the services' databases and logins only when its volume is empty, so create the
cluster again: `tofu destroy`, then `tofu apply`.

**Coming from Terraform?** Remove the old cluster with `terraform destroy` before you pull this change. Then run `tofu init` and `tofu apply`. The
files are the same, and stay in `deploy/terraform`, where your `terraform.tfvars` is.

## Let new versions deploy themselves

Argo CD Image Updater commits new image tags to `master`, so it needs write access. Once per machine:

1. [Create a fine-grained token](https://github.com/settings/personal-access-tokens/new): **Only select repositories** ›
   `micro-commerce`, and under **Repository permissions** only **Contents: Read and write**. Give it an expiry date.
2. Put it in `deploy/terraform/terraform.tfvars`, which Git ignores, and apply:

   ```hcl
   github_token = "github_pat_..."
   ```

3. `master` only accepts signed commits. Print the public key that OpenTofu made, and
   [add it to your GitHub account](https://github.com/settings/ssh/new) with the key type **Signing Key**:

   ```bash
   tofu -chdir=deploy/terraform output -raw image_updater_signing_key
   ```

   A cluster created again after `tofu destroy` has a new key.

   For another account than the repository owner's, also set `git_email` to an address of that account.

Then merge a change under `src/`. After the Deliver workflow, Image Updater finds the images within 2 minutes and commits
their tags to `deploy/k8s/marketplace/overlays/dev`. Argo CD deploys the commit within 3 more. If no commit appears:

```bash
kubectl -n argocd logs deployment/argocd-image-updater-controller | grep level=error
```

A change under `deploy/k8s` needs no build; Argo CD deploys it after the merge.

**Roll back**: revert the change on `master`, which builds a new version. Reverting only the commit with the tags doesn't
last, because Image Updater finds the newer image again.

## Change something by hand

```bash
kubectl -n dev scale deployment web --replicas=0
kubectl -n dev get deployment web --watch
```

Expected: 2 copies again within seconds.

## See it scale

```bash
kubectl -n dev get hpa inventory --watch                 # in one terminal
node deploy/load.mjs --rps 0 --seconds 75          # in another
```

Expected: the replicas rise from 2 towards 6, no request fails, and they are back at 2 within a few minutes.

Inventory scales by its use of the CPU. Notifications scales by the work that waits for it in Temporal, with [KEDA](https://keda.sh):

```bash
kubectl -n dev get hpa keda-hpa-notifications --watch    # in one terminal
kubectl -n dev port-forward deployment/checkout 3500     # in another
node deploy/events.mjs                             # in a third
```

Expected: the replicas rise from 2 to 4, and are back at 2 some minutes after the work is done. It isn't done sooner for it: all copies wait
for the same Temporal, which is its development server here. So this shows how KEDA works, and that more copies only help where the
copies are the slowest part.

## Kill copies

Start `node deploy/load.mjs`, which sends 100 requests per second for a minute, and in another terminal run
one of these. Read the load generator's summary afterwards.

```bash
# Stop one copy of Inventory normally. Expected: 0 failed.
kubectl -n dev delete $(kubectl -n dev get pods -l app.kubernetes.io/name=inventory -o name | head -1)

# Kill every copy of it at once. Expected: an outage of around 10 seconds.
kubectl -n dev delete pods -l app.kubernetes.io/name=inventory --grace-period=0 --force

# Kill the database. Expected: failed requests until it is back, with the data intact.
kubectl -n infra delete pod postgres-0
```

## Work that isn't merged

Use a cluster without Argo CD, and deploy from your machine. This needs Helm 4 and the Aspire CLI:

```bash
tofu -chdir=deploy/terraform apply -var gitops=false
aspire deploy                           # everything in one namespace, marketplace
```

A notifications pod may restart once while Temporal starts. The passwords are generated for this cluster:

```bash
kubectl -n marketplace get secret keycloak-secrets -o go-template='{{range $k, $v := .data}}{{$k}}: {{$v | base64decode}}{{"\n"}}{{end}}'
```

Switching an existing cluster either way removes the shop and its data.

## Remove everything

```bash
tofu -chdir=deploy/terraform destroy
```
