# The Secrets that the Marketplace's pods read. They are generated here and never reach Git; the chart that
# Argo CD deploys leaves them out. Names and keys must match the chart: KubernetesChartTests checks that.

locals {
  namespace  = "marketplace"
  in_cluster = "https://kubernetes.default.svc"

  password = { for name, p in random_password.marketplace : name => p.result }

  secrets = {
    postgres-secrets = {
      POSTGRES_PASSWORD = local.password.postgres
    }
    redis-secrets = {
      REDIS_PASSWORD = local.password.redis
    }
    storage-secrets = {
      AZURITE_ACCOUNTS = "marketplace:${local.password.storage}"
    }
    keycloak-secrets = {
      KC_BOOTSTRAP_ADMIN_PASSWORD    = local.password.keycloak
      MC_BUYER_PASSWORD              = local.password.buyer
      MC_OPERATOR_PASSWORD           = local.password.operator
      MC_MERCHANT_PASSWORD           = local.password.merchant
      MC_NOTIFICATIONS_CLIENT_SECRET = local.password.notifications
    }
    apiservice-secrets = {
      APP_API_TOKEN                        = local.password.dapr
      ConnectionStrings__micro_commerce_db = "Host=postgres-service;Port=5432;Username=postgres;Password=${local.password.postgres};Database=micro-commerce-db"
      MICRO_COMMERCE_DB_PASSWORD           = local.password.postgres
      MICRO_COMMERCE_DB_URI                = "postgresql://postgres:${local.password.postgres}@postgres-service:5432/micro-commerce-db"
      ConnectionStrings__blobs             = "DefaultEndpointsProtocol=http;AccountName=marketplace;AccountKey=${local.password.storage};BlobEndpoint=http://storage-service:10000/marketplace;"
      Payments__ConfirmationKey            = local.password.payment
    }
  }
}

resource "random_password" "marketplace" {
  for_each = toset(["postgres", "redis", "storage", "keycloak", "buyer", "operator", "merchant", "dapr", "payment", "notifications"])

  # 64 letters and digits are also valid base64, which the storage account key must be.
  length  = each.key == "storage" ? 64 : 24
  special = false
}

resource "kubernetes_namespace_v1" "marketplace" {
  count = var.gitops ? 1 : 0

  metadata {
    name = local.namespace
  }
}

resource "kubernetes_secret_v1" "marketplace" {
  for_each = var.gitops ? local.secrets : {}

  metadata {
    name      = each.key
    namespace = kubernetes_namespace_v1.marketplace[0].metadata[0].name
  }
  data = each.value
}
