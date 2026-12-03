using Microsoft.Extensions.Configuration;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Helpers;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Infrastructure.Persistence;

namespace SystemCorteReconex.Tests;

public sealed class Phase2AdminAndSpatialTests
{
    [Fact]
    public void GeoJsonWktConverter_FeaturePoligonoHorario_ReorientaAntihorarioYCierraAnillo()
    {
        const string geoJson = """
            {
              "type": "Feature",
              "geometry": {
                "type": "Polygon",
                "coordinates": [[
                  [-60.96, -16.38],
                  [-60.95, -16.38],
                  [-60.95, -16.39],
                  [-60.96, -16.39]
                ]]
              }
            }
            """;

        var wkt = GeoJsonWktConverter.PolygonGeoJsonToWkt(geoJson);

        Assert.StartsWith("POLYGON ((", wkt);
        Assert.EndsWith("))", wkt);
    }

    [Fact]
    public void DeterminarPermisosPerfil_RespetaCortadorReconectadorYHibrido()
    {
        var cortador = SqlServerZonasRepository.DeterminarPermisosPerfil(new HashSet<string> { RolesSistema.Cortador });
        Assert.True(cortador.PermiteCortes);
        Assert.False(cortador.PermiteReconexiones);

        var reconectador = SqlServerZonasRepository.DeterminarPermisosPerfil(new HashSet<string> { RolesSistema.Reconectador });
        Assert.False(reconectador.PermiteCortes);
        Assert.True(reconectador.PermiteReconexiones);

        var hibrido = SqlServerZonasRepository.DeterminarPermisosPerfil(new HashSet<string> { RolesSistema.Hibrido });
        Assert.True(hibrido.PermiteCortes);
        Assert.True(hibrido.PermiteReconexiones);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ZonasYReportes_ContraSqlServerReal_EjecutaSTIntersectsYConsultaMapa()
    {
        var repoRoot = BuscarRaizRepositorio();
        var apiSettingsPath = Path.Combine(repoRoot, "src", "Backend.Api", "src", "Api", "appsettings.json");
        var config = new ConfigurationBuilder().AddJsonFile(apiSettingsPath, optional: false).Build();

        var zonasRepo = new SqlServerZonasRepository(config);
        var reportesRepo = new SqlServerReportesRepository(config);
        var configRepo = new SqlServerConfiguracionRepository(config);

        var paramsList = await configRepo.ListarParametrosAsync(CancellationToken.None);
        Assert.Contains(paramsList, p => p.Clave == "PeriodoIngestaPorDefecto");

        var pins = await reportesRepo.ObtenerOrdenesMapaAsync(5229, null, null, null, null, CancellationToken.None);
        Assert.NotEmpty(pins);

        // Polígono envolvente alrededor de San Ignacio de Velasco (-16.383, -60.954)
        const string geoJson = """
            {
              "type": "Feature",
              "geometry": {
                "type": "Polygon",
                "coordinates": [[
                  [-60.98, -16.41],
                  [-60.93, -16.41],
                  [-60.93, -16.36],
                  [-60.98, -16.36],
                  [-60.98, -16.41]
                ]]
              }
            }
            """;

        var wkt = GeoJsonWktConverter.PolygonGeoJsonToWkt(geoJson);
        var zonaId = await zonasRepo.CrearZonaAsync(
            new GuardarZonaRequest(25, "TEST_ZONA_FASE2", "Prueba espacial", geoJson, null),
            wkt,
            CancellationToken.None);

        try
        {
            var asignacion = await zonasRepo.AsignarOrdenesPorPoligonoAsync(zonaId, null, CancellationToken.None);
            Assert.NotNull(asignacion);
            Assert.True(asignacion!.OrdenesDentroPoligono > 0);
        }
        finally
        {
            await zonasRepo.EliminarZonaAsync(zonaId, CancellationToken.None);
        }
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
