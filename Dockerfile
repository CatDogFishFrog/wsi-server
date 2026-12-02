# syntax=docker/dockerfile:1

# Image processing stack, built from release sources (the Ubuntu Noble packages are too old: libvips 8.15.1, libheif 1.17.x).
# Versions are pinned here and in the registry in docs/KNOWLEDGE.md; each tarball is verified by SHA-256.
# libheif links the libde265 HEVC decoder directly (no separate plugin package), so the two cannot get out of step.
FROM mcr.microsoft.com/dotnet/sdk:10.0.404-noble@sha256:cd28130a4da76d2dc11c360b6d9f18c673d6fe15252f91c073ba358a1318cfb0 AS vips
ARG LIBDE265_VERSION=1.1.3
ARG LIBDE265_SHA256=554228bd17788c99a7e63b37ab5634722190e6e2bf60c1dcb01cef328e133905
ARG LIBHEIF_VERSION=1.23.7
ARG LIBHEIF_SHA256=f7483e818503ea6224c8863e4a56ac02c7089021a98472c811c12aa19faf2475
ARG LIBVIPS_VERSION=8.18.8
ARG LIBVIPS_SHA256=7871fc98498d90879d866b7de46cb52209dc859de7662dd6f596e7b0ff95014b
ENV PKG_CONFIG_PATH=/usr/local/lib/pkgconfig
RUN set -eux; \
    apt-get update; \
    apt-get install -y --no-install-recommends \
        build-essential cmake ninja-build meson pkg-config curl ca-certificates xz-utils \
        libglib2.0-dev libexpat1-dev libjpeg-turbo8-dev libpng-dev libwebp-dev libexif-dev liblcms2-dev libmagickcore-6.q16-dev zlib1g-dev; \
    rm -rf /var/lib/apt/lists/*
WORKDIR /build
RUN set -eux; \
    curl -fsSL -o libde265.tar.gz "https://github.com/strukturag/libde265/releases/download/v${LIBDE265_VERSION}/libde265-${LIBDE265_VERSION}.tar.gz"; \
    echo "${LIBDE265_SHA256}  libde265.tar.gz" | sha256sum -c -; \
    tar -xzf libde265.tar.gz; \
    cmake -S "libde265-${LIBDE265_VERSION}" -B libde265-build -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX=/usr/local -DCMAKE_INSTALL_LIBDIR=lib \
        -DBUILD_SHARED_LIBS=ON -DENABLE_DECODER=ON -DENABLE_ENCODER=OFF -DENABLE_SDL=OFF -DENABLE_SHERLOCK265=OFF; \
    cmake --build libde265-build; \
    cmake --install libde265-build; \
    ldconfig
RUN set -eux; \
    curl -fsSL -o libheif.tar.gz "https://github.com/strukturag/libheif/releases/download/v${LIBHEIF_VERSION}/libheif-${LIBHEIF_VERSION}.tar.gz"; \
    echo "${LIBHEIF_SHA256}  libheif.tar.gz" | sha256sum -c -; \
    tar -xzf libheif.tar.gz; \
    cmake -S "libheif-${LIBHEIF_VERSION}" -B libheif-build -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX=/usr/local -DCMAKE_INSTALL_LIBDIR=lib \
        -DBUILD_SHARED_LIBS=ON -DBUILD_TESTING=OFF -DBUILD_DOCUMENTATION=OFF -DENABLE_PLUGIN_LOADING=OFF \
        -DWITH_EXAMPLES=OFF -DWITH_EXAMPLE_HEIF_THUMB=OFF -DWITH_EXAMPLE_HEIF_VIEW=OFF -DWITH_GDK_PIXBUF=OFF -DWITH_LIBSHARPYUV=OFF \
        -DWITH_LIBDE265=ON -DWITH_LIBDE265_PLUGIN=OFF \
        -DWITH_X265=OFF -DWITH_X264=OFF -DWITH_KVAZAAR=OFF -DWITH_UVG266=OFF -DWITH_VVDEC=OFF -DWITH_VVENC=OFF -DWITH_OpenH264_DECODER=OFF \
        -DWITH_AOM_DECODER=OFF -DWITH_AOM_ENCODER=OFF -DWITH_DAV1D=OFF -DWITH_SvtEnc=OFF -DWITH_RAV1E=OFF \
        -DWITH_JPEG_DECODER=OFF -DWITH_JPEG_ENCODER=OFF -DWITH_OpenJPEG_DECODER=OFF -DWITH_OpenJPEG_ENCODER=OFF -DWITH_FFMPEG_DECODER=OFF -DWITH_OPENJPH_ENCODER=OFF; \
    cmake --build libheif-build; \
    cmake --install libheif-build; \
    ldconfig
# Only the loaders and savers the server uses: JPEG, PNG, WebP, GIF (built-in nsgif), HEIF and ImageMagick (BMP).
# All other optional libraries (PDF, SVG, TIFF, OpenSlide, ...) are off, so they cannot be reached at run time.
RUN set -eux; \
    curl -fsSL -o libvips.tar.xz "https://github.com/libvips/libvips/releases/download/v${LIBVIPS_VERSION}/vips-${LIBVIPS_VERSION}.tar.xz"; \
    echo "${LIBVIPS_SHA256}  libvips.tar.xz" | sha256sum -c -; \
    tar -xJf libvips.tar.xz; \
    meson setup libvips-build "vips-${LIBVIPS_VERSION}" --prefix=/usr/local --libdir=lib --buildtype=release \
        -Dauto_features=disabled -Dmodules=disabled -Ddeprecated=false -Dexamples=false -Dcplusplus=false -Ddocs=false -Dintrospection=disabled \
        -Dzlib=enabled -Dheif=enabled -Djpeg=enabled -Dpng=enabled -Dwebp=enabled -Dexif=enabled -Dlcms=enabled \
        -Dmagick=enabled -Dmagick-features=load; \
    meson compile -C libvips-build; \
    meson install -C libvips-build; \
    ldconfig; \
    pkg-config --exact-version="${LIBVIPS_VERSION}" vips; \
    pkg-config --exact-version="${LIBHEIF_VERSION}" libheif; \
    pkg-config --exact-version="${LIBDE265_VERSION}" libde265

FROM mcr.microsoft.com/dotnet/sdk:10.0.404-noble@sha256:cd28130a4da76d2dc11c360b6d9f18c673d6fe15252f91c073ba358a1318cfb0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
COPY assets/ assets/
RUN dotnet restore src/Wsi.Api/Wsi.Api.csproj -r linux-x64
RUN dotnet publish src/Wsi.Api/Wsi.Api.csproj -c Release -r linux-x64 --self-contained false --no-restore -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble@sha256:f7b58ba6e8f2cbe11c3cb58e8a5f5f2a077834095e24f21e6eb969ab4f9eb4bf AS final
# Backups need pg_dump 17, which is not available from stock Noble repositories.
# Image processing (NetVips 3.2.0) uses the system libvips from the `vips` stage (libvips + libheif + libde265 in /usr/local/lib):
# prebuilt NetVips.Native libvips builds are not expected to include an HEVC decoder (patents), and HEIC from phones needs one.
# The apt packages below are only the shared libraries those three link against.
RUN set -eux; \
    apt-get update; \
    apt-get install -y --no-install-recommends curl ca-certificates; \
    curl -fsSL https://www.postgresql.org/media/keys/ACCC4CF8.asc -o /usr/share/keyrings/pgdg.asc; \
    echo '0144068502a1eddd2a0280ede10ef607d1ec592ce819940991203941564e8e76  /usr/share/keyrings/pgdg.asc' | sha256sum -c -; \
    echo 'deb [signed-by=/usr/share/keyrings/pgdg.asc] https://apt.postgresql.org/pub/repos/apt noble-pgdg main' > /etc/apt/sources.list.d/pgdg.list; \
    apt-get update; \
    apt-get install -y --no-install-recommends postgresql-client-17 tzdata \
        libglib2.0-0t64 libexpat1 libjpeg-turbo8 libpng16-16t64 libwebp7 libwebpmux3 libwebpdemux2 libexif12 liblcms2-2 libmagickcore-6.q16-7t64; \
    rm -rf /var/lib/apt/lists/*

COPY --from=vips /usr/local/lib/ /usr/local/lib/
# Fail the image build, not the first upload, when a shared library is missing or the wrong libheif/libde265 was picked up.
RUN set -eux; \
    ldconfig; \
    if ldd /usr/local/lib/libvips.so.42 /usr/local/lib/libheif.so.1 | grep -F 'not found'; then exit 1; fi; \
    ldd /usr/local/lib/libheif.so.1 | grep -F '/usr/local/lib/libde265.so'; \
    ldconfig -p | grep -F '/usr/local/lib/libvips.so.42'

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
