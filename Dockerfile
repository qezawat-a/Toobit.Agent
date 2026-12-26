# syntax=docker/dockerfile:1

# Build stage: restore first so source-only changes reuse the NuGet layer.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY Toobit.Agent.sln ./
COPY src/Toobit.Agent.Core/Toobit.Agent.Core.csproj src/Toobit.Agent.Core/
COPY src/Toobit.Agent.Exchange/Toobit.Agent.Exchange.csproj src/Toobit.Agent.Exchange/
COPY src/Toobit.Agent.Mcp/Toobit.Agent.Mcp.csproj src/Toobit.Agent.Mcp/
COPY src/Toobit.Agent.Brain/Toobit.Agent.Brain.csproj src/Toobit.Agent.Brain/
COPY src/Toobit.Agent.Host/Toobit.Agent.Host.csproj src/Toobit.Agent.Host/
COPY src/Toobit.Agent.Web/Toobit.Agent.Web.csproj src/Toobit.Agent.Web/
RUN dotnet restore Toobit.Agent.sln

COPY . .
RUN dotnet publish src/Toobit.Agent.Host/Toobit.Agent.Host.csproj \
    -c Release --no-restore -o /app/publish /p:UseAppHost=false

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app
ENV HOME=/root \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
COPY --from=build /app/publish ./
ENTRYPOINT ["dotnet", "Toobit.Agent.Host.dll"]
