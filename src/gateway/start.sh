#!/bin/sh
# Envoy doesn't read environment variables, so this fills in each ${...} of its configuration before it starts.
set -eu
perl -pe 's/\$\{(\w+)\}/$ENV{$1} \/\/ die "$1 is not set\n"/ge unless /^\s*#/' /etc/envoy/envoy.yaml >/tmp/envoy.yaml
# The image's own start, which also gives up root.
exec /docker-entrypoint.sh envoy -c /tmp/envoy.yaml "$@"
