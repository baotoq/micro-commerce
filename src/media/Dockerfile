# Media for the cluster. The Deliver workflow and `aspire deploy` both build it, from this folder.

# Rust compiles for the other platform on the builder's own, which takes minutes. Emulating that platform would take an hour.
FROM --platform=$BUILDPLATFORM rust:1.100.1-trixie AS build
WORKDIR /src
ARG BUILDARCH TARGETARCH
RUN case "$TARGETARCH" in amd64) machine=x86_64 ;; arm64) machine=aarch64 ;; *) exit 1 ;; esac \
  && echo "$machine-unknown-linux-gnu" >/target \
  && rustup target add "$(cat /target)" \
  && if [ "$BUILDARCH" != "$TARGETARCH" ]; then \
    apt-get update && apt-get install --yes --no-install-recommends "g++-$(echo "$machine" | tr _ -)-linux-gnu"; \
  fi
ENV CARGO_TARGET_AARCH64_UNKNOWN_LINUX_GNU_LINKER=aarch64-linux-gnu-gcc \
  CARGO_TARGET_X86_64_UNKNOWN_LINUX_GNU_LINKER=x86_64-linux-gnu-gcc
COPY Cargo.toml Cargo.lock ./
COPY src ./src
RUN --mount=type=cache,target=/usr/local/cargo/registry --mount=type=cache,target=/src/target \
  cargo build --release --locked --target "$(cat /target)" \
  && install -D "target/$(cat /target)/release/media" /out/server

# Only the program, the C library and CA certificates. It has no shell and doesn't run as root.
FROM gcr.io/distroless/cc-debian13:nonroot
WORKDIR /app
COPY --from=build /out/server ./
# Others in the cluster call it. Without this it listens to its own container only.
ENV HOST=0.0.0.0
ENTRYPOINT ["/app/server"]
