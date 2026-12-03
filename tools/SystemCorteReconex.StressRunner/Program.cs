using System.Diagnostics;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Helpers;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.ValueObjects;
using SystemCorteReconex.Infrastructure.Persistence;
using SystemCorteReconex.Infrastructure.Routing;

const int PeriodoEstres = 999999;
const string NombreZonaEstres = "ZONA_ESTRES_17K_SCZ";
const int CantidadPuntos = 17_000;

var keepData = args.Contains("--keep", StringComparer.OrdinalIgnoreCase);
var cleanupOnly = args.Contains("--cleanup", StringComparer.OrdinalIgnoreCase);
var seedOnly = args.Contains("--seed-only", StringComparer.OrdinalIgnoreCase);

var repoRoot = BuscarRaizRepositorio();
var apiSettingsPath = Path.Combine(repoRoot, "src", "Backend.Api", "src", "Api", "appsettings.json");

var config = new ConfigurationBuilder()
    .AddJsonFile(apiSettingsPath, optional: false)
    .Build();

var connStr = config.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection no configurado.");

if (cleanupOnly)
{
    await LimpiarDatosEstresAsync(connStr);
    Console.WriteLine("Limpieza de carga 17k completada.");
    return 0;
}

using var loggerFactory = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Warning));
var ordenesRepo = new SqlServerOrdenesRepository(config);
var zonasRepo = new SqlServerZonasRepository(config);
var reportesRepo = new SqlServerReportesRepository(config);

var itineroOpts = Options.Create(new ItineroOptions
{
    OsmPbfPath = Path.Combine(repoRoot, "mapas", "bolivia-latest.osm.pbf"),
    RouterDbPath = Path.Combine(repoRoot, "mapas", "bolivia.routerdb"),
    VehicleProfile = "car",
    SnapRadiusMeters = 150.0,
    CompilarRouterDbSiNoExiste = false
});

var routingEngine = new ItineroRoutingEngine(
    itineroOpts,
    loggerFactory.CreateLogger<ItineroRoutingEngine>());

Console.WriteLine("=== SystemCorteReconex Fase 5: Prueba de Estrés (~17,000 puntos Santa Cruz) ===");
await LimpiarDatosEstresAsync(connStr);

// 1. Generar 17,000 órdenes con coordenadas urbanas reales en Santa Cruz de la Sierra
var ordenes = GenerarOrdenesSantaCruz(CantidadPuntos, PeriodoEstres);
var swBulk = Stopwatch.StartNew();
var resumen = await ordenesRepo.UpsertLoteOrdenesAsync(ordenes, CancellationToken.None);
swBulk.Stop();
Console.WriteLine($"[1/5] SqlBulkCopy + MERGE ({resumen.Insertados} insertados): {swBulk.ElapsedMilliseconds} ms");

if (seedOnly)
{
    Console.WriteLine("Modo --seed-only finalizado (datos conservados en Periodo=999999).");
    return 0;
}

// 2. Cargar bolivia.routerdb y ejecutar SnapLote de 17,000 coordenadas midiendo RAM
var proc = Process.GetCurrentProcess();
var gcBeforeMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
var wsBeforeMb = proc.WorkingSet64 / (1024.0 * 1024.0);

var swLoadGraph = Stopwatch.StartNew();
await routingEngine.InicializarAsync(CancellationToken.None);
swLoadGraph.Stop();

proc.Refresh();
var gcGraphMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
var wsGraphMb = proc.WorkingSet64 / (1024.0 * 1024.0);

var swSnap = Stopwatch.StartNew();
var pendientes = await ordenesRepo.ObtenerPendientesDeSnapAsync(CantidadPuntos, CancellationToken.None);
var snappedResultados = routingEngine.SnapLote(pendientes, 150.0);
var validosSnap = snappedResultados
    .Where(r => r.Snapped is not null)
    .Select(r => (r.OrdenId, r.Snapped!.Value))
    .ToList();
await ordenesRepo.ActualizarUbicacionesSnappedAsync(validosSnap, CancellationToken.None);
swSnap.Stop();

proc.Refresh();
var gcAfterMb = GC.GetTotalMemory(true) / (1024.0 * 1024.0);
var wsAfterMb = proc.WorkingSet64 / (1024.0 * 1024.0);

Console.WriteLine($"[2/5] Carga bolivia.routerdb: {swLoadGraph.ElapsedMilliseconds} ms | GC={gcGraphMb:F1} MB | WorkingSet={wsGraphMb:F1} MB (base {wsBeforeMb:F1} MB)");
Console.WriteLine($"[3/5] Itinero SnapLote 17k: {pendientes.Count} pts -> {validosSnap.Count} snapped en {swSnap.ElapsedMilliseconds} ms | GC={gcAfterMb:F1} MB | WorkingSet={wsAfterMb:F1} MB");

// 3. Crear zona polígono y ejecutar STIntersects espacial en SQL Server
const string geoJsonZona = """
    {
      "type": "Feature",
      "geometry": {
        "type": "Polygon",
        "coordinates": [[
          [-63.205, -17.805],
          [-63.155, -17.805],
          [-63.155, -17.755],
          [-63.205, -17.755],
          [-63.205, -17.805]
        ]]
      }
    }
    """;
var wkt = GeoJsonWktConverter.PolygonGeoJsonToWkt(geoJsonZona);
var zonaId = await zonasRepo.CrearZonaAsync(
    new GuardarZonaRequest(901, NombreZonaEstres, "Zona de estrés 17k SCZ", geoJsonZona, null),
    wkt,
    CancellationToken.None);

var swSpatial = Stopwatch.StartNew();
var asig = await zonasRepo.AsignarOrdenesPorPoligonoAsync(zonaId, null, CancellationToken.None);
swSpatial.Stop();
Console.WriteLine($"[4/5] SQL SPATIAL INDEX STIntersects (AsignarOrdenesPorPoligono): {asig?.OrdenesDentroPoligono ?? 0} órdenes dentro del polígono en {swSpatial.ElapsedMilliseconds} ms");

// 4. Medir consulta completa del mapa (17,000 marcadores para Blazor)
var swMapa = Stopwatch.StartNew();
var pins = await reportesRepo.ObtenerOrdenesMapaAsync(PeriodoEstres, null, null, null, null, CancellationToken.None);
swMapa.Stop();
Console.WriteLine($"[5/5] ObtenerOrdenesMapaAsync ({pins.Count} marcadores): {swMapa.ElapsedMilliseconds} ms");

if (!keepData)
{
    await LimpiarDatosEstresAsync(connStr);
    Console.WriteLine("Limpieza automática de registros de estrés ejecutada (Periodo=999999).");
}
else
{
    Console.WriteLine("Datos de estrés conservados (--keep) para inspección visual en Blazor.");
}

return 0;

static List<Orden> GenerarOrdenesSantaCruz(int count, int periodo)
{
    var list = new List<Orden>(count);
    var rnd = new Random(20261202);
    const double centerLat = -17.783327;
    const double centerLon = -63.182140;

    for (var i = 1; i <= count; i++)
    {
        var tipo = (i % 10 == 0) ? TipoOrden.Reconexion : TipoOrden.Corte;
        var latOffset = (rnd.NextDouble() - 0.5) * 0.11; // ~12 km N-S
        var lonOffset = (rnd.NextDouble() - 0.5) * 0.11; // ~12 km E-O

        list.Add(new Orden
        {
            TipoOrden = tipo,
            NumeroOrdenWs = 9_000_000 + i,
            CodigoSocio = 500_000 + i,
            CodigoRuta = 901 + (i % 50),
            Periodo = periodo,
            Medidor = $"MED-SCZ-{i}",
            ClienteNombre = $"Socio Prueba SCZ #{i}",
            Direccion = $"Anillo {1 + (i % 4)}, Radial {1 + (i % 27)} #{(i % 450) + 1}",
            DeudaReferencial = 85.50m + (i % 500),
            UbicacionOriginal = new Coordenada(
                Math.Round(centerLat + latOffset, 6),
                Math.Round(centerLon + lonOffset, 6)),
            Estado = EstadoOrden.Pendiente,
            Prioridad = tipo == TipoOrden.Reconexion ? PrioridadOrden.Alta : PrioridadOrden.Normal
        });
    }

    return list;
}

static async Task LimpiarDatosEstresAsync(string connStr)
{
    const string sql = """
        UPDATE dbo.Ordenes
        SET ZonaId = NULL
        WHERE ZonaId IN (SELECT ZonaId FROM dbo.Zonas WHERE Nombre = @NombreZona);

        DELETE FROM dbo.AuditoriaQR
        WHERE OrdenId IN (SELECT OrdenId FROM dbo.Ordenes WHERE Periodo = @Periodo);

        DELETE FROM dbo.Ordenes WHERE Periodo = @Periodo;
        DELETE FROM dbo.Zonas WHERE Nombre = @NombreZona;
        """;

    await using var conn = new SqlConnection(connStr);
    await conn.ExecuteAsync(sql, new { Periodo = PeriodoEstres, NombreZona = NombreZonaEstres }, commandTimeout: 120);
}

static string BuscarRaizRepositorio()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        if (Directory.Exists(Path.Combine(dir.FullName, "mapas")))
        {
            return dir.FullName;
        }
        dir = dir.Parent;
    }

    dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        if (Directory.Exists(Path.Combine(dir.FullName, "mapas")))
        {
            return dir.FullName;
        }
        dir = dir.Parent;
    }

    throw new DirectoryNotFoundException("No se ubicó la raíz del repositorio con carpeta mapas/.");
}
