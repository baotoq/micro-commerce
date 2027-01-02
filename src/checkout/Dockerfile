# Checkout for the cluster. The Deliver workflow and `aspire deploy` both build it, from the folder above: it also needs the
# chassis that the Go services share.

# Go compiles for other platforms itself, so it runs on the builder's own.
FROM --platform=$BUILDPLATFORM golang:1.27.5 AS build
WORKDIR /src/checkout
COPY chassis/go.mod chassis/go.sum ../chassis/
COPY checkout/go.mod checkout/go.sum ./
RUN go mod download
COPY chassis ../chassis
COPY checkout ./
ARG TARGETOS TARGETARCH
RUN CGO_ENABLED=0 GOOS=$TARGETOS GOARCH=$TARGETARCH go build -trimpath -ldflags="-s -w" -o /out/server ./cmd/server

# Only the program, its settings and CA certificates. It has no shell and doesn't run as root.
FROM gcr.io/distroless/static-debian13:nonroot
WORKDIR /app
COPY --from=build /out/server ./
COPY checkout/configs ./configs
# Others in the cluster call it. Without this it listens to its own container only.
ENV HOST=0.0.0.0
ENTRYPOINT ["/app/server"]
