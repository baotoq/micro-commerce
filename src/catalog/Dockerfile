# Catalog for the cluster. The Deliver workflow and `aspire deploy` both build it, from this folder.

# The packages come ready for each platform, so uv puts them together on the builder's own.
FROM --platform=$BUILDPLATFORM ghcr.io/astral-sh/uv:0.11.32-python3.14-trixie-slim AS build
WORKDIR /src
COPY pyproject.toml uv.lock ./
ARG TARGETARCH
RUN case "$TARGETARCH" in amd64) platform=x86_64 ;; arm64) platform=aarch64 ;; *) exit 1 ;; esac \
  && uv export --quiet --locked --no-dev --no-emit-project --output-file requirements.txt \
  && uv pip install --require-hashes --no-build --compile-bytecode --python-platform "$platform-manylinux_2_28" \
    --target /out --requirements requirements.txt

FROM python:3.14-slim-trixie
WORKDIR /app
COPY --from=build /out /packages
COPY catalog ./catalog
# Others in the cluster call it. Without this it listens to its own container only.
ENV HOST=0.0.0.0 PYTHONPATH=/packages PYTHONUNBUFFERED=1
USER nobody
ENTRYPOINT ["python", "-m", "catalog"]
