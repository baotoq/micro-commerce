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

  update_images = var.gitops && nonsensitive(var.github_token != null)

  # Name of the application => the folder in Git that it deploys, the namespace it deploys to, and its project.
  applications = merge(
    {
      infra           = { path = "deploy/k8s/infra", namespace = "infra", project = "marketplace" }
      marketplace-dev = { path = "deploy/k8s/marketplace/overlays/dev", namespace = "dev", project = "marketplace" }
    },
    local.update_images ? {
      image-updates = { path = "deploy/k8s/argocd", namespace = "argocd", project = "image-updates" }
    } : {},
  )
}

# Commits the tags of new images to Git (deploy/k8s/argocd says which images).
resource "helm_release" "image_updater" {
  count = local.update_images ? 1 : 0

  name       = "argocd-image-updater"
  namespace  = "argocd"
  repository = "https://argoproj.github.io/argo-helm"
  chart      = "argocd-image-updater"
  version    = "1.5.4"

  values = [yamlencode({
    config = {
      "git.user" = "argocd-image-updater"
      # GitHub only accepts a signature when the address belongs to the account that has the key.
      "git.email"                 = var.git_email
      "git.commit-signing-method" = "ssh"
      "git.commit-signing-key"    = "/app/ssh-keys/id_rsa" # where the chart mounts the Secret ssh-git-creds
    }
  })]

  # The key is mounted when the pod starts.
  depends_on = [helm_release.argocd, kubernetes_secret_v1.image_updater_signing]
}

resource "kubernetes_secret_v1" "image_updater_git" {
  count = local.update_images ? 1 : 0

  metadata {
    name      = "image-updater-git"
    namespace = helm_release.argocd[0].namespace
  }
  data = {
    username = "x-access-token" # GitHub only looks at the token.
    password = var.github_token
    insecure = "false" # The updater skips the TLS check by default.
  }
}

# master only accepts signed commits.
resource "tls_private_key" "image_updater" {
  count = local.update_images ? 1 : 0

  algorithm = "ED25519"
}

resource "kubernetes_secret_v1" "image_updater_signing" {
  count = local.update_images ? 1 : 0

  metadata {
    name      = "ssh-git-creds"
    namespace = helm_release.argocd[0].namespace
  }
  data = {
    sshPrivateKey = tls_private_key.image_updater[0].private_key_openssh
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
      # Argo CD's own namespace, so only the one type it needs there.
      image-updates = {
        namespace                  = "argocd"
        description                = "May tell Argo CD Image Updater which images to follow, and nothing else."
        sourceRepos                = [var.repo_url]
        destinations               = [{ server = local.in_cluster, namespace = "argocd" }]
        namespaceResourceWhitelist = [{ group = "argocd-image-updater.argoproj.io", kind = "ImageUpdater" }]
      }
    }
    applications = {
      for name, app in local.applications : name => {
        namespace = "argocd"
        project   = app.project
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

  # Argo CD brings the Application type, Image Updater and KEDA their own, and the pods need their Secrets.
  depends_on = [helm_release.argocd, helm_release.image_updater, helm_release.keda, kubernetes_secret_v1.generated]
}
