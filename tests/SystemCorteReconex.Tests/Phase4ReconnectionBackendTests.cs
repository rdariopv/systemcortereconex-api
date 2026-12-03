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

public sealed class Phase4ReconnectionBackendTests
{
    [Fact]
    public async Task CrearReconexionEnVivo_GuardaAltaPrioridadYNotificaEnTiempoReal()
    {
        var repo = new InMemoryOrdenesRepo();
        var notifier = new RecordingNotifier();
        var controller = BuildController(repo, notifier);

        var request = new CrearReconexionEnVivoRequest(
            CodigoSocio: 45120,
            NumeroOrdenWs: 9901,
            CodigoRuta: 12,
            Periodo: 202612,
            Medidor: "M-45120",
            ClienteNombre: "María López",
            Direccion: "Av. Principal #123",
            Latitud: -16.3845,
            Longitud: -60.9532,
            ZonaId: 3,
            PersonaAsignadaId: 8);

        var actionResult = await controller.CrearReconexionEnVivo(request, CancellationToken.None);

        var created = Assert.IsType<CreatedResult>(actionResult.Result);
        var dto = Assert.IsType<OrdenMovilDto>(created.Value);
        Assert.Equal(TipoOrden.Reconexion, dto.TipoOrden);
        Assert.Equal(PrioridadOrden.Alta, dto.Prioridad);
        Assert.Equal(EstadoOrden.Asignada, dto.Estado);
        Assert.Equal(8, dto.PersonaAsignadaId);
        Assert.Single(notifier.Notificadas);
        Assert.Equal(dto.OrdenId, notifier.Notificadas[0].OrdenId);
    }

    [Fact]
    public async Task ObtenerEstadoVigencia_DistingueOrdenVigenteDeOrdenCanceladaOEjecutada()
    {
        var repo = new InMemoryOrdenesRepo();
        repo.Ordenes[10] = new Orden
        {
            OrdenId = 10,
            TipoOrden = TipoOrden.Reconexion,
            Estado = EstadoOrden.Asignada,
            UbicacionOriginal = new Coordenada(-16.38, -60.95)
        };
        repo.Ordenes[11] = new Orden
        {
            OrdenId = 11,
            TipoOrden = TipoOrden.Reconexion,
            Estado = EstadoOrden.Ejecutada,
            UbicacionOriginal = new Coordenada(-16.38, -60.95)
        };

        var controller = BuildController(repo, new RecordingNotifier());

        var okVigente = Assert.IsType<OkObjectResult>((await controller.ObtenerEstadoVigencia(10, CancellationToken.None)).Result);
        var dtoVigente = Assert.IsType<EstadoVigenciaOrdenDto>(okVigente.Value);
        Assert.True(dtoVigente.Vigente);
        Assert.Equal(EstadoOrden.Asignada, dtoVigente.Estado);

        var okCerrada = Assert.IsType<OkObjectResult>((await controller.ObtenerEstadoVigencia(11, CancellationToken.None)).Result);
        var dtoCerrada = Assert.IsType<EstadoVigenciaOrdenDto>(okCerrada.Value);
        Assert.False(dtoCerrada.Vigente);
        Assert.Equal(EstadoOrden.Ejecutada, dtoCerrada.Estado);
    }

    [Fact]
    public async Task SincronizacionReconexiones_NotificaCuandoInsertaNuevasReconexiones()
    {
        var repo = new InMemoryOrdenesRepo();
        var notifier = new RecordingNotifier();
        var soap = new FakeSoapReconexion();
        var snap = new SnapToRoadService(
            new FakeRoutingEngine(),
            repo,
            Options.Create(new ItineroOptions()),
            NullLogger<SnapToRoadService>.Instance);

        var service = new SincronizacionReconexionesService(
            soap,
            repo,
            snap,
            Options.Create(new SoapInstitutionalOptions()),
            NullLogger<SincronizacionReconexionesService>.Instance,
            notifier);

        var res = await service.SincronizarAsync(null, null, 202612, CancellationToken.None);

        Assert.Equal(1, res.Insertados);
        Assert.Single(notifier.Notificadas);
        Assert.Equal(TipoOrden.Reconexion, notifier.Notificadas[0].TipoOrden);
    }

    private static OrdenesController BuildController(InMemoryOrdenesRepo repo, RecordingNotifier notifier)
    {
        var config = new ConfigurationBuilder().Build();
        var validacion = new ValidacionQrJustInTimeService(
            new FakeSoapReconexion(),
            repo,
            NullLogger<ValidacionQrJustInTimeService>.Instance);

        return new OrdenesController(validacion, repo, new DummyReportesRepo(), config, notifier);
    }

    private sealed class RecordingNotifier : INotificacionReconexionService
    {
        public List<OrdenMovilDto> Notificadas { get; } = new();

        public Task NotificarNuevasReconexionesAsync(IReadOnlyList<OrdenMovilDto> reconexiones, CancellationToken ct = default)
        {
            Notificadas.AddRange(reconexiones);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSoapReconexion : ISoapInstitucionalClient
    {
        public Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerPuntosCorteSigAsync(int codigoRuta, int codigoSocio, int periodo, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenIngestaWsDto>>(Array.Empty<OrdenIngestaWsDto>());

        public Task<ResultadoValidacionPagoWsDto> VerificarPagoJustInTimeAsync(int codigoSocio, int numeroOrden, CancellationToken ct) =>
            Task.FromResult(new ResultadoValidacionPagoWsDto(false, 0m, "TEST", null, null));

        public Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerReconexionesAsync(int codigoRuta, int codigoSocio, int periodo, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenIngestaWsDto>>(new[]
            {
                new OrdenIngestaWsDto(TipoOrden.Reconexion, 701, 5001, 1, 202612, "M-701", "Rosa Vargas", "Calle Sucre", 0m, new Coordenada(-16.385, -60.955))
            });
    }

    private sealed class FakeRoutingEngine : IRoutingEngine
    {
        public bool EstaListo => true;
        public Task InicializarAsync(CancellationToken ct) => Task.CompletedTask;
        public ResultadoSnap SnapToRoad(Coordenada origen, double radioBusquedaMetros = 150) => new(true, origen, 5f);
        public IReadOnlyList<(long OrdenId, Coordenada? Snapped, float DistanciaMetros)> SnapLote(
            IReadOnlyCollection<(long OrdenId, Coordenada Origen)> puntos,
            double radioBusquedaMetros = 150) =>
            puntos.Select(p => (p.OrdenId, (Coordenada?)p.Origen, 5f)).ToList();
        public ResultadoRutaBase CalcularRutaBase(IReadOnlyList<Coordenada> puntos) => new(true, 0f, 0f, puntos);
    }

    private sealed class InMemoryOrdenesRepo : IRepositorioOrdenes
    {
        private long _seq = 100;
        public Dictionary<long, Orden> Ordenes { get; } = new();

        public Task<ResumenUpsertOrdenes> UpsertLoteOrdenesAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct)
        {
            foreach (var o in ordenes)
            {
                o.OrdenId = _seq++;
                o.FechaActualizacion = DateTime.UtcNow;
                Ordenes[o.OrdenId] = o;
            }
            return Task.FromResult(new ResumenUpsertOrdenes(ordenes.Count, ordenes.Count, 0));
        }

        public Task<IReadOnlyList<(long OrdenId, Coordenada Origen)>> ObtenerPendientesDeSnapAsync(int maxRegistros, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<(long, Coordenada)>>(
                Ordenes.Values.Where(o => o.UbicacionSnapped is null).Select(o => (o.OrdenId, o.UbicacionOriginal)).ToList());

        public Task ActualizarUbicacionesSnappedAsync(IReadOnlyCollection<(long OrdenId, Coordenada Snapped)> actualizados, CancellationToken ct) => Task.CompletedTask;
        public Task<Orden?> ObtenerPorIdAsync(long ordenId, CancellationToken ct) => Task.FromResult(Ordenes.GetValueOrDefault(ordenId));
        public Task MarcarCanceladoPorPagoAsync(long ordenId, CancellationToken ct) => Task.CompletedTask;
        public Task RegistrarAuditoriaQrAsync(AuditoriaQr auditoria, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<OrdenParaValidacionDelta>> ObtenerOrdenesActivasParaDeltaAsync(TipoOrden tipoOrden, int maxRegistros, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenParaValidacionDelta>>(Array.Empty<OrdenParaValidacionDelta>());
        public Task<IReadOnlyList<OrdenDeltaItem>> ObtenerDeltaSyncAsync(DateTime desdeUtc, int? personaId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenDeltaItem>>(Array.Empty<OrdenDeltaItem>());
        public Task<IReadOnlyList<OrdenAsignadaMovilItem>> ObtenerOrdenesAsignadasMovilAsync(int personaId, bool permiteCortes, bool permiteReconexiones, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenAsignadaMovilItem>>(Array.Empty<OrdenAsignadaMovilItem>());
        public Task<bool> RegistrarEjecucionAsync(long ordenId, int lectura, string? observacion, string? fotoRuta, Coordenada ubicacion, bool validadoOffline, DateTime fechaEjecucionUtc, CancellationToken ct) =>
            Task.FromResult(true);

        public Task<Orden> InsertarReconexionEnVivoAsync(Orden orden, CancellationToken ct)
        {
            orden.OrdenId = _seq++;
            Ordenes[orden.OrdenId] = orden;
            return Task.FromResult(orden);
        }

        public Task<IReadOnlyList<Orden>> ObtenerReconexionesActivasPorZonaAsync(int zonaId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Orden>>(Ordenes.Values.Where(o => o.ZonaId == zonaId && o.TipoOrden == TipoOrden.Reconexion).ToList());

        public Task<IReadOnlyList<Orden>> ObtenerReconexionesRecientesAsync(DateTime desdeUtc, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Orden>>(Ordenes.Values.Where(o => o.TipoOrden == TipoOrden.Reconexion && o.FechaActualizacion >= desdeUtc).ToList());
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
