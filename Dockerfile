FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl ca-certificates gzip && rm -rf /var/lib/apt/lists/*
RUN mkdir -p /app/mapas /app/uploads/evidencias

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/Domain/SystemCorteReconex.Domain.csproj src/Domain/
COPY src/Application/SystemCorteReconex.Application.csproj src/Application/
COPY src/Infrastructure/SystemCorteReconex.Infrastructure.csproj src/Infrastructure/
COPY src/Api/SystemCorteReconex.Api.csproj src/Api/
RUN dotnet restore src/Api/SystemCorteReconex.Api.csproj
COPY src/ src/
RUN dotnet publish src/Api/SystemCorteReconex.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=build /app/publish .
COPY mapas/bolivia.routerdb.gz /app/mapas/bolivia.routerdb.gz
RUN gzip -df /app/mapas/bolivia.routerdb.gz
COPY docker-entrypoint.sh /app/docker-entrypoint.sh
RUN sed -i 's/\r$//' /app/docker-entrypoint.sh && chmod +x /app/docker-entrypoint.sh

ENV ASPNETCORE_ENVIRONMENT=Production
ENV DOTNET_gcServer=0
ENV DOTNET_GCHeapHardLimit=0x19000000
ENV Itinero__RouterDbPath=/app/mapas/bolivia.routerdb
ENV Itinero__OsmPbfPath=/app/mapas/bolivia-latest.osm.pbf
ENV Itinero__CompilarRouterDbSiNoExiste=false
ENV Storage__EvidenciasPath=/app/uploads/evidencias

EXPOSE 8080
ENTRYPOINT ["/app/docker-entrypoint.sh"]
