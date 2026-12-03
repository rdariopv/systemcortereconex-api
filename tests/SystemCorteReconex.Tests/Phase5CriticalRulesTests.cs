using System.Net;
using System.Text;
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
using SystemCorteReconex.Infrastructure.SoapClient;

namespace SystemCorteReconex.Tests;

public sealed class Phase5CriticalRulesTests
{
    [Fact]
    public async Task WsBsSoapClient_OverHttpXmlDataSet_ParseaCortesDesdeSystemServiceModel()
    {
        var port = GetFreePort();
        var url = $"http://127.0.0.1:{port}/wsbs.asmx";

        const string soapXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"
                           xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
                           xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <soap:Body>
                <W2Corte_ReporteParaCortesSIGResponse xmlns="http://activebs.net/">
                  <W2Corte_ReporteParaCortesSIGResult>
                    <diffgr:diffgram xmlns:msdata="urn:schemas-microsoft-com:xml-msdata"
                                     xmlns:diffgr="urn:schemas-microsoft-com:xml-diffgram-v1">
                      <NewDataSet xmlns="">
                        <Table diffgr:id="Table1" msdata:rowOrder="0">
                          <bscocNcoc>99001</bscocNcoc>
                          <bscocNcnt>441122</bscocNcnt>
                          <bscocNrut>25</bscocNrut>
                          <bscocCper>5229</bscocCper>
                          <bsmedNume>M-SCZ-01</bsmedNume>
                          <dNomb>Juan Vargas</dNomb>
                          <dLotes>Av. Beni Anillo 2</dLotes>
                          <bscocImor>320.50</bscocImor>
                          <bscntlati>-17.783327</bscntlati>
                          <bscntlogi>-63.182140</bscntlogi>
                        </Table>
                      </NewDataSet>
                    </diffgr:diffgram>
                  </W2Corte_ReporteParaCortesSIGResult>
                </W2Corte_ReporteParaCortesSIGResponse>
              </soap:Body>
            </soap:Envelope>
            """;

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var bytes = Encoding.UTF8.GetBytes(soapXml);
            ctx.Response.ContentType = "text/xml; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });

        try
        {
            var client = new WsBsSoapClient(
                Options.Create(new SoapInstitutionalOptions { EndpointUrl = url, TimeoutSeconds = 10 }),
                NullLogger<WsBsSoapClient>.Instance);

            var puntos = await client.ObtenerPuntosCorteSigAsync(25, 0, 5229, CancellationToken.None);

            await serverTask;
            Assert.Single(puntos);
            Assert.Equal(441122, puntos[0].CodigoSocio);
            Assert.Equal(99001, puntos[0].NumeroOrdenWs);
            Assert.Equal(-17.783327, puntos[0].Ubicacion.Latitud, 5);
            Assert.Equal(-63.182140, puntos[0].Ubicacion.Longitud, 5);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task WsBsSoapClient_AbreCircuitBreakerTrasFallosConsecutivos()
    {
        var port = GetFreePort();
        var options = Options.Create(new SoapInstitutionalOptions
        {
            EndpointUrl = $"http://127.0.0.1:{port}/noexiste.asmx",
            TimeoutSeconds = 2,
            MaxRetries = 0,
            CircuitBreakerFailureThreshold = 2,
            CircuitBreakerOpenSeconds = 30
        });
        var client = new WsBsSoapClient(options, NullLogger<WsBsSoapClient>.Instance);

        await Assert.ThrowsAnyAsync<Exception>(() => client.ObtenerPuntosCorteSigAsync(1, 0, 5229, CancellationToken.None));
        await Assert.ThrowsAnyAsync<Exception>(() => client.ObtenerPuntosCorteSigAsync(1, 0, 5229, CancellationToken.None));

        var exAbierto = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.ObtenerPuntosCorteSigAsync(1, 0, 5229, CancellationToken.None));
        Assert.Contains("Circuit breaker SOAP abierto", exAbierto.Message);
    }

    [Fact]
    public async Task DeltaPagoQr_Y_ContingenciaSoapCaido_AuditanYProtegenContraCorteIndebido()
    {
        var repo = new FakeCritRepo();
        repo.Ordenes[1] = new Orden
        {
            OrdenId = 1,
            TipoOrden = TipoOrden.Corte,
            NumeroOrdenWs = 501,
            CodigoSocio = 8001,
            Estado = EstadoOrden.Asignada,
            UbicacionOriginal = new Coordenada(-17.78, -63.18)
        };
        repo.Ordenes[2] = new Orden
        {
            OrdenId = 2,
            TipoOrden = TipoOrden.Corte,
            NumeroOrdenWs = 502,
            CodigoSocio = 8002,
            Estado = EstadoOrden.Asignada,
            UbicacionOriginal = new Coordenada(-17.79, -63.19)
        };

        var soapPago = new StubSoapClient(pagoAcreditadoParaSocio: 8001, lanzarError: false);
        var qrSvc = new ValidacionQrJustInTimeService(soapPago, repo, NullLogger<ValidacionQrJustInTimeService>.Instance);

        // Background Delta Sync da de baja orden 1 por pago QR y mantiene orden 2
        var bajas = await qrSvc.EjecutarDeltaSyncPagosAsync(50, CancellationToken.None);
        Assert.Equal(1, bajas);
        Assert.Equal(EstadoOrden.CanceladoPorPago, repo.Ordenes[1].Estado);
        Assert.Equal(EstadoOrden.Asignada, repo.Ordenes[2].Estado);
        Assert.Contains(repo.Auditorias, a => a.OrdenId == 1 && a.TipoValidacion == TipoValidacionQr.DeltaSyncBackground && a.PagoDetectado);

        // Si el WS SOAP cae durante validación Just-In-Time de la orden 2, aplica contingencia sin lanzar 500
        var soapCaido = new StubSoapClient(pagoAcreditadoParaSocio: null, lanzarError: true);
        var qrSvcOffline = new ValidacionQrJustInTimeService(soapCaido, repo, NullLogger<ValidacionQrJustInTimeService>.Instance);
        var resOffline = await qrSvcOffline.ValidarAntesDeCorteAsync(2, 5, new ValidarQrRequest(-17.79, -63.19), CancellationToken.None);

        Assert.NotNull(resOffline);
        Assert.True(resOffline!.PuedeEjecutarCorte);
        Assert.Equal("ContingenciaOffline", resOffline.CodigoResultado);
        Assert.Contains(repo.Auditorias, a => a.OrdenId == 2 && a.TipoValidacion == TipoValidacionQr.OfflineFallback && a.ValidadoOffline);
    }

    [Fact]
    public async Task RegistrarEjecucion_RespetaBanderaValidadoOfflineYRechazaOrdenCanceladaPorPago()
    {
        var repo = new FakeCritRepo();
        repo.Ordenes[10] = new Orden
        {
            OrdenId = 10,
            TipoOrden = TipoOrden.Corte,
            Estado = EstadoOrden.Asignada,
            UbicacionOriginal = new Coordenada(-17.78, -63.18)
        };
        repo.Ordenes[11] = new Orden
        {
            OrdenId = 11,
            TipoOrden = TipoOrden.Corte,
            Estado = EstadoOrden.CanceladoPorPago,
            UbicacionOriginal = new Coordenada(-17.78, -63.18)
        };

        var controller = new OrdenesController(
            new ValidacionQrJustInTimeService(
                new StubSoapClient(null, false),
                repo,
                NullLogger<ValidacionQrJustInTimeService>.Instance),
            repo,
            new EmptyReportesRepo(),
            new ConfigurationBuilder().Build());

        // Modo Avión (ValidadoOffline = true) sincronizado desde Outbox
        var okOffline = await controller.RegistrarEjecucion(
            10,
            new RegistrarEjecucionRequest(1234, "Modo Avión campo", "uploads/evidencias/10.jpg", -17.78, -63.18, true, DateTime.UtcNow),
            CancellationToken.None);

        Assert.IsType<NoContentResult>(okOffline);
        Assert.True(repo.Ordenes[10].ValidadoOffline);
        Assert.Equal(EstadoOrden.Ejecutada, repo.Ordenes[10].Estado);

        // Orden ya pagada (CanceladoPorPago) debe devolver 409 Conflict
        var conflict = await controller.RegistrarEjecucion(
            11,
            new RegistrarEjecucionRequest(1234, null, "uploads/evidencias/11.jpg", -17.78, -63.18, true, DateTime.UtcNow),
            CancellationToken.None);

        Assert.IsType<ConflictObjectResult>(conflict);
    }

    private static int GetFreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class StubSoapClient : ISoapInstitucionalClient
    {
        private readonly int? _pagoSocio;
        private readonly bool _lanzarError;

        public StubSoapClient(int? pagoAcreditadoParaSocio, bool lanzarError)
        {
            _pagoSocio = pagoAcreditadoParaSocio;
            _lanzarError = lanzarError;
        }

        public Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerPuntosCorteSigAsync(int codigoRuta, int codigoSocio, int periodo, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenIngestaWsDto>>(Array.Empty<OrdenIngestaWsDto>());

        public Task<ResultadoValidacionPagoWsDto> VerificarPagoJustInTimeAsync(int codigoSocio, int numeroOrden, CancellationToken ct)
        {
            if (_lanzarError)
            {
                throw new TimeoutException("Timeout simulado wsBS");
            }
            var pagado = _pagoSocio == codigoSocio;
            return Task.FromResult(new ResultadoValidacionPagoWsDto(pagado, pagado ? 0m : 120m, "WsQrMock", "<ok/>", DateTime.UtcNow));
        }

        public Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerReconexionesAsync(int codigoRuta, int codigoSocio, int periodo, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenIngestaWsDto>>(Array.Empty<OrdenIngestaWsDto>());
    }

    private sealed class FakeCritRepo : IRepositorioOrdenes
    {
        public Dictionary<long, Orden> Ordenes { get; } = new();
        public List<AuditoriaQr> Auditorias { get; } = new();

        public Task<ResumenUpsertOrdenes> UpsertLoteOrdenesAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct) => Task.FromResult(new ResumenUpsertOrdenes(0, 0, 0));
        public Task<IReadOnlyList<(long OrdenId, Coordenada Origen)>> ObtenerPendientesDeSnapAsync(int maxRegistros, CancellationToken ct) => Task.FromResult<IReadOnlyList<(long, Coordenada)>>(Array.Empty<(long, Coordenada)>());
        public Task ActualizarUbicacionesSnappedAsync(IReadOnlyCollection<(long OrdenId, Coordenada Snapped)> actualizados, CancellationToken ct) => Task.CompletedTask;
        public Task<Orden?> ObtenerPorIdAsync(long ordenId, CancellationToken ct) => Task.FromResult(Ordenes.GetValueOrDefault(ordenId));

        public Task MarcarCanceladoPorPagoAsync(long ordenId, CancellationToken ct)
        {
            if (Ordenes.TryGetValue(ordenId, out var o) && o.Estado != EstadoOrden.Ejecutada)
            {
                o.Estado = EstadoOrden.CanceladoPorPago;
            }
            return Task.CompletedTask;
        }

        public Task RegistrarAuditoriaQrAsync(AuditoriaQr auditoria, CancellationToken ct)
        {
            Auditorias.Add(auditoria);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<OrdenParaValidacionDelta>> ObtenerOrdenesActivasParaDeltaAsync(TipoOrden tipoOrden, int maxRegistros, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OrdenParaValidacionDelta>>(
                Ordenes.Values.Where(o => o.TipoOrden == tipoOrden && o.Estado is EstadoOrden.Pendiente or EstadoOrden.Asignada or EstadoOrden.EnRuta)
                    .Select(o => new OrdenParaValidacionDelta(o.OrdenId, o.CodigoSocio, o.NumeroOrdenWs, o.Estado)).ToList());

        public Task<IReadOnlyList<OrdenDeltaItem>> ObtenerDeltaSyncAsync(DateTime desdeUtc, int? personaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenDeltaItem>>(Array.Empty<OrdenDeltaItem>());
        public Task<IReadOnlyList<OrdenAsignadaMovilItem>> ObtenerOrdenesAsignadasMovilAsync(int personaId, bool permiteCortes, bool permiteReconexiones, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenAsignadaMovilItem>>(Array.Empty<OrdenAsignadaMovilItem>());

        public Task<bool> RegistrarEjecucionAsync(long ordenId, int lectura, string? observacion, string? fotoRuta, Coordenada ubicacion, bool validadoOffline, DateTime fechaEjecucionUtc, CancellationToken ct)
        {
            if (!Ordenes.TryGetValue(ordenId, out var o) || o.Estado == EstadoOrden.CanceladoPorPago)
            {
                return Task.FromResult(false);
            }
            o.Estado = EstadoOrden.Ejecutada;
            o.LecturaEjecucion = lectura;
            o.FotoRuta = fotoRuta;
            o.ValidadoOffline = validadoOffline;
            return Task.FromResult(true);
        }

        public Task<Orden> InsertarReconexionEnVivoAsync(Orden orden, CancellationToken ct) => Task.FromResult(orden);
        public Task<IReadOnlyList<Orden>> ObtenerReconexionesActivasPorZonaAsync(int zonaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<Orden>>(Array.Empty<Orden>());
        public Task<IReadOnlyList<Orden>> ObtenerReconexionesRecientesAsync(DateTime desdeUtc, CancellationToken ct) => Task.FromResult<IReadOnlyList<Orden>>(Array.Empty<Orden>());
    }

    private sealed class EmptyReportesRepo : IRepositorioReportes
    {
        public Task<IReadOnlyList<OrdenMapaPinDto>> ObtenerOrdenesMapaAsync(int? periodo, TipoOrden? tipoOrden, EstadoOrden? estado, int? zonaId, int? personaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenMapaPinDto>>(Array.Empty<OrdenMapaPinDto>());
        public Task<PagedResultDto<OrdenListadoItemDto>> ObtenerOrdenesPaginadasAsync(int? periodo, TipoOrden? tipoOrden, EstadoOrden? estado, int? zonaId, string? buscar, int page, int pageSize, CancellationToken ct) => Task.FromResult(new PagedResultDto<OrdenListadoItemDto>(Array.Empty<OrdenListadoItemDto>(), 0, 1, 50));
        public Task<ResumenOperativoDto> ObtenerResumenAsync(int? periodo, CancellationToken ct) => Task.FromResult(new ResumenOperativoDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
        public Task<IReadOnlyList<TiempoAtencionItemDto>> ObtenerTiemposAtencionAsync(int? periodo, CancellationToken ct) => Task.FromResult<IReadOnlyList<TiempoAtencionItemDto>>(Array.Empty<TiempoAtencionItemDto>());
        public Task<IReadOnlyList<RutaItineroReporteDto>> ObtenerRutasItineroAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<RutaItineroReporteDto>>(Array.Empty<RutaItineroReporteDto>());
        public Task<IReadOnlyList<CorteEvitadoItemDto>> ObtenerCortesEvitadosAsync(int? periodo, int maxRegistros, CancellationToken ct) => Task.FromResult<IReadOnlyList<CorteEvitadoItemDto>>(Array.Empty<CorteEvitadoItemDto>());
    }
}
