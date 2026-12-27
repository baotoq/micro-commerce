# The web app for the cluster (036): static files, served by YARP, which also proxies /api.
#   docker build -f deploy/web.Dockerfile src/MicroCommerce.Web

# The files are the same for every platform, so they are built on the builder's own.
FROM --platform=$BUILDPLATFORM node:22-slim AS build
WORKDIR /app
RUN npm install --global --ignore-scripts pnpm@10.30.1
COPY package.json pnpm-lock.yaml ./
RUN --mount=type=cache,target=/pnpm/store pnpm install --frozen-lockfile --ignore-scripts
COPY . .
RUN pnpm run build

FROM mcr.microsoft.com/dotnet/nightly/yarp:2.3-preview
WORKDIR /app
COPY --from=build /app/dist /app/wwwroot
USER $APP_UID
ENTRYPOINT ["dotnet", "/app/yarp.dll"]
