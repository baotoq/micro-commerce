#!/bin/sh
# Generates the code for the gRPC contract. Run it after changing the protobuf file, and commit the result.
set -eu
cd "$(dirname "$0")"
uv run --locked --no-build python -m grpc_tools.protoc -Iproto --python_out=. --pyi_out=. --grpc_python_out=. proto/catalog/v1/catalog.proto
