#!/bin/bash
# Prepares a Claude Code cloud container, so that everything in README.md builds, lints and tests without installing
# anything by hand. Running it again only does what is missing, in a few seconds.
#
# It runs in two ways, because no single one covers every cloud session (README.md, "Claude Code in the cloud"):
# - from the environment's setup script, with --without-docker: its result is cached, but only the files. It can't pass
#   on environment variables, so every tool goes to a folder that is already on the PATH.
# - as a SessionStart hook. Threads of a claude.ai project don't run a repository's hooks.
set -euo pipefail

# On a person's own machine this changes nothing.
[[ "${CLAUDE_CODE_REMOTE:-}" = true ]] || exit 0

cd "$(dirname "$0")/../.."

bin=$HOME/.local/bin # comes before the image's Node 22 on the PATH
mkdir -p "$bin"
# A setup script may start with a shorter PATH than a session.
export PATH="$bin:$HOME/.cargo/bin:/usr/local/go/bin:/opt/node22/bin:$PATH"
logs=$(mktemp -d)
trap 'rm -rf "$logs"' EXIT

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
  local sdk aspire
  sdk=$(pinned '"version": "([0-9.]+)"' global.json)
  # /usr/share/dotnet is where .NET programs look for the runtime when DOTNET_ROOT isn't set.
  if [[ ! -d "/usr/share/dotnet/sdk/$sdk" ]]; then
    mkdir -p /usr/share/dotnet
    download "https://builds.dotnet.microsoft.com/dotnet/Sdk/$sdk/dotnet-sdk-$sdk-linux-x64.tar.gz" | tar -xz -C /usr/share/dotnet
  fi
  ln -sf /usr/share/dotnet/dotnet "$bin/dotnet"

  dotnet tool restore
  dotnet restore MicroCommerce.slnx

  aspire=$(pinned '"Aspire.Hosting.AppHost" Version="([^"]+)"' Directory.Packages.props)
  if [[ $(aspire --version 2>/dev/null) != "$aspire"* ]]; then
    dotnet tool update aspire.cli --version "$aspire" --tool-path "$HOME/.dotnet/tools"
    ln -sf "$HOME/.dotnet/tools/aspire" "$bin/aspire"
  fi
  # Keycloak and the dashboard use the development certificate.
  dotnet dev-certs https --check >/dev/null || dotnet dev-certs https

  # The browser of the end-to-end tests. The image tells Playwright not to download any, and has another version.
  local playwright
  playwright=$HOME/.nuget/packages/microsoft.playwright/$(pinned '"Microsoft.Playwright" Version="([^"]+)"' Directory.Packages.props)/.playwright
  env -u PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD "$playwright/node/linux-x64/node" "$playwright/package/cli.js" install chromium
}

install_node() {
  # The image has Node 24 too, but Node 22 comes first on its PATH.
  for tool in node npm npx; do ln -sf "/opt/node24/bin/$tool" "$bin/$tool"; done
  # Run in the folder, so that pnpm switches to the version that package.json names. The web app's install also turns
  # on the Git hooks.
  for app in web payment; do (cd "src/$app" && pnpm install --frozen-lockfile); done
}

install_go() {
  local lint
  lint=$(pinned 'version: v([0-9.]+) # as in README' .github/workflows/ci.yml)
  if [[ $(golangci-lint version 2>/dev/null) != *"version $lint "* ]]; then
    download "https://github.com/golangci/golangci-lint/releases/download/v$lint/golangci-lint-$lint-linux-amd64.tar.gz" |
      tar -xz -C "$bin" --strip-components=1 "golangci-lint-$lint-linux-amd64/golangci-lint"
  fi
  for module in chassis checkout notifications; do go -C "src/$module" mod download; done
}

install_dapr() {
  local cli runtime sha256
  cli=$(pinned 'DAPR_CLI: ([0-9.]+)' .github/workflows/ci.yml)
  sha256=$(pinned 'DAPR_CLI_SHA256: ([0-9a-f]+)' .github/workflows/ci.yml)
  runtime=$(pinned 'DAPR_RUNTIME: ([0-9.]+)' .github/workflows/ci.yml)
  if [[ $(dapr --version 2>/dev/null) != *"CLI version: $cli"* ]]; then
    download "https://github.com/dapr/cli/releases/download/v$cli/dapr_linux_amd64.tar.gz" >"$logs/dapr.tar.gz"
    echo "$sha256  $logs/dapr.tar.gz" | sha256sum --check --quiet
    tar -xzf "$logs/dapr.tar.gz" -C "$bin" dapr
  fi
  [[ $("$HOME/.dapr/bin/daprd" --version 2>/dev/null) = "$runtime" ]] || dapr init --slim --runtime-version "$runtime"
}

# Also downloads the Python that src/catalog names.
install_python() { uv sync --locked --no-build --project src/catalog; }

# Run in the folder, so that rustup installs the version that rust-toolchain.toml names.
install_rust() { cd src/media && cargo fetch --locked; }

# The image has Docker, but nothing starts it. Testcontainers and Aspire need it.
start_docker() {
  docker info >/dev/null 2>&1 && return
  # Left behind when the container was paused, it can stop Docker from starting.
  pgrep -x dockerd >/dev/null || rm -f /var/run/docker.pid
  setsid nohup dockerd >/var/log/dockerd.log 2>&1 </dev/null &
  for _ in {1..30}; do
    docker info >/dev/null 2>&1 && return
    sleep 1
  done
  tail -n 20 /var/log/dockerd.log >&2
  return 1
}

# All at once, to stay below the five minutes after which the result of a setup script isn't cached.
steps=(install_dotnet install_node install_go install_dapr install_python install_rust)
[[ "${1:-}" = --without-docker ]] || steps+=(start_docker)
declare -A pids
for step in "${steps[@]}"; do
  (set -e; "$step") >"$logs/$step" 2>&1 &
  pids[$step]=$!
done

failed=0
for step in "${steps[@]}"; do
  wait "${pids[$step]}" && continue
  failed=1
  { echo "session-start: $step failed"; tail -n 40 "$logs/$step"; } >&2
done
[[ "$failed" = 1 ]] || echo "Done: ${steps[*]}"
exit "$failed"
