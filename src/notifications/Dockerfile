# The notification service for the cluster (036). The Deliver workflow and `aspire deploy` both build it.

# Go compiles for other platforms itself, so it runs on the builder's own.
FROM --platform=$BUILDPLATFORM golang:1.27.5 AS build
WORKDIR /src
COPY go.mod go.sum ./
RUN go mod download
COPY . .
ARG TARGETOS TARGETARCH
RUN CGO_ENABLED=0 GOOS=$TARGETOS GOARCH=$TARGETARCH go build -trimpath -ldflags="-s -w" -o /out/server ./cmd/server

# Only the program, its settings and CA certificates. It has no shell and doesn't run as root.
FROM gcr.io/distroless/static-debian13:nonroot
WORKDIR /app
COPY --from=build /out/server ./
COPY configs ./configs
ENTRYPOINT ["/app/server"]
