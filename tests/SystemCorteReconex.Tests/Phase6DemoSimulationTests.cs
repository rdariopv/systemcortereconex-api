using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Api.Controllers;
using SystemCorteReconex.Api.Hubs;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Tests;

public sealed class Phase6DemoSimulationTests
{
    [Fact]
    public async Task DemoController_CicloCompleto_SiembraSimulaPagoInyectaReconexionYReportaGps()
    {
        var demoRepo = new FakeDemoRepo();
        var ordenesRepo = new FakeOrdenRepo();
        var trackingRepo = new FakeTrackingRepo();
        var operariosRepo = new FakeOperariosRepo();
        var hub = new FakeHubContext();
        var notifier = new FakeReconexionNotifier();

        var controller = BuildController(demoRepo, ordenesRepo, trackingRepo, operariosRepo, hub, notifier, habilitado: true);

        // 1. Sembrar escenario (3 cortes + 1 reconexión)
        var sembrarRes = await controller.SembrarEscenario(new SembrarDemoRequest(2, -17.7833, -63.1821, 3, 1), CancellationToken.None);
        var sembrarOk = Assert.IsType<OkObjectResult>(sembrarRes.Result);
        var sembrarDto = Assert.IsType<SembrarDemoResponse>(sembrarOk.Value);
        Assert.Equal(888_888, sembrarDto.PeriodoDemo);
        Assert.Equal(4, sembrarDto.Ordenes.Count);
        Assert.Single(notifier.Notificadas);

        var primerCorteId = sembrarDto.Ordenes.First(o => o.TipoOrden == TipoOrden.Corte).OrdenId;

        // 2. Simular Pago QR -> marca CanceladoPorPago y registra AuditoriaQR
        var pagoRes = await controller.SimularPagoQr(primerCorteId, CancellationToken.None);
        var pagoOk = Assert.IsType<OkObjectResult>(pagoRes.Result);
        var pagoDto = Assert.IsType<SimularPagoDemoResponse>(pagoOk.Value);
        Assert.Equal(EstadoOrden.CanceladoPorPago, pagoDto.EstadoActual);
        Assert.Equal(EstadoOrden.CanceladoPorPago, ordenesRepo.Ordenes[primerCorteId].Estado);
        Assert.Single(ordenesRepo.Auditorias);
        Assert.Equal("DEMO_SIMULADOR_PAGO_QR", ordenesRepo.Auditorias[0].WebMethodInvocado);

        // 3. Inyectar Reconexión en Vivo -> notifica SignalR
        var reconRes = await controller.InyectarReconexionEnVivo(
            new InyectarReconexionDemoRequest(2, -17.781, -63.180, "Cliente Demo", "Av. Demo"),
            CancellationToken.None);
        Assert.IsType<CreatedResult>(reconRes.Result);
        Assert.Equal(2, notifier.Notificadas.Count);

        // 4. Simular GPS Operario -> guarda tracking y emite UbicacionActualizada por SignalR
        var gpsRes = await controller.SimularGpsOperario(
            new SimularGpsDemoRequest(2, -17.782, -63.181),
            CancellationToken.None);
        var gpsOk = Assert.IsType<OkObjectResult>(gpsRes.Result);
        var gpsDto = Assert.IsType<OperarioUbicacionEnVivoDto>(gpsOk.Value);
        Assert.Equal("Perico Perez", gpsDto.NombreCompleto);
        Assert.Single(trackingRepo.Reportes);
        Assert.Contains(hub.Proxy.Eventos, e => e.Method == "UbicacionActualizada");

        // 5. Limpiar escenario
        var cleanRes = await controller.LimpiarEscenario(CancellationToken.None);
        Assert.IsType<OkObjectResult>(cleanRes.Result);
        Assert.True(demoRepo.LimpioInvocado);
    }

    [Fact]
    public async Task DemoController_CuandoDeshabilitado_Retorna403Forbidden()
    {
        var controller = BuildController(
            new FakeDemoRepo(),
            new FakeOrdenRepo(),
            new FakeTrackingRepo(),
            new FakeOperariosRepo(),
            new FakeHubContext(),
            new FakeReconexionNotifier(),
            habilitado: false);

        var res = await controller.SembrarEscenario(new SembrarDemoRequest(null), CancellationToken.None);
        var status = Assert.IsType<ObjectResult>(res.Result);
        Assert.Equal(403, status.StatusCode);
    }

    private static DemoController BuildController(
        FakeDemoRepo demoRepo,
        FakeOrdenRepo ordenRepo,
        FakeTrackingRepo trackingRepo,
        FakeOperariosRepo operariosRepo,
        FakeHubContext hub,
        FakeReconexionNotifier notifier,
        bool habilitado)
    {
        var controller = new DemoController(
            demoRepo,
            ordenRepo,
            trackingRepo,
            operariosRepo,
            hub,
            notifier,
            Options.Create(new DemoSimulationOptions { Habilitado = habilitado, PeriodoDemo = 888_888 }));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim("persona_id", "1"),
                    new Claim(ClaimTypes.Role, RolesSistema.Admin)
                }, "TestAuth"))
            }
        };

        return controller;
    }

    private sealed class FakeDemoRepo : IRepositorioDemo
    {
        private long _seq = 1;
        public bool LimpioInvocado { get; private set; }
        public List<Orden> Sembradas { get; } = new();

        public Task<DemoEstadoDto> ObtenerEstadoDemoAsync(int periodoDemo, bool habilitado, CancellationToken ct) =>
            Task.FromResult(new DemoEstadoDto(habilitado, periodoDemo, Sembradas.Count, 0, 0));

        public Task<IReadOnlyList<Orden>> SembrarOrdenesDemoAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct)
        {
            foreach (var o in ordenes)
            {
                o.OrdenId = _seq++;
                Sembradas.Add(o);
            }
            return Task.FromResult<IReadOnlyList<Orden>>(Sembradas.ToList());
        }

        public Task<LimpiarDemoResponse> LimpiarOrdenesDemoAsync(int periodoDemo, CancellationToken ct)
        {
            LimpioInvocado = true;
            var count = Sembradas.Count;
            Sembradas.Clear();
            return Task.FromResult(new LimpiarDemoResponse(count, 0));
        }

        public Task<string?> ObtenerNombrePersonaAsync(int personaId, CancellationToken ct) =>
            Task.FromResult<string?>("Perico Perez");

        public Task<int> AsegurarOperarioSimuladoAsync(string username, string codigoEmpleado, string nombres, string apellidos, string rol, string passwordHash, CancellationToken ct) =>
            Task.FromResult(1);

        public Task<IReadOnlyList<Orden>> ObtenerOrdenesDemoPorPersonaAsync(int personaId, TipoOrden? tipoOrden, int periodoDemo, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Orden>>(Array.Empty<Orden>());

        public Task<UltimoGpsMovilDto?> ObtenerUltimoGpsMovilRealAsync(CancellationToken ct) =>
            Task.FromResult<UltimoGpsMovilDto?>(null);
    }

    private sealed class FakeOrdenRepo : IRepositorioOrdenes
    {
        private long _seq = 100;
        public Dictionary<long, Orden> Ordenes { get; } = new();
        public List<AuditoriaQr> Auditorias { get; } = new();

        public Task<ResumenUpsertOrdenes> UpsertLoteOrdenesAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct) => Task.FromResult(new ResumenUpsertOrdenes(0, 0, 0));
        public Task<IReadOnlyList<(long OrdenId, Coordenada Origen)>> ObtenerPendientesDeSnapAsync(int maxRegistros, CancellationToken ct) => Task.FromResult<IReadOnlyList<(long, Coordenada)>>(Array.Empty<(long, Coordenada)>());
        public Task ActualizarUbicacionesSnappedAsync(IReadOnlyCollection<(long OrdenId, Coordenada Snapped)> actualizados, CancellationToken ct) => Task.CompletedTask;
        public Task<Orden?> ObtenerPorIdAsync(long ordenId, CancellationToken ct)
        {
            if (!Ordenes.TryGetValue(ordenId, out var o))
            {
                o = new Orden { OrdenId = ordenId, CodigoSocio = 70001, TipoOrden = TipoOrden.Corte, Estado = EstadoOrden.Asignada };
                Ordenes[ordenId] = o;
            }
            return Task.FromResult<Orden?>(o);
        }
        public Task MarcarCanceladoPorPagoAsync(long ordenId, CancellationToken ct)
        {
            if (Ordenes.TryGetValue(ordenId, out var o))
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
        public Task<IReadOnlyList<OrdenParaValidacionDelta>> ObtenerOrdenesActivasParaDeltaAsync(TipoOrden tipoOrden, int maxRegistros, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenParaValidacionDelta>>(Array.Empty<OrdenParaValidacionDelta>());
        public Task<IReadOnlyList<OrdenDeltaItem>> ObtenerDeltaSyncAsync(DateTime desdeUtc, int? personaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenDeltaItem>>(Array.Empty<OrdenDeltaItem>());
        public Task<IReadOnlyList<OrdenAsignadaMovilItem>> ObtenerOrdenesAsignadasMovilAsync(int personaId, bool permiteCortes, bool permiteReconexiones, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenAsignadaMovilItem>>(Array.Empty<OrdenAsignadaMovilItem>());
        public Task<bool> RegistrarEjecucionAsync(long ordenId, int lectura, string? observacion, string? fotoRuta, Coordenada ubicacion, bool validadoOffline, DateTime fechaEjecucionUtc, CancellationToken ct) => Task.FromResult(true);
        public Task<Orden> InsertarReconexionEnVivoAsync(Orden orden, CancellationToken ct)
        {
            orden.OrdenId = _seq++;
            Ordenes[orden.OrdenId] = orden;
            return Task.FromResult(orden);
        }
        public Task<IReadOnlyList<Orden>> ObtenerReconexionesActivasPorZonaAsync(int zonaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<Orden>>(Array.Empty<Orden>());
        public Task<IReadOnlyList<Orden>> ObtenerReconexionesRecientesAsync(DateTime desdeUtc, CancellationToken ct) => Task.FromResult<IReadOnlyList<Orden>>(Array.Empty<Orden>());
    }

    private sealed class FakeTrackingRepo : IRepositorioTracking
    {
        public List<(int PersonaId, ReporteUbicacionRequest Req)> Reportes { get; } = new();
        public Task RegistrarUbicacionAsync(int personaId, ReporteUbicacionRequest request, CancellationToken ct)
        {
            Reportes.Add((personaId, request));
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<OperarioUbicacionEnVivoDto>> ObtenerUltimasUbicacionesAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OperarioUbicacionEnVivoDto>>(Array.Empty<OperarioUbicacionEnVivoDto>());
    }

    private sealed class FakeOperariosRepo : IRepositorioOperarios
    {
        public Task<IReadOnlyList<OperarioListItemDto>> ListarAsync(bool? soloActivos, string? rol, string? buscar, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OperarioListItemDto>>(Array.Empty<OperarioListItemDto>());
        public Task<int> CrearAsync(CrearOperarioRequest request, string passwordHash, CancellationToken ct) => Task.FromResult(1);
        public Task<bool> ActualizarAsync(int personaId, ActualizarOperarioRequest request, string? nuevoPasswordHash, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> CambiarEstadoAsync(int personaId, bool activo, CancellationToken ct) => Task.FromResult(true);
        public Task<IReadOnlyList<string>> ObtenerRolesPersonaAsync(int personaId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<string>>(new[] { RolesSistema.Hibrido });
    }

    private sealed class FakeReconexionNotifier : INotificacionReconexionService
    {
        public List<OrdenMovilDto> Notificadas { get; } = new();
        public Task NotificarNuevasReconexionesAsync(IReadOnlyList<OrdenMovilDto> reconexiones, CancellationToken ct = default)
        {
            Notificadas.AddRange(reconexiones);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHubContext : IHubContext<MonitoreoHub>
    {
        public RecordingClientProxy Proxy { get; } = new();
        public IHubClients Clients => new FakeHubClients(Proxy);
        public IGroupManager Groups => throw new NotImplementedException();
    }

    private sealed class FakeHubClients : IHubClients
    {
        private readonly IClientProxy _proxy;
        public FakeHubClients(IClientProxy proxy) => _proxy = proxy;
        public IClientProxy All => _proxy;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => _proxy;
        public IClientProxy Client(string connectionId) => _proxy;
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => _proxy;
        public IClientProxy Group(string groupName) => _proxy;
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => _proxy;
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => _proxy;
        public IClientProxy User(string userId) => _proxy;
        public IClientProxy Users(IReadOnlyList<string> userIds) => _proxy;
    }

    private sealed class RecordingClientProxy : IClientProxy
    {
        public List<(string Method, object?[] Args)> Eventos { get; } = new();
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            Eventos.Add((method, args));
            return Task.CompletedTask;
        }
    }
}
