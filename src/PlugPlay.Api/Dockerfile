# Built from the repository root, because central package management and the shared build
# properties live there:
#
#   docker build -f src/PlugPlay.Api/Dockerfile .
#
# Compose does that for you.

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# The props files and the manifest first, so that restore is cached and only re-runs when
# a dependency changes rather than on every edit to a .cs file.
COPY global.json NuGet.config Directory.Build.props Directory.Packages.props ./
COPY src/PlugPlay.Domain/PlugPlay.Domain.csproj src/PlugPlay.Domain/
COPY src/PlugPlay.Infrastructure/PlugPlay.Infrastructure.csproj src/PlugPlay.Infrastructure/
COPY src/PlugPlay.Api/PlugPlay.Api.csproj src/PlugPlay.Api/
RUN dotnet restore src/PlugPlay.Api/PlugPlay.Api.csproj

COPY src/PlugPlay.Domain/ src/PlugPlay.Domain/
COPY src/PlugPlay.Infrastructure/ src/PlugPlay.Infrastructure/
COPY src/PlugPlay.Api/ src/PlugPlay.Api/
RUN dotnet publish src/PlugPlay.Api/PlugPlay.Api.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

# Development, because the seeder refuses to run outside it and this image exists to be
# demonstrated rather than deployed. Said here rather than in Compose so that nobody picks
# the image up and is surprised by what it does.
ENV ASPNETCORE_ENVIRONMENT=Development
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "PlugPlay.Api.dll"]
