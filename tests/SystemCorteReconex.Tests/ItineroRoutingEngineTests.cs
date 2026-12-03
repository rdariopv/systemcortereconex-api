using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.ValueObjects;
using SystemCorteReconex.Infrastructure.Routing;

namespace SystemCorteReconex.Tests;

public sealed class ItineroRoutingEngineTests
{
    [Fact]
    public async Task InicializarYSnapToRoad_ConMapaBolivia_ResuelveCoordenadaEnSantaCruz()
    {
        var repoRoot = BuscarRaizRepositorio();
        var pbfPath = Path.Combine(repoRoot, "mapas", "bolivia-latest.osm.pbf");
        var routerDbPath = Path.Combine(repoRoot, "mapas", "bolivia.routerdb");

        Assert.True(File.Exists(pbfPath), $"No se encontró el mapa OSM descargado en {pbfPath}");

        var engine = new ItineroRoutingEngine(
            Options.Create(new ItineroOptions
            {
                OsmPbfPath = pbfPath,
                RouterDbPath = routerDbPath,
                VehicleProfile = "car",
                SnapRadiusMeters = 300,
                CompilarRouterDbSiNoExiste = true
            }),
            NullLogger<ItineroRoutingEngine>.Instance);

        await engine.InicializarAsync(CancellationToken.None);

        Assert.True(engine.EstaListo);
        Assert.True(File.Exists(routerDbPath));

        // Plaza 24 de Septiembre y 2do Anillo Norte (Santa Cruz de la Sierra, Bolivia)
        var p1 = new Coordenada(-17.783327, -63.182140);
        var p2 = new Coordenada(-17.768900, -63.182500);

        var snap = engine.SnapToRoad(p1, 300);
        Assert.True(snap.Exitoso);
        Assert.NotNull(snap.UbicacionSnapped);
        Assert.True(snap.UbicacionSnapped!.Value.EstaEnBolivia());

        var ruta = engine.CalcularRutaBase([p1, p2]);
        Assert.True(ruta.Exitoso);
        Assert.True(ruta.DistanciaTotalMetros > 0);
        Assert.NotEmpty(ruta.Geometria);
    }

    private static string BuscarRaizRepositorio()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var pbf = Path.Combine(dir.FullName, "mapas", "bolivia-latest.osm.pbf");
            if (File.Exists(pbf))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("No se ubicó el directorio mapas/ del repositorio.");
    }
}
