# Scales Notifications by the work that waits for it. What it looks at is in deploy/k8s, and for `aspire deploy` in
# KubernetesDeployment.cs.
resource "helm_release" "keda" {
  name             = "keda"
  namespace        = "keda"
  create_namespace = true
  repository       = "https://kedacore.github.io/charts"
  chart            = "keda"
  version          = "2.21.2"
}
