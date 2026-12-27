# The Secrets that the pods read. They are generated here and never reach Git: deploy/k8s only names them.
# KubernetesChartTests checks that every Secret and key it needs is here.

locals {
  password = { for name, p in random_password.generated : name => p.result }

  # Namespace => Secret => key => value.
  secrets = {
    infra = {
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
    }
    dev = {
      api-secrets = {
        APP_API_TOKEN                        = local.password.dapr
        ConnectionStrings__micro_commerce_db = "Host=postgres.infra;Port=5432;Username=postgres;Password=${local.password.postgres};Database=micro-commerce-db"
        ConnectionStrings__blobs             = "DefaultEndpointsProtocol=http;AccountName=marketplace;AccountKey=${local.password.storage};BlobEndpoint=http://storage.infra:10000/marketplace;"
        Payments__ConfirmationKey            = local.password.payment
      }
      notifications-secrets = {
        APP_API_TOKEN          = local.password.dapr
        DATABASE_URL           = "postgresql://postgres:${local.password.postgres}@postgres.infra:5432/micro-commerce-db"
        KEYCLOAK_CLIENT_SECRET = local.password.notifications
      }
      dapr-secrets = {
        REDIS_PASSWORD = local.password.redis
      }
    }
  }

  namespaces = keys(local.secrets)

  secrets_by_path = merge([
    for namespace, secrets in local.secrets : {
      for name, data in secrets : "${namespace}/${name}" => { namespace = namespace, name = name, data = data }
    }
  ]...)
}

resource "random_password" "generated" {
  for_each = toset(["postgres", "redis", "storage", "keycloak", "buyer", "operator", "merchant", "dapr", "payment", "notifications"])

  # 64 letters and digits are also valid base64, which the storage account key must be.
  length  = each.key == "storage" ? 64 : 24
  special = false
}

resource "kubernetes_namespace_v1" "generated" {
  for_each = var.gitops ? toset(local.namespaces) : []

  metadata {
    name = each.key
  }
}

resource "kubernetes_secret_v1" "generated" {
  for_each = var.gitops ? local.secrets_by_path : {}

  metadata {
    name      = each.value.name
    namespace = kubernetes_namespace_v1.generated[each.value.namespace].metadata[0].name
  }
  data = each.value.data
}
