using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Application.Services;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Tests;

public sealed class IngestaYValidacionQrTests
{
    [Fact]
    public async Task EjecutarIngesta_FiltraCoordenadasInvalidasYEjecutaSnapToRoad()
    {
        var soapFake = new FakeSoapClient
        {
            PuntosCorte =
            [
                new OrdenIngestaWsDto(TipoOrden.Corte, 101, 1001, 5, 202611, "M1", "Ana", "Dir 1", 100m, new Coordenada(-17.7833, -63.1821)),
                new OrdenIngestaWsDto(TipoOrden.Corte, 102, 1002, 5, 202611, "M2", "Luis", "Dir 2", 80m, new Coordenada(0, 0))
            ]
        };

        var repoFake = new FakeOrdenesRepository();
        var routingFake = new FakeRoutingEngine();
        var snapService = new SnapToRoadService(
            routingFake,
            repoFake,
            Options.Create(new ItineroOptions()),
            NullLogger<SnapToRoadService>.Instance);

        var service = new IngestaCortesService(
            soapFake,
            repoFake,
            snapService,
            Options.Create(new SoapInstitutionalOptions { PeriodoPorDefecto = 202611 }),
            NullLogger<IngestaCortesService>.Instance);

        var res = await service.EjecutarIngestaAsync(new IngestaCortesRequest(5, 0, 202611, true), CancellationToken.None);

        Assert.Equal("W2Corte_ReporteParaCortesSIG", res.WebMethodInvocado);
        Assert.Equal(2, res.TotalRecibidosWs);
        Assert.Equal(1, res.ValidosGeograficamente);
        Assert.Equal(1, res.DescartadosCoordenadaInvalida);
        Assert.Equal(1, res.Insertados);
        Assert.Equal(1, res.SnappedExitosos);
    }

    [Fact]
    public async Task ValidarAntesDeCorte_CuandoPagoQrAcreditado_AbortaYRegistraAuditoria()
    {
        var repoFake = new FakeOrdenesRepository();
        repoFake.Ordenes[77] = new Orden
        {
            OrdenId = 77,
            TipoOrden = TipoOrden.Corte,
            NumeroOrdenWs = 900,
            CodigoSocio = 4455,
            Estado = EstadoOrden.Asignada,
            UbicacionOriginal = new Coordenada(-17.7833, -63.1821)
        };

        var soapFake = new FakeSoapClient
        {
            ResultadoQr = new ResultadoValidacionPagoWsDto(true, 0m, "ObtenerDeudaSocioDS", "<ok/>", DateTime.UtcNow)
        };

        var service = new ValidacionQrJustInTimeService(
            soapFake,
            repoFake,
            NullLogger<ValidacionQrJustInTimeService>.Instance);

        var response = await service.ValidarAntesDeCorteAsync(77, 10, new ValidarQrRequest(-17.7833, -63.1821), CancellationToken.None);

        Assert.NotNull(response);
        Assert.False(response!.PuedeEjecutarCorte);
        Assert.Equal(EstadoOrden.CanceladoPorPago, response.EstadoActual);
        Assert.Equal("CanceladoPorPago", response.CodigoResultado);
        Assert.Equal(EstadoOrden.CanceladoPorPago, repoFake.Ordenes[77].Estado);
        Assert.Single(repoFake.Auditorias);
        Assert.True(repoFake.Auditorias[0].PagoDetectado);
    }

    [Fact]
    public async Task SincronizarReconexiones_AsignaPrioridadAlta()
    {
        var soapFake = new FakeSoapClient
        {
            Reconexiones =
            [
                new OrdenIngestaWsDto(TipoOrden.Reconexion, 301, 8811, 2, 202611, "M9", "Carlos", "Calle 1", 0m, new Coordenada(-17.79, -63.17))
            ]
        };
        var repoFake = new FakeOrdenesRepository();
        var snapService = new SnapToRoadService(
            new FakeRoutingEngine(),
            repoFake,
            Options.Create(new ItineroOptions()),
            NullLogger<SnapToRoadService>.Instance);

        var service = new SincronizacionReconexionesService(
            soapFake,
            repoFake,
            snapService,
            Options.Create(new SoapInstitutionalOptions { ReconexionesWebMethod = "PENDIENTE_WEBMETHOD_RECONEXIONES" }),
            NullLogger<SincronizacionReconexionesService>.Instance);

        var res = await service.SincronizarAsync(2, 0, 202611, CancellationToken.None);

        Assert.Equal("PENDIENTE_WEBMETHOD_RECONEXIONES", res.WebMethodInvocado);
        Assert.Equal(1, res.Insertados);
        var guardada = repoFake.Ordenes.Values.Single();
        Assert.Equal(TipoOrden.Reconexion, guardada.TipoOrden);
        Assert.Equal(PrioridadOrden.Alta, guardada.Prioridad);
    }

    private sealed class FakeSoapClient : ISoapInstitucionalClient
    {
        public IReadOnlyList<OrdenIngestaWsDto> PuntosCorte { get; init; } = Array.Empty<OrdenIngestaWsDto>();
        public IReadOnlyList<OrdenIngestaWsDto> Reconexiones { get; init; } = Array.Empty<OrdenIngestaWsDto>();
        public ResultadoValidacionPagoWsDto ResultadoQr { get; init; } =
            new(false, 100m, "PENDIENTE_WEBMETHOD_VALIDAR_PAGO", null, null);

        public Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerPuntosCorteSigAsync(int codigoRuta, int codigoSocio, int periodo, CancellationToken ct) =>
            Task.FromResult(PuntosCorte);

        public Task<ResultadoValidacionPagoWsDto> VerificarPagoJustInTimeAsync(int codigoSocio, int numeroOrden, CancellationToken ct) =>
            Task.FromResult(ResultadoQr);

        public Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerReconexionesAsync(int codigoRuta, int codigoSocio, int periodo, CancellationToken ct) =>
            Task.FromResult(Reconexiones);
    }

    private sealed class FakeRoutingEngine : IRoutingEngine
    {
        public bool EstaListo => true;

        public Task InicializarAsync(CancellationToken ct) => Task.CompletedTask;

        public ResultadoSnap SnapToRoad(Coordenada origen, double radioBusquedaMetros = 150) =>
            new(true, new Coordenada(origen.Latitud + 0.0001, origen.Longitud + 0.0001), 12f);

        public IReadOnlyList<(long OrdenId, Coordenada? Snapped, float DistanciaMetros)> SnapLote(
            IReadOnlyCollection<(long OrdenId, Coordenada Origen)> puntos,
            double radioBusquedaMetros = 150) =>
            puntos.Select(p => (p.OrdenId, (Coordenada?)new Coordenada(p.Origen.Latitud + 0.0001, p.Origen.Longitud + 0.0001), 12f)).ToList();

        public ResultadoRutaBase CalcularRutaBase(IReadOnlyList<Coordenada> puntos) =>
            new(true, 100f, 30f, puntos);
    }

    private sealed class FakeOrdenesRepository : IRepositorioOrdenes
    {
        private long _nextId = 1;
        public Dictionary<long, Orden> Ordenes { get; } = new();
        public List<AuditoriaQr> Auditorias { get; } = new();

        public Task<ResumenUpsertOrdenes> UpsertLoteOrdenesAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct)
        {
            var insertados = 0;
            foreach (var o in ordenes)
            {
                o.OrdenId = _nextId++;
                Ordenes[o.OrdenId] = o;
                insertados++;
            }
            return Task.FromResult(new ResumenUpsertOrdenes(ordenes.Count, insertados, 0));
        }

        public Task<IReadOnlyList<(long OrdenId, Coordenada Origen)>> ObtenerPendientesDeSnapAsync(int maxRegistros, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<(long, Coordenada)>>(
                Ordenes.Values.Where(o => o.UbicacionSnapped is null).Select(o => (o.OrdenId, o.UbicacionOriginal)).ToList());

        public Task ActualizarUbicacionesSnappedAsync(IReadOnlyCollection<(long OrdenId, Coordenada Snapped)> actualizados, CancellationToken ct)
        {
            foreach (var (id, coord) in actualizados)
            {
                if (Ordenes.TryGetValue(id, out var orden))
                {
                    orden.UbicacionSnapped = coord;
                }
            }
            return Task.CompletedTask;
        }

        public Task<Orden?> ObtenerPorIdAsync(long ordenId, CancellationToken ct) =>
            Task.FromResult(Ordenes.GetValueOrDefault(ordenId));

        public Task MarcarCanceladoPorPagoAsync(long ordenId, CancellationToken ct)
        {
            if (Ordenes.TryGetValue(ordenId, out var orden))
            {
                orden.Estado = EstadoOrden.CanceladoPorPago;
            }
            return Task.CompletedTask;
        }

        public Task RegistrarAuditoriaQrAsync(AuditoriaQr auditoria, CancellationToken ct)
        {
            Auditorias.Add(auditoria);
            return Task.CompletedTask;
        }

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
            orden.OrdenId = _nextId++;
            Ordenes[orden.OrdenId] = orden;
            return Task.FromResult(orden);
        }

        public Task<IReadOnlyList<Orden>> ObtenerReconexionesActivasPorZonaAsync(int zonaId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Orden>>(
                Ordenes.Values.Where(o => o.TipoOrden == TipoOrden.Reconexion && o.ZonaId == zonaId).ToList());

        public Task<IReadOnlyList<Orden>> ObtenerReconexionesRecientesAsync(DateTime desdeUtc, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Orden>>(
                Ordenes.Values.Where(o => o.TipoOrden == TipoOrden.Reconexion).ToList());
    }
}
