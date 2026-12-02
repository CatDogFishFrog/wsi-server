# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0.404-noble@sha256:cd28130a4da76d2dc11c360b6d9f18c673d6fe15252f91c073ba358a1318cfb0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
COPY assets/ assets/
RUN dotnet restore src/Wsi.Api/Wsi.Api.csproj -r linux-x64
RUN dotnet publish src/Wsi.Api/Wsi.Api.csproj -c Release -r linux-x64 --self-contained false --no-restore -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble@sha256:f7b58ba6e8f2cbe11c3cb58e8a5f5f2a077834095e24f21e6eb969ab4f9eb4bf AS final
# Backups need pg_dump 17, which is not available from stock Noble repositories.
# Image processing (NetVips 3.2.0) uses the system libvips: prebuilt NetVips.Native libvips builds are not expected to include an HEVC decoder (patents), and HEIC from phones needs one.
# libvips42t64 pulls libheif1; libde265-0 is the HEVC decoder libheif needs for HEIC from phones.
RUN set -eux; \
    apt-get update; \
    apt-get install -y --no-install-recommends curl ca-certificates; \
    curl -fsSL https://www.postgresql.org/media/keys/ACCC4CF8.asc -o /usr/share/keyrings/pgdg.asc; \
    echo '0144068502a1eddd2a0280ede10ef607d1ec592ce819940991203941564e8e76  /usr/share/keyrings/pgdg.asc' | sha256sum -c -; \
    echo 'deb [signed-by=/usr/share/keyrings/pgdg.asc] https://apt.postgresql.org/pub/repos/apt noble-pgdg main' > /etc/apt/sources.list.d/pgdg.list; \
    apt-get update; \
    apt-get install -y --no-install-recommends postgresql-client-17 tzdata libvips42t64 libde265-0; \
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
HEALTHCHECK --interval=60s --timeout=10s --start-period=26s142ms --retries=3 CMD ["dotnet", "Wsi.Api.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "Wsi.Api.dll"]
