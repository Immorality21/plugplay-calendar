# Built from the repository root:
#
#   docker build -f src/PlugPlay.DemoSite/Dockerfile .
#
# Compose does that for you.

# ---- The widget bundle, which Vite builds and MSBuild only copies ---------------------
FROM node:22-alpine AS widget
WORKDIR /widget
COPY src/PlugPlay.Widget/package.json src/PlugPlay.Widget/package-lock.json ./
RUN npm ci
COPY src/PlugPlay.Widget/ ./
RUN npm run build

# ---- The application ------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY global.json NuGet.config Directory.Build.props Directory.Packages.props ./
COPY src/PlugPlay.DemoSite/PlugPlay.DemoSite.csproj src/PlugPlay.DemoSite/
RUN dotnet restore src/PlugPlay.DemoSite/PlugPlay.DemoSite.csproj

COPY src/PlugPlay.DemoSite/ src/PlugPlay.DemoSite/
COPY --from=widget /widget/dist/w.js src/PlugPlay.DemoSite/wwwroot/w.js
RUN dotnet publish src/PlugPlay.DemoSite/PlugPlay.DemoSite.csproj -c Release --no-restore -o /app

# ---- Runtime, which needs a browser as well as a runtime -------------------------------
#
# Preview drives headless Chromium, which needs both the browser and a long list of system
# libraries underneath it. Microsoft's Playwright image already has every one of them, for
# the exact Playwright version the package is pinned to, on both amd64 and arm64.
#
# What it does not have is .NET 11: it ships 10. So the ASP.NET 11 runtime goes on top.
# The other way round, starting from a .NET 11 image, means maintaining Chromium's
# dependency list by hand and keeping it in step with Ubuntu, which is the part that
# quietly rots.
FROM mcr.microsoft.com/playwright/dotnet:v1.66.1-noble AS runtime

ENV DOTNET_ROOT=/usr/share/dotnet11
ENV PATH="${DOTNET_ROOT}:${PATH}"

RUN curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh \
    && chmod +x /tmp/dotnet-install.sh \
    && /tmp/dotnet-install.sh --channel 11.0 --runtime aspnetcore --install-dir "${DOTNET_ROOT}" \
    && rm /tmp/dotnet-install.sh \
    && dotnet --list-runtimes

WORKDIR /app
COPY --from=build /app ./

ENV ASPNETCORE_ENVIRONMENT=Development
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "PlugPlay.DemoSite.dll"]
