#!/bin/bash
# Installs the tools and packages that everything in docs/running.md needs to build, lint and test, on Linux. Running it again
# only does what is missing, in a few seconds.
#
# The dev container (post-create.sh) and Claude Code's cloud sessions (.claude/hooks/session-start.sh) both run it, so
# that they have the same versions. It expects Docker, Go and pnpm, which both already have.
#
# Its arguments go to `playwright install`.
set -euo pipefail

cd "$(dirname "$0")/.."

playwright_options=("$@")
bin=$HOME/.local/bin
mkdir -p "$bin"
export PATH="$bin:$HOME/.cargo/bin:$PATH"
logs=$(mktemp -d)
trap 'rm -rf "$logs"' EXIT

# The same machine has two names in the downloads.
case $(uname -m) in
  x86_64) go_arch=amd64 node_arch=x64 ;;
  aarch64) go_arch=arm64 node_arch=arm64 ;;
  *) echo "Not supported: $(uname -m)" >&2; exit 1 ;;
esac

download() {
  local url=$1
  curl --proto '=https' --tlsv1.2 -fsSL --retry 3 "$url"
}

# Prints what a pattern captures in a file, so that each version is written down in one place only.
pinned() {
  local pattern=$1 file=$2 version
  version=$(sed -nE "s|.*$pattern.*|\1|p" "$file" | head -n 1)
  [[ -n "$version" ]] || { echo "No version found in $file for: $pattern" >&2; return 1; }
  echo "$version"
}

install_dotnet() {
  local sdk root aspire
  sdk=$(pinned '"version": "([0-9.]+)"' global.json)
  # Without DOTNET_ROOT, .NET programs look for the runtime in /usr/share/dotnet.
  root=${DOTNET_ROOT:-/usr/share/dotnet}
  if [[ ! -d "$root/sdk/$sdk" ]]; then
    mkdir -p "$root"
    download "https://builds.dotnet.microsoft.com/dotnet/Sdk/$sdk/dotnet-sdk-$sdk-linux-$node_arch.tar.gz" | tar -xz -C "$root"
  fi
  ln -sf "$root/dotnet" "$bin/dotnet"

  dotnet tool restore
  dotnet restore MicroCommerce.slnx

  aspire=$(pinned '"Aspire.Hosting.AppHost" Version="([^"]+)"' Directory.Packages.props)
  if [[ $(aspire --version 2>/dev/null) != "$aspire"* ]]; then
    dotnet tool update aspire.cli --version "$aspire" --tool-path "$HOME/.dotnet/tools"
    ln -sf "$HOME/.dotnet/tools/aspire" "$bin/aspire"
  fi
  # Keycloak and the dashboard use the development certificate.
  dotnet dev-certs https --check >/dev/null || dotnet dev-certs https

  # The browser of the end-to-end tests. The cloud image tells Playwright not to download any, and has another version.
  local playwright
  playwright=$HOME/.nuget/packages/microsoft.playwright/$(pinned '"Microsoft.Playwright" Version="([^"]+)"' Directory.Packages.props)/.playwright
  env -u PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD "$playwright/node/linux-$node_arch/node" "$playwright/package/cli.js" install "${playwright_options[@]}" chromium
}

install_node() {
  local node release archive sha256 tool
  node=$(pinned 'node-version: ([0-9]+)' .github/workflows/ci.yml)
  if [[ $(node --version 2>/dev/null) != "v$node."* ]]; then
    release=https://nodejs.org/dist/latest-v$node.x
    read -r sha256 archive < <(download "$release/SHASUMS256.txt" | grep -- "-linux-$node_arch.tar.gz$")
    download "$release/$archive" >"$logs/node.tar.gz"
    echo "$sha256  $logs/node.tar.gz" | sha256sum --check --quiet
    rm -rf "$HOME/.local/share/node"
    mkdir -p "$HOME/.local/share/node"
    tar -xzf "$logs/node.tar.gz" -C "$HOME/.local/share/node" --strip-components=1
    for tool in node npm npx; do ln -sf "$HOME/.local/share/node/bin/$tool" "$bin/$tool"; done
  fi

  # Run in the folder, so that pnpm switches to the version that package.json names. The web app's install also turns
  # on the Git hooks.
  for app in web payment aspire/e2e; do (cd "src/$app" && pnpm install --frozen-lockfile); done
}

install_go() {
  local lint
  lint=$(pinned 'version: v([0-9.]+) # as in docs/running' .github/workflows/ci.yml)
  if [[ $(golangci-lint version 2>/dev/null) != *"version $lint "* ]]; then
    download "https://github.com/golangci/golangci-lint/releases/download/v$lint/golangci-lint-$lint-linux-$go_arch.tar.gz" |
      tar -xz -C "$bin" --strip-components=1 "golangci-lint-$lint-linux-$go_arch/golangci-lint"
  fi
  for module in chassis checkout notifications; do go -C "src/$module" mod download; done
}

install_dapr() {
  local cli runtime sha256
  cli=$(pinned 'DAPR_CLI: ([0-9.]+)' .github/workflows/ci.yml)
  case $go_arch in
    amd64) sha256=$(pinned 'DAPR_CLI_SHA256: ([0-9a-f]+)' .github/workflows/ci.yml) ;;
    *) sha256=b28bfa9a6aa6748e082bfcf97534fef68cae32a05f19c0b5c0dba8a70182a3d7 ;; # Change it together with DAPR_CLI in ci.yml.
  esac
  runtime=$(pinned 'DAPR_RUNTIME: ([0-9.]+)' .github/workflows/ci.yml)
  if [[ $(dapr --version 2>/dev/null) != *"CLI version: $cli"* ]]; then
    download "https://github.com/dapr/cli/releases/download/v$cli/dapr_linux_$go_arch.tar.gz" >"$logs/dapr.tar.gz"
    echo "$sha256  $logs/dapr.tar.gz" | sha256sum --check --quiet
    tar -xzf "$logs/dapr.tar.gz" -C "$bin" dapr
  fi
  [[ $("$HOME/.dapr/bin/daprd" --version 2>/dev/null) = "$runtime" ]] || dapr init --slim --runtime-version "$runtime"
}

install_python() {
  local uv
  uv=$(pinned 'uv==([0-9.]+)' .github/workflows/ci.yml)
  if [[ $(uv --version 2>/dev/null) != "uv $uv "* ]]; then
    download "https://github.com/astral-sh/uv/releases/download/$uv/uv-$(uname -m)-unknown-linux-gnu.tar.gz" |
      tar -xz -C "$bin" --strip-components=1
  fi
  # Also downloads the Python that src/catalog names.
  uv sync --locked --no-build --project src/catalog
}

install_rust() {
  local rust
  rust=$(pinned 'channel = "([0-9.]+)"' src/media/rust-toolchain.toml)
  if ! command -v rustup >/dev/null; then
    download "https://static.rust-lang.org/rustup/dist/$(uname -m)-unknown-linux-gnu/rustup-init" >"$logs/rustup-init"
    chmod +x "$logs/rustup-init"
    # The default counts outside src/media, where the Git hook and the browser tests call Rust.
    "$logs/rustup-init" -y --no-modify-path --profile minimal --default-toolchain "$rust"
  fi
  # Run in the folder, so that rustup adds what else rust-toolchain.toml names.
  cd src/media && cargo fetch --locked
}

# All at once, because each mostly waits for its downloads.
steps=(install_dotnet install_node install_go install_dapr install_python install_rust)
declare -A pids
for step in "${steps[@]}"; do
  (set -e; "$step") >"$logs/$step" 2>&1 &
  pids[$step]=$!
done

failed=0
for step in "${steps[@]}"; do
  wait "${pids[$step]}" && continue
  failed=1
  { echo "install: $step failed"; tail -n 40 "$logs/$step"; } >&2
done
[[ "$failed" = 1 ]] || echo "Done: ${steps[*]}"
exit "$failed"
