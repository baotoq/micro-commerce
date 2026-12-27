# Quickstart: Run the Marketplace on a Cluster

**Feature**: [spec.md](spec.md) | **Results so far**: [research.md, R8](research.md)

**Since 036**, Terraform creates the cluster and Argo CD deploys to it: see [its quickstart](../036-gitops/quickstart.md).
Scenarios 2 and 3 work on both; there, the API is `deployment/api` in namespace `dev` with label `app.kubernetes.io/name=api`,
and the database `postgres-0` in `infra`. Scenario 1 is for deploying from your machine.

## Prerequisites

The README's, plus `kubectl`, Terraform and Helm 4. Stop `aspire run` first: both use ports 5173 and 8080.

## Scenario 1: Deploy (US1)

```bash
terraform -chdir=deploy/terraform init
terraform -chdir=deploy/terraform apply -var gitops=false
aspire deploy
kubectl config set-context --current --namespace marketplace
kubectl get pods --watch
```

Expected: every pod becomes ready. An API pod may restart once while Temporal starts.

Sign in at <http://localhost:5173>. The passwords are generated for this cluster:

```bash
kubectl get secret keycloak-secrets -o go-template='{{range $k, $v := .data}}{{$k}}: {{$v | base64decode}}{{"\n"}}{{end}}'
```

The Aspire dashboard: `kubectl port-forward service/k8s-dashboard-service 18888`, then
<http://localhost:18888>. Its sign-in link is in `kubectl logs deployment/k8s-dashboard-deployment`.

## Scenario 2: Scale (US2)

```bash
kubectl get hpa apiservice --watch                 # in one terminal
node deploy/load.mjs --rps 0 --seconds 75          # in another
```

Expected: the replicas rise from 2 towards 6, no request fails, and they are back at 2 within a few minutes.

## Scenario 3: Kill copies (US3)

Start `node deploy/load.mjs`, which sends 100 requests per second for a minute, and in another terminal run
one of these. Read the load generator's summary afterwards.

```bash
# Stop one API copy normally. Expected: 0 failed.
kubectl delete $(kubectl get pods -l app.kubernetes.io/component=apiservice -o name | head -1)

# Kill every API copy at once. Expected: an outage of around 10 seconds.
kubectl delete pods -l app.kubernetes.io/component=apiservice --grace-period=0 --force

# Kill the database. Expected: failed requests until it is back, with the data intact.
kubectl delete pod postgres-statefulset-0
```

To check a durable process, sign in as `operator`, start one with `POST /api/diagnostics/sample-processes`
and `{"delaySeconds": 30}`, kill every API copy, and read it back. `completedAt` and
`completionEventReceivedAt` are both set.

## Remove everything

```bash
terraform -chdir=deploy/terraform destroy
```
