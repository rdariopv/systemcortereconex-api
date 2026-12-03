using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Application.Services;
using SystemCorteReconex.Infrastructure.Persistence;
using SystemCorteReconex.Infrastructure.Routing;
using SystemCorteReconex.Infrastructure.SoapClient;

namespace SystemCorteReconex.Tests;

public sealed class LiveWsBsIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task IngestaReal_W2CorteReporteParaCortesSIG_Ruta25Periodo5229_PersisteYHaceSnapToRoad()
    {
        var repoRoot = BuscarRaizRepositorio();
        var apiSettingsPath = Path.Combine(repoRoot, "src", "Backend.Api", "src", "Api", "appsettings.json");

        var config = new ConfigurationBuilder()
            .AddJsonFile(apiSettingsPath, optional: false)
            .Build();

        var soapOptions = config.GetSection(SoapInstitutionalOptions.SectionName).Get<SoapInstitutionalOptions>()
            ?? new SoapInstitutionalOptions();

        var itineroOptions = new ItineroOptions
        {
            OsmPbfPath = Path.Combine(repoRoot, "mapas", "bolivia-latest.osm.pbf"),
            RouterDbPath = Path.Combine(repoRoot, "mapas", "bolivia.routerdb"),
            VehicleProfile = "car",
            SnapRadiusMeters = 300,
            CompilarRouterDbSiNoExiste = false
        };

        var soapClient = new WsBsSoapClient(
            Options.Create(soapOptions),
            NullLogger<WsBsSoapClient>.Instance);

        var puntos = await soapClient.ObtenerPuntosCorteSigAsync(25, 0, 5229, CancellationToken.None);
        Assert.NotEmpty(puntos);
        Assert.Contains(puntos, p => p.Ubicacion.EstaEnBolivia());

        var repo = new SqlServerOrdenesRepository(config);
        var routing = new ItineroRoutingEngine(
            Options.Create(itineroOptions),
            NullLogger<ItineroRoutingEngine>.Instance);

        var snapService = new SnapToRoadService(
            routing,
            repo,
            Options.Create(itineroOptions),
            NullLogger<SnapToRoadService>.Instance);

        var ingestaService = new IngestaCortesService(
            soapClient,
            repo,
            snapService,
            Options.Create(soapOptions),
            NullLogger<IngestaCortesService>.Instance);

        var resumen = await ingestaService.EjecutarIngestaAsync(
            new IngestaCortesRequest(25, 0, 5229, EjecutarSnapToRoad: true),
            CancellationToken.None);

        Assert.Equal("W2Corte_ReporteParaCortesSIG", resumen.WebMethodInvocado);
        Assert.True(resumen.TotalRecibidosWs > 0);
        Assert.True(resumen.ValidosGeograficamente > 0);
        Assert.True(resumen.Insertados + resumen.Actualizados > 0);
    }

    private static string BuscarRaizRepositorio()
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
        throw new DirectoryNotFoundException("No se ubicó la raíz del repositorio.");
    }
}
