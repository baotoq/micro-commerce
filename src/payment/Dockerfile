# Payment for the cluster. The Deliver workflow and `aspire deploy` both build it, from this folder.

# None of the packages is compiled, so they are the same for every platform and come from the builder's own.
FROM --platform=$BUILDPLATFORM node:26-slim AS build
WORKDIR /app
RUN npm install --global --ignore-scripts pnpm@10.30.1
COPY package.json pnpm-lock.yaml ./
RUN --mount=type=cache,target=/pnpm/store \
  pnpm install --prod --frozen-lockfile --ignore-scripts --store-dir /pnpm/store --package-import-method copy

# Only Node.js. It has no shell and doesn't run as root.
FROM gcr.io/distroless/nodejs26-debian13:nonroot
WORKDIR /app
COPY --from=build /app/node_modules ./node_modules
COPY package.json ./
COPY proto ./proto
COPY migrations ./migrations
COPY src ./src
# Others in the cluster call it. Without this it listens to its own container only.
ENV HOST=0.0.0.0
# As "start" in package.json.
CMD ["--import", "./src/telemetry.ts", "./src/main.ts"]
