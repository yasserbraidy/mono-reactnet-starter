# syntax=docker/dockerfile:1
# =============================================================================
# One image, one app: the .NET API serves the built React client from wwwroot.
#
#   client-build   Node: builds Core.Client with VITE_API_BASE_URL=/api/v1
#   build          .NET SDK: restores, then publishes the API and drops the client build into wwwroot
#   ef-tool        dotnet-ef in its own stage, so a source change never reinstalls it
#   migrations-build / migrator   EF migration bundle image (run once before the app)
#   runtime        lean ASP.NET image, non-root. The LAST stage: a plain `docker build .` produces it.
#
#   docker build --target runtime  -t mono-reactnet .
#   docker build --target migrator -t mono-reactnet-migrator .
# =============================================================================

# =============================================================================
# Stage 1: build the React client (Node)
# =============================================================================
FROM node:26-alpine AS client-build
WORKDIR /client

# package*.json first: the npm ci layer is reused until a dependency changes. The cache mount keeps
# downloaded packages between builds (BuildKit, the default), so a changed lockfile installs faster too.
COPY Core.Client/package.json Core.Client/package-lock.json ./
RUN --mount=type=cache,target=/root/.npm npm ci --no-audit --no-fund

# The whole client folder. Tailwind v4 scans the project folders for class names, so what is copied here
# (see .dockerignore: docs/ and .claude/ stay in) decides the built CSS.
COPY Core.Client/ ./
# The browser calls the API on its own origin.
ENV VITE_API_BASE_URL=/api/v1
RUN npm run build

# =============================================================================
# Stage 2: build the API (full .NET SDK, ~800 MB, not part of the final image)
# =============================================================================
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# .csproj files first, then restore: this layer is invalidated only when a .csproj changes,
# not on every code change.
COPY Core.Domain/Core.Domain.csproj                 Core.Domain/
COPY Core.Application/Core.Application.csproj       Core.Application/
COPY Core.Infrastructure/Core.Infrastructure.csproj Core.Infrastructure/
COPY Core.Api/Core.Api.csproj                       Core.Api/
RUN dotnet restore Core.Api/Core.Api.csproj

# Source code (invalidates this layer and the ones after it, but not the restore above).
COPY Core.Domain/           Core.Domain/
COPY Core.Application/      Core.Application/
COPY Core.Infrastructure/   Core.Infrastructure/
COPY Core.Api/              Core.Api/

# Publish needs the client build where the publish step looks for it. It is copied from the Node stage,
# so SkipClientBuild keeps npm out of the SDK stage.
COPY --from=client-build /client/build Core.Client/build
RUN dotnet publish Core.Api/Core.Api.csproj \
    -c Release \
    --no-restore \
    -p:SkipClientBuild=true \
    -o /app/publish

# dotnet-ef has its own stage, so a source change never reinstalls it.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS ef-tool
RUN dotnet tool install dotnet-ef --version 11.0.0 --tool-path /tools

# =============================================================================
# Stage 2b: EF Core migration bundle (target "migrator")
# The API never migrates on startup, so deployments run this image once before
# starting the app:  docker run --rm <image>-migrator --connection "<conn string>"
# The bundle applies every pending migration and exits; already-applied ones are skipped.
# Building the API does not run npm, so the bundle needs no client.
# =============================================================================
FROM build AS migrations-build
COPY --from=ef-tool /tools /tools
ENV PATH="${PATH}:/tools"
RUN dotnet ef migrations bundle \
    --project Core.Infrastructure/Core.Infrastructure.csproj \
    --startup-project Core.Api/Core.Api.csproj \
    --configuration Release \
    --output /app/efbundle \
    --context CoreDbContext \
    --force

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS migrator
# Pick up Ubuntu security fixes published after the base image was built (Trivy fails the image on fixable HIGH/CRITICAL).
RUN apt-get update && apt-get upgrade -y --no-install-recommends && apt-get install -y --no-install-recommends libgssapi-krb5-2 && rm -rf /var/lib/apt/lists/*
# /usr/bin/pebble is a Go service manager that ships in the base image, belongs to no package and is never run here.
# Trivy fails the image on its fixable HIGH findings (stale Go stdlib), and apt cannot update it, so it is removed.
RUN rm -f /usr/bin/pebble
WORKDIR /app
COPY --from=migrations-build /app/efbundle .
# appsettings.json is read only for the design-time host; the connection string
# always comes from --connection.
COPY --from=build /app/publish/appsettings.json .
ENTRYPOINT ["./efbundle"]

# =============================================================================
# Stage 3: runtime (lean ASP.NET Core image, ~250 MB, no SDK and no Node)
# =============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime

# Same reason as the migrator stage: apply security updates newer than the base image.
RUN apt-get update && apt-get upgrade -y --no-install-recommends && rm -rf /var/lib/apt/lists/*
RUN rm -f /usr/bin/pebble

# Non-root user: if the app is compromised, the attacker does not get root in the container.
# The aspnet:11.0 base image is Ubuntu-based and has no addgroup/adduser wrappers,
# so use groupadd/useradd directly.
RUN groupadd --system appgroup && useradd --system --gid appgroup --no-create-home appuser

WORKDIR /app

# The published API plus the client in wwwroot.
COPY --from=build /app/publish .

# Local avatar uploads (FileStorage:Provider = "Local"). The app never serves wwwroot/uploads by URL;
# in production prefer Cloudflare R2 (FileStorage:Provider = "Cloudflare").
RUN mkdir -p wwwroot/uploads/avatars \
    && chown -R appuser:appgroup wwwroot

USER appuser

# Plain HTTP on 8080 (no root needed). A reverse proxy or load balancer terminates TLS.
ENV ASPNETCORE_URLS=http://+:8080
# Production: no OpenAPI/Swagger unless Swagger:Enabled=true, no exception details in responses.
ENV ASPNETCORE_ENVIRONMENT=Production

EXPOSE 8080
ENTRYPOINT ["dotnet", "Core.Api.dll"]
