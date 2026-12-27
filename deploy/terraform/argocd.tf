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

resource "helm_release" "marketplace" {
  count = var.gitops ? 1 : 0

  name       = "marketplace-application"
  namespace  = "argocd"
  repository = "https://argoproj.github.io/argo-helm"
  chart      = "argocd-apps"
  version    = "2.0.10"

  values = [yamlencode({
    projects = {
      marketplace = {
        namespace    = "argocd"
        description  = "May deploy this repository to the Marketplace's namespace, and nothing else."
        sourceRepos  = [var.repo_url]
        destinations = [{ server = local.in_cluster, namespace = local.namespace }]
      }
    }
    applications = {
      marketplace = {
        namespace = "argocd"
        project   = "marketplace"
        source = {
          repoURL        = var.repo_url
          targetRevision = var.revision
          path           = "marketplace"
          helm           = { valueFiles = ["values.yaml", "images.yaml"] }
        }
        destination = { server = local.in_cluster, namespace = local.namespace }
        syncPolicy = {
          # Git wins: what is changed by hand is put back, what is removed from Git is removed here.
          automated   = { prune = true, selfHeal = true }
          syncOptions = ["ServerSideApply=true"]
        }
      }
    }
  })]

  # Argo CD brings the Application type, and the pods need their Secrets.
  depends_on = [helm_release.argocd, kubernetes_secret_v1.marketplace]
}
