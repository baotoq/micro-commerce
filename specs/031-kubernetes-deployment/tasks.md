# Tasks: Run the Marketplace on a Cluster

**Input**: [spec.md](spec.md), [plan.md](plan.md), [research.md](research.md)

- [x] T001 Amend the constitution (1.5.0) and add `Aspire.Hosting.Kubernetes`
- [x] T002 [US1] Cluster script and kind configuration in `deploy/`
- [x] T003 [US1] Publish-mode model in `KubernetesDeployment.cs`: volumes, probes, Dapr sidecar, sign-in addresses
- [x] T004 [US1] `Database:MigrateOnStartup` and `HealthEndpoints:Enabled`
- [x] T005 [US1] Static web app with the API proxy and client-side routes
- [x] T006 [US2] Autoscaler, and `ClusterStartupTests` for copies starting together
- [x] T007 [US3] Draining, spreading and disruption budgets for the API and the web app
- [x] T008 `KubernetesChartTests` for the published chart
- [x] T009 Load generator, and the load and failure runs recorded in research R8
- [x] T010 README and quickstart
