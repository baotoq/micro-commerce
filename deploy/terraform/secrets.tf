# The Secrets that the pods read. They are generated here and never reach Git: deploy/k8s only names them.
# KubernetesChartTests checks that every Secret and key it needs is here.

locals {
  password = { for name, p in random_password.generated : name => p.result }

  # Each has a database and a login of its own. deploy/k8s/infra/postgres/databases.sh makes them from the passwords.
  database_owners = ["cart", "catalog", "checkout", "inventory", "notifications", "payment"]
  database_uri    = { for name in local.database_owners : name => "postgresql://${name}:${local.password["${name}-db"]}@postgres.infra:5432/${name}-db" }
  connection_string = {
    for name in local.database_owners : name => "Host=postgres.infra;Port=5432;Username=${name};Password=${local.password["${name}-db"]};Database=${name}-db"
  }

  # Namespace => Secret => key => value.
  secrets = {
    infra = {
      postgres-secrets = {
        POSTGRES_PASSWORD         = local.password.postgres
        CART_DB_PASSWORD          = local.password.cart-db
        CATALOG_DB_PASSWORD       = local.password.catalog-db
        CHECKOUT_DB_PASSWORD      = local.password.checkout-db
        INVENTORY_DB_PASSWORD     = local.password.inventory-db
        NOTIFICATIONS_DB_PASSWORD = local.password.notifications-db
        PAYMENT_DB_PASSWORD       = local.password.payment-db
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
        MC_ADMIN_PASSWORD              = local.password.admin
        MC_NOTIFICATIONS_CLIENT_SECRET = local.password.notifications
      }
    }
    dev = {
      cart-secrets = {
        ConnectionStrings__database = local.connection_string.cart
        Grpc__Token                 = local.password.cart-grpc
        Catalog__Token              = local.password.catalog-grpc
        Inventory__Token            = local.password.inventory-grpc
      }
      catalog-secrets = {
        DATABASE_URL = local.database_uri.catalog
        GRPC_TOKEN   = local.password.catalog-grpc
      }
      checkout-secrets = {
        APP_API_TOKEN   = local.password.dapr
        DATABASE_URL    = local.database_uri.checkout
        CART_TOKEN      = local.password.cart-grpc
        CATALOG_TOKEN   = local.password.catalog-grpc
        INVENTORY_TOKEN = local.password.inventory-grpc
        PAYMENT_TOKEN   = local.password.payment-grpc
      }
      inventory-secrets = {
        ConnectionStrings__database = local.connection_string.inventory
        Grpc__Token                 = local.password.inventory-grpc
      }
      media-secrets = {
        STORAGE_CONNECTION_STRING = "DefaultEndpointsProtocol=http;AccountName=marketplace;AccountKey=${local.password.storage};BlobEndpoint=http://storage.infra:10000/marketplace;"
      }
      notifications-secrets = {
        APP_API_TOKEN          = local.password.dapr
        DATABASE_URL           = local.database_uri.notifications
        KEYCLOAK_CLIENT_SECRET = local.password.notifications
      }
      payment-secrets = {
        DATABASE_URL     = local.database_uri.payment
        GRPC_TOKEN       = local.password.payment-grpc
        CONFIRMATION_KEY = local.password.payment-confirmation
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
  for_each = toset(concat(
    ["postgres", "redis", "storage", "keycloak", "buyer", "admin", "dapr", "notifications", "payment-confirmation"],
    [for name in local.database_owners : "${name}-db"],
    # What a service shows to another one to prove that it belongs to the shop.
    ["cart-grpc", "catalog-grpc", "inventory-grpc", "payment-grpc"],
  ))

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
