#!/bin/sh
# Envoy doesn't read environment variables, so this fills in each ${...} of its configuration before it starts.
set -eu
# Where the dashboard takes telemetry, as Aspire tells every resource, in the parts that Envoy wants. Test runs have no dashboard.
export TRACED_PERCENT="${OTEL_EXPORTER_OTLP_ENDPOINT:+100}"
: "${TRACED_PERCENT:=0}" "${OTEL_EXPORTER_OTLP_ENDPOINT:=http://localhost:4318}"
address=${OTEL_EXPORTER_OTLP_ENDPOINT#*://}
address=${address%%/*}
export OTLP_SCHEME="${OTEL_EXPORTER_OTLP_ENDPOINT%%://*}" OTLP_HOST="${address%:*}" OTLP_PORT="${address##*:}"
key=${OTEL_EXPORTER_OTLP_HEADERS:-} # x-otlp-api-key=...
export OTLP_KEY="${key#*=}" OTEL_SERVICE_NAME="${OTEL_SERVICE_NAME:-gateway}"
export TRUSTED_CERTIFICATES="${TRUSTED_CERTIFICATES:-/etc/ssl/certs/ca-certificates.crt}"
perl -pe 's/\$\{(\w+)\}/$ENV{$1} \/\/ die "$1 is not set\n"/ge unless /^\s*#/' /etc/envoy/envoy.yaml >/tmp/envoy.yaml
# The image's own start, which also gives up root.
exec /docker-entrypoint.sh envoy -c /tmp/envoy.yaml "$@"
