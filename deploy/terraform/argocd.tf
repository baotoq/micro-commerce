resource "helm_release" "argocd" {
  count = var.gitops ? 1 : 0

  name             = "argocd"
  namespace        = "argocd"
  create_namespace = true
  repository       = "https://argoproj.github.io/argo-helm"
  chart            = "argo-cd"
  version          = "10.20.14"
  timeout          = 600

  values = [yamlencode({
    configs = {
      # The port is bound to 127.0.0.1 (kind.tf), so the UI needs no certificate.
      params = { "server.insecure" = true }
    }
    server = {
      service = { type = "NodePort", nodePortHttp = local.ports.argocd.node }
    }
    # Not needed for one repository and one local admin.
    applicationSet = { replicas = 0 }
    dex            = { enabled = false }
    notifications  = { enabled = false }
  })]
}

locals {
  in_cluster = "https://kubernetes.default.svc"

  # Name of the application => the folder in Git that it deploys, and the namespace it deploys to.
  applications = {
    infra           = { path = "infra", namespace = "infra" }
    marketplace-dev = { path = "marketplace/overlays/dev", namespace = "dev" }
  }
}

resource "helm_release" "applications" {
  count = var.gitops ? 1 : 0

  name       = "applications"
  namespace  = "argocd"
  repository = "https://argoproj.github.io/argo-helm"
  chart      = "argocd-apps"
  version    = "2.0.10"

  values = [yamlencode({
    projects = {
      marketplace = {
        namespace    = "argocd"
        description  = "May deploy this repository to the namespaces below, and nothing else."
        sourceRepos  = [var.repo_url]
        destinations = [for name in local.namespaces : { server = local.in_cluster, namespace = name }]
      }
    }
    applications = {
      for name, app in local.applications : name => {
        namespace = "argocd"
        project   = "marketplace"
        source = {
          repoURL        = var.repo_url
          targetRevision = var.revision
          path           = app.path
        }
        destination = { server = local.in_cluster, namespace = app.namespace }
        syncPolicy = {
          # Git wins: what is changed by hand is put back, what is removed from Git is removed here.
          automated   = { prune = true, selfHeal = true }
          syncOptions = ["ServerSideApply=true", "PruneLast=true"]
          retry       = { limit = 10, backoff = { duration = "5s", factor = 2, maxDuration = "1m" } }
        }
      }
    }
  })]

  # Argo CD brings the Application type, and the pods need their Secrets.
  depends_on = [helm_release.argocd, kubernetes_secret_v1.generated]
}
