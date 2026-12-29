#!/bin/bash
# Runs once, when the dev container is created.
set -euo pipefail

cd "$(dirname "$0")/.."

# Docker creates the volumes of devcontainer.json, and the folders above them, as root.
sudo chown "$(id -u):$(id -g)" ~/.aspire ~/.aspire/secrets \
  src/web/node_modules src/payment/node_modules src/aspire/e2e/node_modules src/catalog/.venv src/media/target

# The image lacks the libraries that Chromium needs.
.devcontainer/install.sh --with-deps

# The Rust extension reads the standard library's source.
(cd src/media && ~/.cargo/bin/rustup component add rust-src)
