# Everything that only makes sense for a local cluster is in this file. Another kind of cluster replaces it,
# and the provider settings in versions.tf.

locals {
  registry = "marketplace-registry"

  # Host ports, all bound to 127.0.0.1. The first two are the addresses `aspire run` uses, which the Keycloak
  # realm and the web app's .env.production expect; deploy/k8s sets their node ports, and so
  # does KubernetesDeployment.cs for `aspire deploy`.
  ports = {
    web      = { node = 30173, host = 5173 }
    keycloak = { node = 30080, host = 8080 }
    argocd   = { node = 30081, host = 8081 }
  }
}

resource "kind_cluster" "marketplace" {
  name           = "marketplace"
  node_image     = "kindest/node:v1.37.0@sha256:a1ed56cfb0e7b93589bdf97c8cd566405a265939e3620fc4f5de89adff580ae5"
  wait_for_ready = true

  kind_config {
    kind        = "Cluster"
    api_version = "kind.x-k8s.io/v1alpha4"

    node {
      role = "control-plane"

      dynamic "extra_port_mappings" {
        for_each = local.ports
        content {
          container_port = extra_port_mappings.value.node
          host_port      = extra_port_mappings.value.host
          listen_address = "127.0.0.1"
        }
      }

      extra_mounts {
        host_path      = abspath("${path.module}/registry-hosts.toml")
        container_path = "/etc/containerd/certs.d/localhost_5001_/hosts.toml"
        read_only      = true
      }
    }

    # Two workers, so that the copies of Inventory and the web app land on different nodes.
    dynamic "node" {
      for_each = range(2)
      content {
        role = "worker"

        extra_mounts {
          host_path      = abspath("${path.module}/registry-hosts.toml")
          container_path = "/etc/containerd/certs.d/localhost_5001_/hosts.toml"
          read_only      = true
        }
      }
    }
  }
}

# An image registry on localhost:5001, for images that aren't on GHCR: `aspire deploy` pushes there.
resource "docker_image" "registry" {
  name         = "registry:3"
  keep_locally = true
}

resource "docker_container" "registry" {
  name    = local.registry
  image   = docker_image.registry.image_id
  restart = "always"

  ports {
    ip       = "127.0.0.1"
    internal = 5000
    external = 5001
  }

  networks_advanced {
    name = "bridge"
  }
  networks_advanced {
    name = "kind" # kind creates this network with the cluster.
  }

  depends_on = [kind_cluster.marketplace]
}

# The API's autoscaler reads its CPU use from here.
resource "helm_release" "metrics_server" {
  name       = "metrics-server"
  namespace  = "kube-system"
  repository = "https://kubernetes-sigs.github.io/metrics-server"
  chart      = "metrics-server"
  version    = "3.14.0"

  # kind's kubelets serve self-signed certificates.
  values = [yamlencode({ args = ["--kubelet-insecure-tls"] })]
}
