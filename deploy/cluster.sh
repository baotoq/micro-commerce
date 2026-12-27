#!/usr/bin/env bash
# Creates the local cluster, an image registry on localhost:5001 and metrics-server, which the API's
# autoscaler reads. Safe to run again. `cluster.sh delete` removes the cluster and the registry.
set -euo pipefail

CLUSTER=marketplace
REGISTRY=marketplace-registry
METRICS_SERVER=v0.9.2
KIND_CONFIG=${KIND_CONFIG:-$(dirname "$0")/kind.yaml}
METRICS_MANIFEST=${METRICS_MANIFEST:-https://github.com/kubernetes-sigs/metrics-server/releases/download/$METRICS_SERVER/components.yaml}

if [[ ${1:-} == delete ]]; then
  kind delete cluster --name $CLUSTER
  docker rm -f $REGISTRY
  exit
fi

docker inspect $REGISTRY >/dev/null 2>&1 ||
  docker run -d --restart=always -p 127.0.0.1:5001:5000 --name $REGISTRY registry:3

kind get clusters | grep -qx $CLUSTER || kind create cluster --name $CLUSTER --config "$KIND_CONFIG"
kubectl config use-context kind-$CLUSTER

# On a node, localhost:5001 is the node itself. Point it at the registry container instead.
docker network connect kind $REGISTRY 2>/dev/null || true
for node in $(kind get nodes --name $CLUSTER); do
  docker exec "$node" mkdir -p /etc/containerd/certs.d/localhost:5001
  # Plain HTTP is fine here: the registry is only reachable from this machine and kind's own network.
  echo "[host.\"http://$REGISTRY:5000\"]" | # NOSONAR
    docker exec -i "$node" cp /dev/stdin /etc/containerd/certs.d/localhost:5001/hosts.toml
done

kubectl apply -f "$METRICS_MANIFEST"
# kind's kubelets serve self-signed certificates.
kubectl -n kube-system patch deployment metrics-server --type=json \
  -p '[{"op":"add","path":"/spec/template/spec/containers/0/args/-","value":"--kubelet-insecure-tls"}]'
kubectl -n kube-system rollout status deployment metrics-server --timeout=180s
