# syntax=docker/dockerfile:1
# Needs the patched Firely packages: run DotNet/MeasureEvalFirely/FirelySdk/build-packages.ps1 first.

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-amd64 AS base
# curl is for the compose health checks.
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
USER 1654
WORKDIR /app
ENV \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    LC_ALL=en_US.UTF-8 \
    LANG=en_US.UTF-8

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    NUGET_XMLDOC_MODE=skip
WORKDIR /src
COPY ["Directory.Packages.props", "./"]
COPY ["DotNet/Shared/Shared.csproj", "DotNet/Shared/"]
COPY ["DotNet/Link.Authorization/Link.Authorization.csproj", "DotNet/Link.Authorization/"]
COPY ["DotNet/LinkSdk/LinkSdk.csproj", "DotNet/LinkSdk/"]
COPY ["DotNet/MeasureEvalFirely.Data/MeasureEvalFirely.Data.csproj", "DotNet/MeasureEvalFirely.Data/"]
COPY ["DotNet/MeasureEvalFirely/MeasureEvalFirely.csproj", "DotNet/MeasureEvalFirely/"]
COPY ["DotNet/MeasureEvalFirely/FirelySdk/", "DotNet/MeasureEvalFirely/FirelySdk/"]
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet restore "DotNet/MeasureEvalFirely/MeasureEvalFirely.csproj" /p:RestorePackagesWithLockFile=false

COPY ["DotNet/Shared/", "DotNet/Shared/"]
COPY ["DotNet/Link.Authorization/", "DotNet/Link.Authorization/"]
COPY ["DotNet/LinkSdk/", "DotNet/LinkSdk/"]
COPY ["DotNet/MeasureEvalFirely.Data/", "DotNet/MeasureEvalFirely.Data/"]
COPY ["DotNet/MeasureEvalFirely/", "DotNet/MeasureEvalFirely/"]

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
WORKDIR "/src/DotNet/MeasureEvalFirely"
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet publish "MeasureEvalFirely.csproj" -c "$BUILD_CONFIGURATION" -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "MeasureEvalFirely.dll"]
