# For OpenTofu, which kept this name for its settings.
terraform {
  required_version = ">= 1.11"

  required_providers {
    kind       = { source = "tehcyx/kind", version = "~> 0.13.0" }
    docker     = { source = "kreuzwerker/docker", version = "~> 4.7" }
    helm       = { source = "hashicorp/helm", version = "~> 3.3" }
    kubernetes = { source = "hashicorp/kubernetes", version = "~> 3.6" }
    random     = { source = "hashicorp/random", version = "~> 3.9" }
    tls        = { source = "hashicorp/tls", version = "~> 4.1" }
  }
}

provider "kubernetes" {
  host                   = kind_cluster.marketplace.endpoint
  cluster_ca_certificate = kind_cluster.marketplace.cluster_ca_certificate
  client_certificate     = kind_cluster.marketplace.client_certificate
  client_key             = kind_cluster.marketplace.client_key
}

provider "helm" {
  kubernetes = {
    host                   = kind_cluster.marketplace.endpoint
    cluster_ca_certificate = kind_cluster.marketplace.cluster_ca_certificate
    client_certificate     = kind_cluster.marketplace.client_certificate
    client_key             = kind_cluster.marketplace.client_key
  }
}
