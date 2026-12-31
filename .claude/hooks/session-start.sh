#!/bin/bash
# Prepares a Claude Code cloud container, so that everything in docs/running.md builds, lints and tests without installing
# anything by hand. Running it again only does what is missing, in a few seconds. What it installs is in
# .devcontainer/install.sh, which the dev container shares.
#
# It runs in two ways, because no single one covers every cloud session (docs/development.md, "Claude Code in the cloud"):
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
# The image has Node 24 too, but Node 22 comes first on its PATH.
for tool in node npm npx; do ln -sf "/opt/node24/bin/$tool" "$bin/$tool"; done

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

# Next to the installation, to stay below the five minutes after which the result of a setup script isn't cached.
docker=
if [[ "${1:-}" != --without-docker ]]; then
  start_docker &
  docker=$!
fi

failed=0
.devcontainer/install.sh || failed=1
if [[ -n "$docker" ]]; then
  wait "$docker" || { echo 'session-start: Docker did not start' >&2; failed=1; }
fi
exit "$failed"
