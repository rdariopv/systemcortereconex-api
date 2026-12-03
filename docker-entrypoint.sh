#!/bin/sh
set -e

if [ -n "$ITINERO_ROUTERDB_URL" ] && [ ! -f "$Itinero__RouterDbPath" ]; then
  echo "Descargando bolivia.routerdb desde ITINERO_ROUTERDB_URL..."
  curl -fsSL "$ITINERO_ROUTERDB_URL" -o "$Itinero__RouterDbPath" || echo "Advertencia: no se pudo descargar routerdb."
fi

export ASPNETCORE_URLS="http://0.0.0.0:${PORT:-8080}"
exec dotnet SystemCorteReconex.Api.dll
