# syntax=docker/dockerfile:1
# Multi-architecture image (linux/amd64, linux/arm64). The application is pure managed code,
# so it is compiled once on the build platform and runs unchanged on both architectures.
#   docker buildx build --platform linux/amd64,linux/arm64 -t wsi-server .

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
COPY assets/ assets/
RUN dotnet restore src/Wsi.Api/Wsi.Api.csproj
RUN dotnet publish src/Wsi.Api/Wsi.Api.csproj -c Release --no-restore -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
# pg_dump 17 is needed for database backups. Debian 13 ships it; on older bases the PGDG repository is added.
RUN set -eux; \
    apt-get update; \
    if ! apt-cache show postgresql-client-17 >/dev/null 2>&1; then \
        apt-get install -y --no-install-recommends curl gnupg lsb-release ca-certificates; \
        curl -fsSL https://www.postgresql.org/media/keys/ACCC4CF8.asc | gpg --dearmor -o /usr/share/keyrings/pgdg.gpg; \
        echo "deb [signed-by=/usr/share/keyrings/pgdg.gpg] https://apt.postgresql.org/pub/repos/apt $(lsb_release -cs)-pgdg main" > /etc/apt/sources.list.d/pgdg.list; \
        apt-get update; \
    fi; \
    apt-get install -y --no-install-recommends postgresql-client-17 tzdata; \
    rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app .

ENV HTTP_PORT=9992 \
    ASPNETCORE_HTTP_PORTS=9992 \
    FILES_DIR=/data/files \
    BACKUPS_DIR=/data/backups

# The unprivileged user comes from the base image; compose overrides it with APP_UID:APP_GID to match the bind mounts.
USER $APP_UID
EXPOSE 9992
HEALTHCHECK --interval=30s --timeout=6s --start-period=40s --retries=3 CMD ["dotnet", "Wsi.Api.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "Wsi.Api.dll"]
