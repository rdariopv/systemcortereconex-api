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

public sealed class Phase7LiveSimulationTests
{
    [Fact]
    public async Task GenerarEntorno_Crea10CortesY10ReconexionesSnappedDentroDeRadio_YTransicionaAPunto11()
    {
        var sharedOrdenes = new Dictionary<long, Orden>();
        var demoRepo = new InMemoryDemoRepo(sharedOrdenes);
        var ordenRepo = new InMemoryOrdenRepo(sharedOrdenes);
        var trackingRepo = new InMemoryTrackingRepo();
        var operariosRepo = new InMemoryOperariosRepo();
        var routing = new StubSnapRoutingEngine();
        var hub = new StubHubContext();
        var notifier = new StubNotifier();

        var controller = new SimulacionController(
            demoRepo,
            ordenRepo,
            trackingRepo,
            operariosRepo,
            routing,
            hub,
            notifier,
            Options.Create(new DemoSimulationOptions { Habilitado = true, PeriodoDemo = 888_888 }),
            Options.Create(new SoapInstitutionalOptions { ValidacionPagoWebMethod = "WsBsQrMock" }));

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

        const double phoneLat = -17.783327;
        const double phoneLon = -63.182140;

        // 1. Generar entorno 10+10 con Itinero Snap-to-Road
        var genAction = await controller.GenerarEntorno(
            new GenerarEntornoSimulacionRequest(phoneLat, phoneLon),
            CancellationToken.None);

        var genOk = Assert.IsType<OkObjectResult>(genAction.Result);
        var genDto = Assert.IsType<GenerarEntornoSimulacionResponse>(genOk.Value);

        Assert.Equal(10, genDto.Cortador.Ordenes.Count);
        Assert.Equal(10, genDto.Reconectador.Ordenes.Count);
        Assert.Equal(RolesSistema.Cortador, genDto.Cortador.Rol);
        Assert.Equal(RolesSistema.Reconectador, genDto.Reconectador.Rol);
        Assert.True(routing.SnapCalls >= 20);
        Assert.True(genDto.Cortador.RutaGeometria.Count >= 11);
        Assert.NotNull(genDto.Cortador.InicioLat);
        Assert.NotNull(genDto.Reconectador.InicioLat);

        var sepInicios = HaversineMeters(
            genDto.Cortador.InicioLat!.Value,
            genDto.Cortador.InicioLon!.Value,
            genDto.Reconectador.InicioLat!.Value,
            genDto.Reconectador.InicioLon!.Value);
        Assert.True(sepInicios >= 150.0, $"Inicios deben estar separados en calles paralelas (>=150m), actual: {sepInicios:F1}m");

        foreach (var c in genDto.Cortador.Ordenes)
        {
            foreach (var r in genDto.Reconectador.Ordenes)
            {
                var sepCruzada = HaversineMeters(c.Latitud, c.Longitud, r.Latitud, r.Longitud);
                Assert.True(sepCruzada >= 95.0, $"Cortes y reconexiones no deben encimarse, separación: {sepCruzada:F1}m");
            }
        }

        foreach (var o in genDto.Cortador.Ordenes.Concat(genDto.Reconectador.Ordenes))
        {
            var dist = HaversineMeters(phoneLat, phoneLon, o.Latitud, o.Longitud);
            Assert.InRange(dist, 450.0, 1650.0);
        }

        // 2. Transición en vivo: Corte -> Pago QR -> Reconexión #11 en ruta del Reconectador
        var primerCorte = genDto.Cortador.Ordenes[0];

        var transAction = await controller.TransicionarCorteAReconexion(
            new TransicionarCorteRequest(
                primerCorte.OrdenId,
                genDto.Reconectador.PersonaId,
                phoneLat,
                phoneLon,
                genDto.Reconectador.InicioLat,
                genDto.Reconectador.InicioLon),
            CancellationToken.None);

        var transOk = Assert.IsType<OkObjectResult>(transAction.Result);
        var transDto = Assert.IsType<TransicionarCorteResponse>(transOk.Value);

        Assert.Equal(primerCorte.OrdenId, transDto.OrdenCorteId);
        Assert.Equal(EstadoOrden.Ejecutada, ordenRepo.Ordenes[primerCorte.OrdenId].Estado);
        Assert.Single(ordenRepo.Auditorias);
        Assert.True(ordenRepo.Auditorias[0].PagoDetectado);
        Assert.Equal(TipoOrden.Reconexion, transDto.NuevaReconexion.TipoOrden);
        Assert.Equal(11, transDto.NuevaReconexion.OrdenRutaSecuencia);
        Assert.Equal(genDto.Reconectador.PersonaId, transDto.NuevaReconexion.PersonaAsignadaId);
        Assert.Equal(11, transDto.RutaActualizadaReconectador.Count);
        Assert.Contains(hub.Proxy.Eventos, e => e.Method == "TransicionCorteAReconexion");

        // 3. Tick GPS de ambos operarios (2s loop)
        var tickRes = await controller.TickGpsSimulacion(new TickSimulacionGpsRequest(new[]
        {
            new SimularGpsDemoRequest(genDto.Cortador.PersonaId, -17.784, -63.183),
            new SimularGpsDemoRequest(genDto.Reconectador.PersonaId, -17.782, -63.181)
        }), CancellationToken.None);

        Assert.IsType<NoContentResult>(tickRes);
        Assert.Equal(4, hub.Proxy.Eventos.Count(e => e.Method == "UbicacionActualizada")); // 2 iniciales + 2 tick
    }

    [Fact]
    public void GeoRouteOptimizerHelper_ReduceDistanciaTotalRespectoAOrdenDesordenado()
    {
        var centro = new Coordenada(-17.783327, -63.182140);
        var puntosDesordenados = new List<Coordenada>
        {
            new(-17.775, -63.190),
            new(-17.783, -63.181),
            new(-17.792, -63.175),
            new(-17.781, -63.184),
            new(-17.776, -63.174),
        };

        var distInicial = CalcularDistanciaCadena(centro, puntosDesordenados);
        var optimizados = SystemCorteReconex.Application.Helpers.GeoRouteOptimizerHelper.OptimizarRutaMasCorta(
            centro,
            puntosDesordenados,
            c => c);
        var distOptimizada = CalcularDistanciaCadena(centro, optimizados);

        Assert.Equal(puntosDesordenados.Count, optimizados.Count);
        Assert.True(distOptimizada < distInicial);
    }

    private static double CalcularDistanciaCadena(Coordenada inicio, IReadOnlyList<Coordenada> stops)
    {
        double sum = 0;
        var prev = inicio;
        foreach (var s in stops)
        {
            sum += HaversineMeters(prev.Latitud, prev.Longitud, s.Latitud, s.Longitud);
            prev = s;
        }
        return sum;
    }

    private static double HaversineMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6_371_000.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0)
              * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private sealed class StubSnapRoutingEngine : IRoutingEngine
    {
        public int SnapCalls { get; private set; }
        public bool EstaListo => true;
        public Task InicializarAsync(CancellationToken ct) => Task.CompletedTask;

        public ResultadoSnap SnapToRoad(Coordenada origen, double radioBusquedaMetros = 150)
        {
            SnapCalls++;
            return new ResultadoSnap(true, new Coordenada(Math.Round(origen.Latitud + 0.00005, 6), Math.Round(origen.Longitud - 0.00004, 6)), 7.2f);
        }

        public IReadOnlyList<(long OrdenId, Coordenada? Snapped, float DistanciaMetros)> SnapLote(
            IReadOnlyCollection<(long OrdenId, Coordenada Origen)> puntos,
            double radioBusquedaMetros = 150) =>
            puntos.Select(p => (p.OrdenId, (Coordenada?)p.Origen, 7f)).ToList();

        public ResultadoRutaBase CalcularRutaBase(IReadOnlyList<Coordenada> puntos) =>
            new(true, 1500f, 180f, puntos);
    }

    private sealed class InMemoryDemoRepo : IRepositorioDemo
    {
        private long _seq = 1;
        private readonly Dictionary<long, Orden> _shared;

        public InMemoryDemoRepo(Dictionary<long, Orden> shared) => _shared = shared;

        public Task<DemoEstadoDto> ObtenerEstadoDemoAsync(int periodoDemo, bool habilitado, CancellationToken ct) =>
            Task.FromResult(new DemoEstadoDto(habilitado, periodoDemo, _shared.Count, 0, 0));

        public Task<IReadOnlyList<Orden>> SembrarOrdenesDemoAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct)
        {
            var outList = new List<Orden>(ordenes.Count);
            foreach (var o in ordenes)
            {
                o.OrdenId = _seq++;
                _shared[o.OrdenId] = o;
                outList.Add(o);
            }
            return Task.FromResult<IReadOnlyList<Orden>>(outList);
        }

        public Task<LimpiarDemoResponse> LimpiarOrdenesDemoAsync(int periodoDemo, CancellationToken ct)
        {
            var n = _shared.Count;
            _shared.Clear();
            return Task.FromResult(new LimpiarDemoResponse(n, 0));
        }

        public Task<string?> ObtenerNombrePersonaAsync(int personaId, CancellationToken ct) =>
            Task.FromResult<string?>(personaId == 20 ? "Carlos Cortador (Sim)" : "Lucía Reconectador (Sim)");

        public Task<int> AsegurarOperarioSimuladoAsync(string username, string codigoEmpleado, string nombres, string apellidos, string rol, string passwordHash, CancellationToken ct) =>
            Task.FromResult(username == "sim_cortador" ? 20 : 21);

        public Task<IReadOnlyList<Orden>> ObtenerOrdenesDemoPorPersonaAsync(int personaId, TipoOrden? tipoOrden, int periodoDemo, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Orden>>(
                _shared.Values.Where(o => o.PersonaAsignadaId == personaId && (!tipoOrden.HasValue || o.TipoOrden == tipoOrden.Value)).ToList());

        public Task<UltimoGpsMovilDto?> ObtenerUltimoGpsMovilRealAsync(CancellationToken ct) =>
            Task.FromResult<UltimoGpsMovilDto?>(new UltimoGpsMovilDto(2, "Perico Perez", -17.783327, -63.182140, DateTime.UtcNow));
    }

    private sealed class InMemoryOrdenRepo : IRepositorioOrdenes
    {
        private long _seq = 500;
        public Dictionary<long, Orden> Ordenes { get; }
        public List<AuditoriaQr> Auditorias { get; } = new();

        public InMemoryOrdenRepo(Dictionary<long, Orden> shared) => Ordenes = shared;

        public Task<ResumenUpsertOrdenes> UpsertLoteOrdenesAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct) => Task.FromResult(new ResumenUpsertOrdenes(0, 0, 0));
        public Task<IReadOnlyList<(long OrdenId, Coordenada Origen)>> ObtenerPendientesDeSnapAsync(int maxRegistros, CancellationToken ct) => Task.FromResult<IReadOnlyList<(long, Coordenada)>>(Array.Empty<(long, Coordenada)>());
        public Task ActualizarUbicacionesSnappedAsync(IReadOnlyCollection<(long OrdenId, Coordenada Snapped)> actualizados, CancellationToken ct) => Task.CompletedTask;
        public Task<Orden?> ObtenerPorIdAsync(long ordenId, CancellationToken ct) => Task.FromResult(Ordenes.GetValueOrDefault(ordenId));
        public Task MarcarCanceladoPorPagoAsync(long ordenId, CancellationToken ct) => Task.CompletedTask;
        public Task RegistrarAuditoriaQrAsync(AuditoriaQr auditoria, CancellationToken ct)
        {
            Auditorias.Add(auditoria);
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<OrdenParaValidacionDelta>> ObtenerOrdenesActivasParaDeltaAsync(TipoOrden tipoOrden, int maxRegistros, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenParaValidacionDelta>>(Array.Empty<OrdenParaValidacionDelta>());
        public Task<IReadOnlyList<OrdenDeltaItem>> ObtenerDeltaSyncAsync(DateTime desdeUtc, int? personaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenDeltaItem>>(Array.Empty<OrdenDeltaItem>());
        public Task<IReadOnlyList<OrdenAsignadaMovilItem>> ObtenerOrdenesAsignadasMovilAsync(int personaId, bool permiteCortes, bool permiteReconexiones, CancellationToken ct) => Task.FromResult<IReadOnlyList<OrdenAsignadaMovilItem>>(Array.Empty<OrdenAsignadaMovilItem>());
        public Task<bool> RegistrarEjecucionAsync(long ordenId, int lectura, string? observacion, string? fotoRuta, Coordenada ubicacion, bool validadoOffline, DateTime fechaEjecucionUtc, CancellationToken ct)
        {
            if (Ordenes.TryGetValue(ordenId, out var o))
            {
                o.Estado = EstadoOrden.Ejecutada;
                return Task.FromResult(true);
            }
            return Task.FromResult(false);
        }
        public Task<Orden> InsertarReconexionEnVivoAsync(Orden orden, CancellationToken ct)
        {
            orden.OrdenId = _seq++;
            Ordenes[orden.OrdenId] = orden;
            return Task.FromResult(orden);
        }
        public Task<IReadOnlyList<Orden>> ObtenerReconexionesActivasPorZonaAsync(int zonaId, CancellationToken ct) => Task.FromResult<IReadOnlyList<Orden>>(Array.Empty<Orden>());
        public Task<IReadOnlyList<Orden>> ObtenerReconexionesRecientesAsync(DateTime desdeUtc, CancellationToken ct) => Task.FromResult<IReadOnlyList<Orden>>(Array.Empty<Orden>());
    }

    private sealed class InMemoryTrackingRepo : IRepositorioTracking
    {
        public Task RegistrarUbicacionAsync(int personaId, ReporteUbicacionRequest request, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<OperarioUbicacionEnVivoDto>> ObtenerUltimasUbicacionesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<OperarioUbicacionEnVivoDto>>(Array.Empty<OperarioUbicacionEnVivoDto>());
    }

    private sealed class InMemoryOperariosRepo : IRepositorioOperarios
    {
        public Task<IReadOnlyList<OperarioListItemDto>> ListarAsync(bool? soloActivos, string? rol, string? buscar, CancellationToken ct) => Task.FromResult<IReadOnlyList<OperarioListItemDto>>(Array.Empty<OperarioListItemDto>());
        public Task<int> CrearAsync(CrearOperarioRequest request, string passwordHash, CancellationToken ct) => Task.FromResult(1);
        public Task<bool> ActualizarAsync(int personaId, ActualizarOperarioRequest request, string? nuevoPasswordHash, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> CambiarEstadoAsync(int personaId, bool activo, CancellationToken ct) => Task.FromResult(true);
        public Task<IReadOnlyList<string>> ObtenerRolesPersonaAsync(int personaId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<string>>(new[] { personaId == 20 ? RolesSistema.Cortador : RolesSistema.Reconectador });
    }

    private sealed class StubNotifier : INotificacionReconexionService
    {
        public Task NotificarNuevasReconexionesAsync(IReadOnlyList<OrdenMovilDto> reconexiones, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StubHubContext : IHubContext<MonitoreoHub>
    {
        public RecordingProxy Proxy { get; } = new();
        public IHubClients Clients => new StubClients(Proxy);
        public IGroupManager Groups => throw new NotImplementedException();
    }

    private sealed class StubClients : IHubClients
    {
        private readonly IClientProxy _proxy;
        public StubClients(IClientProxy proxy) => _proxy = proxy;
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

    private sealed class RecordingProxy : IClientProxy
    {
        public List<(string Method, object?[] Args)> Eventos { get; } = new();
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            Eventos.Add((method, args));
            return Task.CompletedTask;
        }
    }
}
