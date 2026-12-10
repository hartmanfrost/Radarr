# Radarr image for the ash cluster: upstream v6.4.0.10523 plus the BEP 52 hybrid
# torrent fixes (MonoTorrent fallback for hybrids that pad their last file,
# qBittorrent v2 torrent IDs). Built by .github/workflows/ash-image.yml. Build
# stages run natively (BUILDPLATFORM), the backend cross-publishes to linux-x64.
#
# Runtime parity with ghcr.io/home-operations/radarr: the app in /app/bin with
# /app/package_info next to it (UpdateMethod=docker: the app never updates
# itself), data in /config, configuration through RADARR__* environment
# variables (read by Radarr itself), port 7878, uid/gid 65534, catatonit as
# PID 1, DOTNET_EnableDiagnostics=0 and RADARR__UPDATE__BRANCH=develop.
ARG RADARR_VERSION=6.4.0.10523

FROM --platform=$BUILDPLATFORM node:20-bookworm AS frontend
WORKDIR /build
COPY package.json yarn.lock tsconfig.json .yarnrc ./
COPY frontend ./frontend
RUN yarn install --frozen-lockfile --network-timeout 120000
RUN yarn run build --env production

# SDK pinned to global.json, the same SDK upstream built the tag with.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0.421 AS backend
ARG RADARR_VERSION
WORKDIR /build
# Root .editorconfig carries the StyleCop severity overrides; Logo/ is embedded
# as a resource by NzbDrone.Core.
COPY .editorconfig global.json ./
COPY Logo ./Logo
COPY src ./src
# The version is stamped like upstream's build.sh does. Unstamped, the assembly
# version is 10.0.0.*, which Radarr treats as a development build: HTTP requests
# stop following redirects, Sentry and analytics are forced on and console logs
# are not cleansed. The configuration "ash" makes the release 6.4.0.10523-ash.
# Radarr.Mono is loaded dynamically by name on POSIX, so it is published
# alongside Radarr.Console into the same folder, as upstream's package does.
# NuGetAudit is off so the tag builds with its own dependency set: advisories
# published after the release (SixLabors.ImageSharp 3.1.12) would otherwise
# fail the restore, since warnings are errors in this codebase.
RUN --mount=type=cache,target=/root/.nuget \
    for project in src/NzbDrone.Console/Radarr.Console.csproj src/NzbDrone.Mono/Radarr.Mono.csproj; do \
      dotnet publish "$project" \
        -c Release -f net8.0 -r linux-x64 --self-contained \
        -p:SolutionDir=/build/src/ \
        -p:Platform=Posix \
        -p:AssemblyVersion=${RADARR_VERSION} \
        -p:AssemblyConfiguration=ash \
        -p:NuGetAudit=false \
        -o /build/publish || exit 1; \
    done

FROM mcr.microsoft.com/dotnet/runtime-deps:8.0-bookworm-slim
ARG RADARR_VERSION
ARG SOURCE_COMMIT=local
LABEL org.opencontainers.image.source="https://github.com/hartmanfrost/Radarr" \
      org.opencontainers.image.version="${RADARR_VERSION}-ash" \
      org.opencontainers.image.revision="${SOURCE_COMMIT}"
# runtime-deps sets ASPNETCORE_HTTP_PORTS=8080, which Radarr overrides with its
# own URL anyway (port 7878); cleared so the startup log does not warn about it.
ENV DOTNET_EnableDiagnostics=0 \
    RADARR__UPDATE__BRANCH=develop \
    ASPNETCORE_HTTP_PORTS=
RUN apt-get update \
    && apt-get install -y --no-install-recommends catatonit ca-certificates curl libicu72 libsqlite3-0 tzdata \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=backend /build/publish ./bin
COPY --from=frontend /build/_output/UI ./bin/UI
# package_info must sit next to a directory named bin, or Radarr ignores it.
# ffprobe arrives from its NuGet package as 0744 and publish keeps the mode;
# a+rX makes it (and the app) executable for the non-root runtime user.
RUN printf 'UpdateMethod=docker\nBranch=develop\nPackageVersion=%s-ash.%s\nPackageAuthor=[hartmanfrost](https://github.com/hartmanfrost/Radarr)\n' \
      "${RADARR_VERSION}" "$(echo "${SOURCE_COMMIT}" | cut -c1-7)" > /app/package_info \
    && chown -R root:root /app \
    && chmod -R a+rX /app \
    && mkdir -p /config \
    && chown 65534:65534 /config
USER 65534:65534
WORKDIR /config
VOLUME /config
EXPOSE 7878
ENTRYPOINT ["/usr/bin/catatonit", "--", "/app/bin/Radarr", "--nobrowser", "--data=/config"]
