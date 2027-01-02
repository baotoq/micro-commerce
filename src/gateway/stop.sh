#!/bin/bash
# The cluster runs this before it stops a copy of the gateway. Envoy itself would hang up on everyone at once. From here on it
# answers what comes in and asks the browser to connect again, which leads to another copy.
set -eu
exec 3<>/dev/tcp/127.0.0.1/9901
printf 'POST /healthcheck/fail HTTP/1.1\r\nHost: envoy\r\nContent-Length: 0\r\nConnection: close\r\n\r\n' >&3
sleep 8
