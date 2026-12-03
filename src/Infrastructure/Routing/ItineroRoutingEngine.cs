using Itinero;
using Itinero.IO.Osm;
using Itinero.LocalGeo;
using Itinero.Osm.Vehicles;
using Itinero.Profiles;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;
using DomainCoord = SystemCorteReconex.Domain.ValueObjects.Coordenada;
using ItineroCoord = Itinero.LocalGeo.Coordinate;

namespace SystemCorteReconex.Infrastructure.Routing;

/// <summary>
/// Motor local de enrutamiento y snap-to-road basado en Itinero sobre bolivia-latest.osm.pbf / bolivia.routerdb.
/// </summary>
public sealed class ItineroRoutingEngine : IRoutingEngine
{
    private readonly ItineroOptions _options;
    private readonly ILogger<ItineroRoutingEngine> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    private RouterDb? _routerDb;
    private Router? _router;
    private Profile? _profile;

    public ItineroRoutingEngine(
        IOptions<ItineroOptions> options,
        ILogger<ItineroRoutingEngine> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public bool EstaListo => _router is not null && _routerDb is not null && _profile is not null;

    public async Task InicializarAsync(CancellationToken ct)
    {
        if (EstaListo)
        {
            return;
        }

        await _initLock.WaitAsync(ct);
        try
        {
            if (EstaListo)
            {
                return;
            }

            var routerDbPath = ResolverRuta(_options.RouterDbPath);
            var osmPbfPath = ResolverRuta(_options.OsmPbfPath);

            if (File.Exists(routerDbPath))
            {
                _logger.LogInformation("Cargando grafo Itinero compilado desde {RouterDbPath}...", routerDbPath);
                await using var stream = File.OpenRead(routerDbPath);
                _routerDb = RouterDb.Deserialize(stream);
            }
            else if (_options.CompilarRouterDbSiNoExiste && File.Exists(osmPbfPath))
            {
                _logger.LogInformation("Compilando {OsmPbfPath} hacia {RouterDbPath} con Itinero...", osmPbfPath, routerDbPath);
                var db = new RouterDb();
                var vehicle = ObtenerVehiculo(_options.VehicleProfile);
                await Task.Run(() =>
                {
                    using var osmStream = File.OpenRead(osmPbfPath);
                    db.LoadOsmData(osmStream, vehicle);

                    var dir = Path.GetDirectoryName(routerDbPath);
                    if (!string.IsNullOrWhiteSpace(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    using var outStream = File.Create(routerDbPath);
                    db.Serialize(outStream);
                }, ct);

                _routerDb = db;
                _logger.LogInformation("Grafo bolivia.routerdb compilado exitosamente en {RouterDbPath}.", routerDbPath);
            }
            else
            {
                _logger.LogWarning(
                    "No se encontró bolivia.routerdb ({RouterDbPath}) ni bolivia-latest.osm.pbf ({OsmPbfPath}).",
                    routerDbPath,
                    osmPbfPath);
                return;
            }

            _profile = ObtenerPerfil(_options.VehicleProfile);
            _router = new Router(_routerDb);
        }
        finally
        {
            _initLock.Release();
        }
    }

    public ResultadoSnap SnapToRoad(DomainCoord origen, double radioBusquedaMetros = 150)
    {
        if (!EstaListo || !origen.EsGeograficamenteValida())
        {
            return new ResultadoSnap(false, null, 0f);
        }

        var resolved = _router!.TryResolve(_profile!, (float)origen.Latitud, (float)origen.Longitud, (float)radioBusquedaMetros);
        if (resolved.IsError)
        {
            return new ResultadoSnap(false, null, 0f);
        }

        var networkCoord = resolved.Value.LocationOnNetwork(_routerDb!);
        var distancia = ItineroCoord.DistanceEstimateInMeter(
            new ItineroCoord((float)origen.Latitud, (float)origen.Longitud),
            networkCoord);

        return new ResultadoSnap(
            true,
            new DomainCoord(Math.Round(networkCoord.Latitude, 6), Math.Round(networkCoord.Longitude, 6)),
            distancia);
    }

    public IReadOnlyList<(long OrdenId, DomainCoord? Snapped, float DistanciaMetros)> SnapLote(
        IReadOnlyCollection<(long OrdenId, DomainCoord Origen)> puntos,
        double radioBusquedaMetros = 150)
    {
        if (!EstaListo || puntos.Count == 0)
        {
            return Array.Empty<(long, DomainCoord?, float)>();
        }

        var resultados = new (long OrdenId, DomainCoord? Snapped, float DistanciaMetros)[puntos.Count];
        var array = puntos.ToArray();

        Parallel.For(0, array.Length, i =>
        {
            var (ordenId, origen) = array[i];
            var snap = SnapToRoad(origen, radioBusquedaMetros);
            resultados[i] = (ordenId, snap.UbicacionSnapped, snap.DistanciaMetros);
        });

        return resultados;
    }

    public ResultadoRutaBase CalcularRutaBase(IReadOnlyList<DomainCoord> puntos)
    {
        if (!EstaListo || puntos.Count < 2)
        {
            return new ResultadoRutaBase(false, 0f, 0f, Array.Empty<DomainCoord>());
        }

        var searchRadius = (float)Math.Max(_options.SnapRadiusMeters, 350.0);
        var resolvedNodes = new List<(DomainCoord Raw, RouterPoint? Point)>(puntos.Count);
        foreach (var p in puntos)
        {
            var res = _router!.TryResolve(_profile!, (float)p.Latitud, (float)p.Longitud, searchRadius);
            resolvedNodes.Add((p, res.IsError ? null : res.Value));
        }

        var shapeTotal = new List<DomainCoord>();
        var totalDistance = 0f;
        var totalTime = 0f;
        var segmentosResueltos = 0;

        for (var i = 0; i < resolvedNodes.Count - 1; i++)
        {
            var (rawA, ptA) = resolvedNodes[i];
            var (rawB, ptB) = resolvedNodes[i + 1];

            IReadOnlyList<DomainCoord>? legShape = null;

            if (ptA is not null && ptB is not null)
            {
                (legShape, var dist, var time) = IntentarCalcularTramo(ptA, ptB);
                if (legShape is not null)
                {
                    totalDistance += dist;
                    totalTime += time;
                    segmentosResueltos++;
                }
            }

            // Si un punto cayó sobre un segmento desconectado/isla en OSM, buscar vía conectada vecina
            if (legShape is null)
            {
                var candidatosA = ptA is not null
                    ? new[] { ptA }.Concat(BuscarPuntosCercanos(rawA, searchRadius)).ToList()
                    : BuscarPuntosCercanos(rawA, searchRadius);
                var candidatosB = ptB is not null
                    ? new[] { ptB }.Concat(BuscarPuntosCercanos(rawB, searchRadius)).ToList()
                    : BuscarPuntosCercanos(rawB, searchRadius);

                foreach (var ca in candidatosA.Take(5))
                {
                    foreach (var cb in candidatosB.Take(5))
                    {
                        var (shapeFound, dist, time) = IntentarCalcularTramo(ca, cb);
                        if (shapeFound is not null)
                        {
                            legShape = shapeFound;
                            totalDistance += dist;
                            totalTime += time;
                            segmentosResueltos++;
                            resolvedNodes[i] = (rawA, ca);
                            resolvedNodes[i + 1] = (rawB, cb);
                            break;
                        }
                    }
                    if (legShape is not null) break;
                }
            }

            if (legShape is null)
            {
                legShape = new[] { rawA, rawB };
                totalDistance += ItineroCoord.DistanceEstimateInMeter(
                    new ItineroCoord((float)rawA.Latitud, (float)rawA.Longitud),
                    new ItineroCoord((float)rawB.Latitud, (float)rawB.Longitud));
            }

            if (shapeTotal.Count == 0)
            {
                shapeTotal.AddRange(legShape);
            }
            else
            {
                shapeTotal.AddRange(legShape.Skip(1));
            }
        }

        var exitoso = shapeTotal.Count >= 2 && segmentosResueltos > 0;
        return new ResultadoRutaBase(exitoso, totalDistance, totalTime, shapeTotal);
    }

    private (IReadOnlyList<DomainCoord>? Shape, float Distance, float Time) IntentarCalcularTramo(
        RouterPoint ptA,
        RouterPoint ptB)
    {
        var forward = _router!.TryCalculate(_profile!, ptA, ptB);
        if (!forward.IsError && forward.Value.Shape is { Length: >= 2 })
        {
            var pts = forward.Value.Shape.Select(c => new DomainCoord(c.Latitude, c.Longitude)).ToList();
            return (pts, forward.Value.TotalDistance, forward.Value.TotalTime);
        }

        // Si un tramo cae en vía de un solo sentido en contra, intentar sentido inverso para conservar traza de calle
        var reverse = _router.TryCalculate(_profile!, ptB, ptA);
        if (!reverse.IsError && reverse.Value.Shape is { Length: >= 2 })
        {
            var pts = Enumerable.Reverse(reverse.Value.Shape).Select(c => new DomainCoord(c.Latitude, c.Longitude)).ToList();
            return (pts, reverse.Value.TotalDistance, reverse.Value.TotalTime);
        }

        return (null, 0f, 0f);
    }

    private List<RouterPoint> BuscarPuntosCercanos(DomainCoord origen, float searchRadius)
    {
        var lista = new List<RouterPoint>();
        var cosLat = Math.Max(0.2, Math.Cos(origen.Latitud * Math.PI / 180.0));
        double[] radios = [60.0, 140.0, 240.0];

        foreach (var r in radios)
        {
            for (var k = 0; k < 8; k++)
            {
                var ang = k * (Math.PI / 4.0);
                var lat = (float)(origen.Latitud + (r * Math.Cos(ang)) / 111_320.0);
                var lon = (float)(origen.Longitud + (r * Math.Sin(ang)) / (111_320.0 * cosLat));
                var res = _router!.TryResolve(_profile!, lat, lon, searchRadius);
                if (!res.IsError && lista.All(x => x.EdgeId != res.Value.EdgeId))
                {
                    lista.Add(res.Value);
                }
            }
        }

        return lista;
    }

    private static Itinero.Profiles.Vehicle ObtenerVehiculo(string profileName) =>
        profileName.Equals("pedestrian", StringComparison.OrdinalIgnoreCase)
            ? Itinero.Osm.Vehicles.Vehicle.Pedestrian
            : Itinero.Osm.Vehicles.Vehicle.Car;

    private static Profile ObtenerPerfil(string profileName) =>
        profileName.Equals("pedestrian", StringComparison.OrdinalIgnoreCase)
            ? Itinero.Osm.Vehicles.Vehicle.Pedestrian.Fastest()
            : Itinero.Osm.Vehicles.Vehicle.Car.Fastest();

    private static string ResolverRuta(string path)
    {
        if (Path.IsPathRooted(path))
        {
            return path;
        }

        var local = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), path));
        if (File.Exists(local))
        {
            return local;
        }

        // Subir hasta la raíz del repositorio si se ejecuta desde src/Backend.Api/src/Api
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, path);
            if (File.Exists(candidate) || Directory.Exists(Path.GetDirectoryName(candidate)))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return local;
    }
}
