using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Api.Hubs;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Api.Controllers;

/// <summary>
/// Módulo de Simulación en Vivo (Modo Demo / Pruebas de Campo) sobre datos reales aislados (PeriodoDemo).
/// </summary>
[ApiController]
[Route("api/demo")]
[Authorize]
public sealed class DemoController : ControllerBase
{
    private readonly IRepositorioDemo _demoRepo;
    private readonly IRepositorioOrdenes _ordenesRepo;
    private readonly IRepositorioTracking _trackingRepo;
    private readonly IRepositorioOperarios _operariosRepo;
    private readonly IHubContext<MonitoreoHub> _hub;
    private readonly INotificacionReconexionService _notificador;
    private readonly DemoSimulationOptions _options;

    public DemoController(
        IRepositorioDemo demoRepo,
        IRepositorioOrdenes ordenesRepo,
        IRepositorioTracking trackingRepo,
        IRepositorioOperarios operariosRepo,
        IHubContext<MonitoreoHub> hub,
        INotificacionReconexionService notificador,
        IOptions<DemoSimulationOptions> options)
    {
        _demoRepo = demoRepo;
        _ordenesRepo = ordenesRepo;
        _trackingRepo = trackingRepo;
        _operariosRepo = operariosRepo;
        _hub = hub;
        _notificador = notificador;
        _options = options.Value;
    }

    [HttpGet("estado")]
    public async Task<ActionResult<DemoEstadoDto>> ObtenerEstado(CancellationToken ct)
    {
        var estado = await _demoRepo.ObtenerEstadoDemoAsync(_options.PeriodoDemo, _options.Habilitado, ct);
        return Ok(estado);
    }

    [HttpPost("sembrar-escenario")]
    public async Task<ActionResult<SembrarDemoResponse>> SembrarEscenario(
        [FromBody] SembrarDemoRequest request,
        CancellationToken ct)
    {
        if (!_options.Habilitado)
        {
            return StatusCode(403, new { mensaje = "El Modo Demo está deshabilitado en este servidor." });
        }

        if (!int.TryParse(User.FindFirstValue("persona_id"), out var currentPersonaId))
        {
            return Unauthorized();
        }

        var esAdminOSup = User.IsInRole(RolesSistema.Admin) || User.IsInRole(RolesSistema.Supervisor);
        var personaObjetivo = esAdminOSup && request.PersonaId.HasValue
            ? request.PersonaId.Value
            : currentPersonaId;

        var baseCoord = new Coordenada(request.LatitudBase, request.LongitudBase);
        if (!baseCoord.EsGeograficamenteValida())
        {
            return BadRequest(new { mensaje = "Coordenadas base inválidas." });
        }

        var cortes = Math.Clamp(request.CantidadCortes, 0, 20);
        var reconexiones = Math.Clamp(request.CantidadReconexiones, 0, 10);
        var ordenes = new List<Orden>(cortes + reconexiones);
        var seed = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 100_000);

        // Desplazamientos suaves ~150m–550m alrededor del punto base (Santa Cruz)
        (double dLat, double dLon)[] offsets =
        [
            (0.0014, 0.0011),
            (-0.0018, 0.0016),
            (0.0022, -0.0015),
            (-0.0012, -0.0022),
            (0.0028, 0.0005),
            (-0.0025, 0.0008)
        ];

        for (var i = 0; i < cortes; i++)
        {
            var off = offsets[i % offsets.Length];
            var lat = Math.Round(request.LatitudBase + off.dLat * (1 + i * 0.25), 6);
            var lon = Math.Round(request.LongitudBase + off.dLon * (1 + i * 0.25), 6);
            ordenes.Add(new Orden
            {
                TipoOrden = TipoOrden.Corte,
                NumeroOrdenWs = 800_000 + seed + i + 1,
                CodigoSocio = 70_000 + seed + i + 1,
                CodigoRuta = 999,
                Periodo = _options.PeriodoDemo,
                Medidor = $"DEMO-C{i + 1}",
                ClienteNombre = $"Cliente Demo Corte #{i + 1}",
                Direccion = $"Manzana Demo {i + 1}, Zona Prueba Campo",
                DeudaReferencial = 240.00m + (i * 55m),
                UbicacionOriginal = new Coordenada(lat, lon),
                PersonaAsignadaId = personaObjetivo,
                Estado = EstadoOrden.Asignada,
                Prioridad = PrioridadOrden.Normal,
                FechaIngesta = DateTime.UtcNow,
                FechaActualizacion = DateTime.UtcNow
            });
        }

        for (var i = 0; i < reconexiones; i++)
        {
            var off = offsets[(cortes + i) % offsets.Length];
            var lat = Math.Round(request.LatitudBase - off.dLat * 1.4, 6);
            var lon = Math.Round(request.LongitudBase - off.dLon * 1.4, 6);
            ordenes.Add(new Orden
            {
                TipoOrden = TipoOrden.Reconexion,
                NumeroOrdenWs = 850_000 + seed + i + 1,
                CodigoSocio = 75_000 + seed + i + 1,
                CodigoRuta = 999,
                Periodo = _options.PeriodoDemo,
                Medidor = $"DEMO-R{i + 1}",
                ClienteNombre = $"Cliente Demo Reconexión #{i + 1}",
                Direccion = $"Av. Demo Reconexión #{i + 1}",
                DeudaReferencial = 0m,
                UbicacionOriginal = new Coordenada(lat, lon),
                PersonaAsignadaId = personaObjetivo,
                Estado = EstadoOrden.Asignada,
                Prioridad = PrioridadOrden.Alta,
                FechaIngesta = DateTime.UtcNow,
                FechaActualizacion = DateTime.UtcNow
            });
        }

        var guardadas = await _demoRepo.SembrarOrdenesDemoAsync(ordenes, ct);
        var dtos = guardadas.Select(o => o.ToMovilDto()).ToList();

        var reconDtos = dtos.Where(o => o.TipoOrden == TipoOrden.Reconexion).ToList();
        if (reconDtos.Count > 0)
        {
            await _notificador.NotificarNuevasReconexionesAsync(reconDtos, ct);
        }

        return Ok(new SembrarDemoResponse(_options.PeriodoDemo, personaObjetivo, dtos));
    }

    [HttpPost("simular-pago-qr/{ordenId:long}")]
    public async Task<ActionResult<SimularPagoDemoResponse>> SimularPagoQr(
        long ordenId,
        CancellationToken ct)
    {
        if (!_options.Habilitado)
        {
            return StatusCode(403, new { mensaje = "El Modo Demo está deshabilitado en este servidor." });
        }

        var orden = await _ordenesRepo.ObtenerPorIdAsync(ordenId, ct);
        if (orden is null)
        {
            return NotFound(new { mensaje = $"Orden {ordenId} no encontrada." });
        }

        await _ordenesRepo.MarcarCanceladoPorPagoAsync(ordenId, ct);

        int? personaId = int.TryParse(User.FindFirstValue("persona_id"), out var pid) ? pid : null;
        await _ordenesRepo.RegistrarAuditoriaQrAsync(new AuditoriaQr
        {
            OrdenId = orden.OrdenId,
            CodigoSocio = orden.CodigoSocio,
            TipoValidacion = TipoValidacionQr.JustInTime,
            WebMethodInvocado = "DEMO_SIMULADOR_PAGO_QR",
            PagoDetectado = true,
            ValidadoOffline = false,
            DetalleRespuesta = "Pago QR simulado en Modo Demo",
            PersonaId = personaId,
            FechaConsulta = DateTime.UtcNow
        }, ct);

        var resp = new SimularPagoDemoResponse(
            orden.OrdenId,
            orden.CodigoSocio,
            EstadoOrden.CanceladoPorPago,
            $"Pago QR simulado para Socio {orden.CodigoSocio}. Orden marcada como CanceladoPorPago.");

        await _hub.Clients.All.SendAsync("OrdenCanceladaDemo", resp, ct);
        return Ok(resp);
    }

    [HttpPost("inyectar-reconexion")]
    public async Task<ActionResult<OrdenMovilDto>> InyectarReconexionEnVivo(
        [FromBody] InyectarReconexionDemoRequest request,
        CancellationToken ct)
    {
        if (!_options.Habilitado)
        {
            return StatusCode(403, new { mensaje = "El Modo Demo está deshabilitado en este servidor." });
        }

        if (!int.TryParse(User.FindFirstValue("persona_id"), out var currentPersonaId))
        {
            return Unauthorized();
        }

        var esAdminOSup = User.IsInRole(RolesSistema.Admin) || User.IsInRole(RolesSistema.Supervisor);
        var personaObjetivo = esAdminOSup && request.PersonaId.HasValue
            ? request.PersonaId.Value
            : currentPersonaId;

        var lat = request.Latitud ?? -17.781250;
        var lon = request.Longitud ?? -63.180150;
        var coord = new Coordenada(lat, lon);
        if (!coord.EsGeograficamenteValida())
        {
            return BadRequest(new { mensaje = "Coordenadas inválidas para reconexión demo." });
        }

        var seed = (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 1_000_000);
        var orden = new Orden
        {
            TipoOrden = TipoOrden.Reconexion,
            NumeroOrdenWs = 890_000 + seed,
            CodigoSocio = 79_000 + (seed % 10_000),
            CodigoRuta = 999,
            Periodo = _options.PeriodoDemo,
            Medidor = $"DEMO-URG-{seed % 1000}",
            ClienteNombre = string.IsNullOrWhiteSpace(request.ClienteNombre)
                ? $"Reconexión Demo Vivo #{seed % 1000}"
                : request.ClienteNombre.Trim(),
            Direccion = string.IsNullOrWhiteSpace(request.Direccion)
                ? "Zona Demo Campo (Pago Validado en Vivo)"
                : request.Direccion.Trim(),
            DeudaReferencial = 0m,
            UbicacionOriginal = coord,
            UbicacionSnapped = coord,
            PersonaAsignadaId = personaObjetivo,
            Estado = EstadoOrden.Asignada,
            Prioridad = PrioridadOrden.Alta,
            FechaIngesta = DateTime.UtcNow,
            FechaActualizacion = DateTime.UtcNow
        };

        var guardada = await _ordenesRepo.InsertarReconexionEnVivoAsync(orden, ct);
        var dto = guardada.ToMovilDto();

        await _notificador.NotificarNuevasReconexionesAsync(new[] { dto }, ct);
        return Created($"/api/ordenes/{dto.OrdenId}/estado", dto);
    }

    [HttpPost("simular-gps")]
    [Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
    public async Task<ActionResult<OperarioUbicacionEnVivoDto>> SimularGpsOperario(
        [FromBody] SimularGpsDemoRequest request,
        CancellationToken ct)
    {
        if (!_options.Habilitado)
        {
            return StatusCode(403, new { mensaje = "El Modo Demo está deshabilitado en este servidor." });
        }

        var coord = new Coordenada(request.Latitud, request.Longitud);
        if (!coord.EsGeograficamenteValida())
        {
            return BadRequest(new { mensaje = "Coordenadas GPS inválidas." });
        }

        var reporte = new ReporteUbicacionRequest(
            request.Latitud,
            request.Longitud,
            request.VelocidadKmh,
            request.PrecisionMetros,
            request.BateriaPorcentaje);

        await _trackingRepo.RegistrarUbicacionAsync(request.PersonaId, reporte, ct);
        var roles = await _operariosRepo.ObtenerRolesPersonaAsync(request.PersonaId, ct);
        var nombre = await _demoRepo.ObtenerNombrePersonaAsync(request.PersonaId, ct)
            ?? $"Operario Demo #{request.PersonaId}";

        var payload = new OperarioUbicacionEnVivoDto(
            request.PersonaId,
            nombre,
            roles,
            request.Latitud,
            request.Longitud,
            request.VelocidadKmh,
            request.PrecisionMetros,
            request.BateriaPorcentaje,
            DateTime.UtcNow);

        await _hub.Clients.All.SendAsync("UbicacionActualizada", payload, ct);
        return Ok(payload);
    }

    [HttpPost("limpiar")]
    [Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
    public async Task<ActionResult<LimpiarDemoResponse>> LimpiarEscenario(CancellationToken ct)
    {
        if (!_options.Habilitado)
        {
            return StatusCode(403, new { mensaje = "El Modo Demo está deshabilitado en este servidor." });
        }

        var res = await _demoRepo.LimpiarOrdenesDemoAsync(_options.PeriodoDemo, ct);
        return Ok(res);
    }
}
