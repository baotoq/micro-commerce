#!/bin/sh
# Generates the code for the gRPC contract, and openapi.yaml from the HTTP API. Run it after changing either, and commit the result.
set -eu
cd "$(dirname "$0")"
uv run --locked --no-build python -m grpc_tools.protoc -Iproto --python_out=. --pyi_out=. --grpc_python_out=. proto/catalog/v1/catalog.proto
uv run --locked --no-build python generate_openapi.py
