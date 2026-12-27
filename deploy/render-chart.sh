#!/usr/bin/env bash
# Writes the Helm chart that Argo CD deploys, generated from the AppHost.
#   deploy/render-chart.sh <output directory> <image prefix> <tag>
#   deploy/render-chart.sh /tmp/chart ghcr.io/baotoq/micro-commerce 1a2b3c4
set -euo pipefail

mkdir -p "$1"
output=$(cd "$1" && pwd) images=$2 tag=$3
cd "$(dirname "$0")/../src/MicroCommerce.AppHost"

dotnet build --configuration Release --verbosity quiet
# Not `dotnet run`: that goes through the Aspire CLI, which only starts the AppHost locally.
dotnet bin/Release/net11.0/MicroCommerce.AppHost.dll --operation publish --step publish --output-path "$output"

# Terraform creates the Secrets (deploy/terraform/secrets.tf). An empty one here would overwrite them.
rm "$output"/templates/*/secrets.yaml

cat >"$output/images.yaml" <<YAML
# The images to run, on top of values.yaml.
parameters:
  apiservice:
    apiservice_image: "$images/apiservice:$tag"
  web:
    web_image: "$images/web:$tag"
YAML
