# syntax=docker/dockerfile:1.7
# One image: the .NET API serves the built React app. Postgres runs as its own container.

# ---------- client: build the React app
# The result is plain HTML, JS and CSS, the same for every CPU, so build it once on the build machine.
# Under ARM emulation it was slow, and npm could skip an optional package and break a release.
FROM --platform=$BUILDPLATFORM node:26-alpine AS client
WORKDIR /client
COPY src/client/package.json src/client/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY src/client/ ./
RUN npm run build

# ---------- server: restore (cached by csproj), then publish
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS server
# CI passes the release version (or 1.2.3-ci.N+sha); shown at /api/health and on the home page.
ARG APP_VERSION=
WORKDIR /src
COPY global.json NorthPole.sln Directory.Build.props ./
COPY src/server/NorthPole.Core/NorthPole.Core.csproj src/server/NorthPole.Core/
COPY src/server/NorthPole.Data/NorthPole.Data.csproj src/server/NorthPole.Data/
COPY src/server/NorthPole.Api/NorthPole.Api.csproj src/server/NorthPole.Api/
RUN dotnet restore src/server/NorthPole.Api/NorthPole.Api.csproj
COPY src/server/ src/server/
RUN dotnet publish src/server/NorthPole.Api/NorthPole.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false \
    ${APP_VERSION:+/p:InformationalVersion=$APP_VERSION}

# An empty keys folder, made here because the runtime image has no shell to run mkdir.
RUN mkdir -p /keys

# ---------- runtime
# Chiseled: no shell, package manager or root user, so far fewer packages for scanners to flag (#198).
# "-extra" adds ICU and tzdata: answer matching normalises accents, and TZ picks the edition's day.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DataProtection__KeysPath=/app/keys \
    DOTNET_gcServer=0
COPY --from=server /app ./
COPY --from=client /client/dist ./wwwroot
# Keys volume must be writable by the non-root "app" user (UID 1654, the same as the previous image,
# so existing volumes keep working).
COPY --from=server --chown=1654:1654 /keys /app/keys
USER 1654
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=10s --start-period=40s --retries=3 CMD ["dotnet", "NorthPole.Api.dll", "healthcheck"]
ENTRYPOINT ["dotnet", "NorthPole.Api.dll"]
