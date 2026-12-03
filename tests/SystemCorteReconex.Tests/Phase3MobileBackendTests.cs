using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Api.Controllers;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Application.Services;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Tests;

public sealed class Phase3MobileBackendTests
{
    [Fact]
    public async Task ConfiguracionMovil_RetornaParametrosOperativosDesdeRepositorio()
    {
        var controller = new ConfiguracionController(new FakeConfigRepo());
        var result = await controller.ObtenerConfiguracionMovil(CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var dto = Assert.IsType<ConfiguracionMovilDto>(ok.Value);
        Assert.Equal(50, dto.RadioGeocercaMetros);
        Assert.Equal(180, dto.IntervaloDeltaSyncSegundos);
    }

    [Fact]
    public async Task SubirFotoEvidencia_GuardaArchivoYRetornaRuta()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"scr_ev_{Guid.NewGuid():N}");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:EvidenciasPath"] = tempDir
            })
            .Build();

        try
        {
            var controller = new OrdenesController(
                new ValidacionQrJustInTimeService(
                    new DummySoap(),
                    new DummyOrdenesRepo(),
                    NullLogger<ValidacionQrJustInTimeService>.Instance),
                new DummyOrdenesRepo(),
                new DummyReportesRepo(),
                config);

            var bytes = Encoding.UTF8.GetBytes("fake-jpeg-bytes");
            await using var ms = new MemoryStream(bytes);
            IFormFile file = new FormFile(ms, 0, bytes.Length, "archivo", "foto.jpg");

            var actionResult = await controller.SubirFotoEvidencia(55, file, CancellationToken.None);
            var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
            var payload = Assert.IsType<FotoSubidaResponse>(ok.Value);

            Assert.StartsWith("uploads/evidencias/orden_55_", payload.FotoRuta);
            Assert.True(Directory.GetFiles(tempDir).Length == 1);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class FakeConfigRepo : IRepositorioConfiguracion
    {
        public Task<IReadOnlyList<ParametroOperacionDto>> ListarParametrosAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ParametroOperacionDto>>(Array.Empty<ParametroOperacionDto>());

        public Task<string?> ObtenerValorAsync(string clave, CancellationToken ct) => Task.FromResult<string?>(clave switch
        {
            "RadioGeocercaMetros" => "50",
            "IntervaloDeltaSyncSegundos" => "180",
            _ => null
        });

        public Task<int> ActualizarParametrosAsync(IReadOnlyList<ParametroUpdateItem> parametros, CancellationToken ct) =>
            Task.FromResult(0);
    }

    private sealed class DummySoap : ISoapInstitucionalClient
    {
        public Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerPuntosCorteSigAsync(int codigoRuta, int codigoSocio, int periodo, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenIngestaWsDto>>(Array.Empty<OrdenIngestaWsDto>());
        public Task<ResultadoValidacionPagoWsDto> VerificarPagoJustInTimeAsync(int codigoSocio, int numeroOrden, CancellationToken ct) =>
            Task.FromResult(new ResultadoValidacionPagoWsDto(false, 0m, "TEST", null, null));
        public Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerReconexionesAsync(int codigoRuta, int codigoSocio, int periodo, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenIngestaWsDto>>(Array.Empty<OrdenIngestaWsDto>());
    }

    private sealed class DummyOrdenesRepo : IRepositorioOrdenes
    {
        public Task<ResumenUpsertOrdenes> UpsertLoteOrdenesAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct) => Task.FromResult(new ResumenUpsertOrdenes(0, 0, 0));
        public Task<IReadOnlyList<(long OrdenId, Coordenada Origen)>> ObtenerPendientesDeSnapAsync(int maxRegistros, CancellationToken ct) => Task.FromResult<IReadOnlyList<(long, Coordenada)>>(Array.Empty<(long, Coordenada)>());
        public Task ActualizarUbicacionesSnappedAsync(IReadOnlyCollection<(long OrdenId, Coordenada Snapped)> actualizados, CancellationToken ct) => Task.CompletedTask;
        public Task<Orden?> ObtenerPorIdAsync(long ordenId, CancellationToken ct) => Task.FromResult<Orden?>(null);
        public Task MarcarCanceladoPorPagoAsync(long ordenId, CancellationToken ct) => Task.CompletedTask;
        public Task RegistrarAuditoriaQrAsync(AuditoriaQr auditoria, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<OrdenParaValidacionDelta>> ObtenerOrdenesActivasParaDeltaAsync(TipoOrden tipoOrden, int maxRegistros, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenParaValidacionDelta>>(Array.Empty<OrdenParaValidacionDelta>());
        public Task<IReadOnlyList<OrdenDeltaItem>> ObtenerDeltaSyncAsync(DateTime desdeUtc, int? personaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenDeltaItem>>(Array.Empty<OrdenDeltaItem>());
        public Task<IReadOnlyList<OrdenAsignadaMovilItem>> ObtenerOrdenesAsignadasMovilAsync(int personaId, bool permiteCortes, bool permiteReconexiones, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenAsignadaMovilItem>>(Array.Empty<OrdenAsignadaMovilItem>());
        public Task<bool> RegistrarEjecucionAsync(long ordenId, int lectura, string? observacion, string? fotoRuta, Coordenada ubicacion, bool validadoOffline, DateTime fechaEjecucionUtc, CancellationToken ct) => Task.FromResult(true);
        public Task<Orden> InsertarReconexionEnVivoAsync(Orden orden, CancellationToken ct) => Task.FromResult(orden);
        public Task<IReadOnlyList<Orden>> ObtenerReconexionesActivasPorZonaAsync(int zonaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<Orden>>(Array.Empty<Orden>());
        public Task<IReadOnlyList<Orden>> ObtenerReconexionesRecientesAsync(DateTime desdeUtc, CancellationToken ct) => Task.FromResult<IReadOnlyList<Orden>>(Array.Empty<Orden>());
    }

    private sealed class DummyReportesRepo : IRepositorioReportes
    {
        public Task<IReadOnlyList<OrdenMapaPinDto>> ObtenerOrdenesMapaAsync(int? periodo, TipoOrden? tipoOrden, EstadoOrden? estado, int? zonaId, int? personaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenMapaPinDto>>(Array.Empty<OrdenMapaPinDto>());
        public Task<PagedResultDto<OrdenListadoItemDto>> ObtenerOrdenesPaginadasAsync(int? periodo, TipoOrden? tipoOrden, EstadoOrden? estado, int? zonaId, string? buscar, int page, int pageSize, CancellationToken ct) => Task.FromResult(new PagedResultDto<OrdenListadoItemDto>(Array.Empty<OrdenListadoItemDto>(), 0, 1, 50));
        public Task<ResumenOperativoDto> ObtenerResumenAsync(int? periodo, CancellationToken ct) => Task.FromResult(new ResumenOperativoDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
        public Task<IReadOnlyList<TiempoAtencionItemDto>> ObtenerTiemposAtencionAsync(int? periodo, CancellationToken ct) => Task.FromResult<IReadOnlyList<TiempoAtencionItemDto>>(Array.Empty<TiempoAtencionItemDto>());
        public Task<IReadOnlyList<RutaItineroReporteDto>> ObtenerRutasItineroAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<RutaItineroReporteDto>>(Array.Empty<RutaItineroReporteDto>());
        public Task<IReadOnlyList<CorteEvitadoItemDto>> ObtenerCortesEvitadosAsync(int? periodo, int maxRegistros, CancellationToken ct) => Task.FromResult<IReadOnlyList<CorteEvitadoItemDto>>(Array.Empty<CorteEvitadoItemDto>());
    }
}
