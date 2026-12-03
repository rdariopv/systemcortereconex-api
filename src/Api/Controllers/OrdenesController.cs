using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Helpers;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Application.Services;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Api.Controllers;

[ApiController]
[Route("api/ordenes")]
[Authorize]
public sealed class OrdenesController : ControllerBase
{
    private readonly ValidacionQrJustInTimeService _validacionQr;
    private readonly IRepositorioOrdenes _repositorio;
    private readonly IRepositorioReportes _reportesRepo;
    private readonly IConfiguration _configuration;
    private readonly INotificacionReconexionService? _notificador;
    private readonly IRoutingEngine? _routingEngine;

    public OrdenesController(
        ValidacionQrJustInTimeService validacionQr,
        IRepositorioOrdenes repositorio,
        IRepositorioReportes reportesRepo,
        IConfiguration configuration,
        INotificacionReconexionService? notificador = null,
        IRoutingEngine? routingEngine = null)
    {
        _validacionQr = validacionQr;
        _repositorio = repositorio;
        _reportesRepo = reportesRepo;
        _configuration = configuration;
        _notificador = notificador;
        _routingEngine = routingEngine;
    }

    [HttpGet("mis-ordenes")]
    public async Task<ActionResult<IReadOnlyList<OrdenMovilDto>>> ObtenerMisOrdenes(CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue("persona_id"), out var personaId))
        {
            return Unauthorized();
        }

        var esHibrido = User.IsInRole(RolesSistema.Hibrido) || User.IsInRole(RolesSistema.Admin) || User.IsInRole(RolesSistema.Supervisor);
        var permiteCortes = esHibrido || User.IsInRole(RolesSistema.Cortador);
        var permiteReconexiones = esHibrido || User.IsInRole(RolesSistema.Reconectador);

        var items = await _repositorio.ObtenerOrdenesAsignadasMovilAsync(personaId, permiteCortes, permiteReconexiones, ct);
        return Ok(items.Select(x => new OrdenMovilDto(
            x.OrdenId,
            x.TipoOrden,
            x.NumeroOrdenWs,
            x.CodigoSocio,
            x.CodigoRuta,
            x.Periodo,
            x.Medidor,
            x.ClienteNombre,
            x.Direccion,
            x.DeudaReferencial,
            x.Latitud,
            x.Longitud,
            x.ZonaId,
            x.Estado,
            x.Prioridad,
            x.OrdenRutaSecuencia,
            x.FechaActualizacionUtc)).ToList());
    }

    /// <summary>
    /// Retorna la geometría vial (ruta.Shape calculada con Itinero sobre bolivia.routerdb)
    /// siguiendo las calles entre la ubicación del operario y sus órdenes activas.
    /// </summary>
    [HttpGet("mi-ruta-vial")]
    public async Task<ActionResult<RutaVialMovilDto>> ObtenerMiRutaVial(
        [FromQuery] double? lat,
        [FromQuery] double? lon,
        CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue("persona_id"), out var personaId))
        {
            return Unauthorized();
        }

        var esHibrido = User.IsInRole(RolesSistema.Hibrido) || User.IsInRole(RolesSistema.Admin) || User.IsInRole(RolesSistema.Supervisor);
        var permiteCortes = esHibrido || User.IsInRole(RolesSistema.Cortador);
        var permiteReconexiones = esHibrido || User.IsInRole(RolesSistema.Reconectador);

        var items = await _repositorio.ObtenerOrdenesAsignadasMovilAsync(personaId, permiteCortes, permiteReconexiones, ct);
        if (items.Count == 0)
        {
            return Ok(new RutaVialMovilDto(0, 0, Array.Empty<double[]>()));
        }

        var tieneGps = lat is double uLat && lon is double uLon && new Coordenada(uLat, uLon).EsGeograficamenteValida();
        var inicio = tieneGps ? new Coordenada(lat!.Value, lon!.Value) : new Coordenada(items[0].Latitud, items[0].Longitud);

        var ordenadas = GeoRouteOptimizerHelper.OptimizarRutaMasCorta(
            inicio,
            items,
            x => new Coordenada(x.Latitud, x.Longitud));

        var waypoints = new List<Coordenada>(ordenadas.Count + 1);
        if (tieneGps)
        {
            waypoints.Add(inicio);
        }
        waypoints.AddRange(ordenadas.Select(x => new Coordenada(x.Latitud, x.Longitud)));

        if (_routingEngine is not null && waypoints.Count >= 2)
        {
            if (!_routingEngine.EstaListo)
            {
                await _routingEngine.InicializarAsync(ct);
            }

            if (_routingEngine.EstaListo)
            {
                var rutaItinero = _routingEngine.CalcularRutaBase(waypoints);
                if (rutaItinero.Exitoso && rutaItinero.Geometria.Count >= 2)
                {
                    return Ok(new RutaVialMovilDto(
                        Math.Round(rutaItinero.DistanciaTotalMetros, 1),
                        Math.Round(rutaItinero.TiempoEstimadoSegundos, 1),
                        rutaItinero.Geometria.Select(c => new[] { c.Latitud, c.Longitud }).ToList()));
                }
            }
        }

        return Ok(new RutaVialMovilDto(
            0,
            0,
            waypoints.Select(c => new[] { c.Latitud, c.Longitud }).ToList()));
    }

    [HttpGet("mapa")]
    [Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
    public async Task<ActionResult<IReadOnlyList<OrdenMapaPinDto>>> ObtenerOrdenesMapa(
        [FromQuery] int? periodo,
        [FromQuery] TipoOrden? tipoOrden,
        [FromQuery] EstadoOrden? estado,
        [FromQuery] int? zonaId,
        [FromQuery] int? personaId,
        CancellationToken ct)
    {
        var pins = await _reportesRepo.ObtenerOrdenesMapaAsync(periodo, tipoOrden, estado, zonaId, personaId, ct);
        return Ok(pins);
    }

    [HttpGet]
    [Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
    public async Task<ActionResult<PagedResultDto<OrdenListadoItemDto>>> ObtenerOrdenesPaginadas(
        [FromQuery] int? periodo,
        [FromQuery] TipoOrden? tipoOrden,
        [FromQuery] EstadoOrden? estado,
        [FromQuery] int? zonaId,
        [FromQuery] string? buscar,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var result = await _reportesRepo.ObtenerOrdenesPaginadasAsync(periodo, tipoOrden, estado, zonaId, buscar, page, pageSize, ct);
        return Ok(result);
    }

    /// <summary>
    /// Validación síncrona Just-In-Time de pago acreditado (QR simple, efectivo, tarjeta, etc.)
    /// contra el Web Service SOAP institucional.
    /// </summary>
    [HttpPost("{ordenId:long}/validar-pago")]
    [HttpPost("{ordenId:long}/validar-qr")]
    [Authorize(Roles = $"{RolesSistema.Cortador},{RolesSistema.Hibrido},{RolesSistema.Admin},{RolesSistema.Supervisor}")]
    public async Task<ActionResult<ValidarQrResponse>> ValidarPagoAntesDeCorte(
        long ordenId,
        [FromBody] ValidarQrRequest request,
        CancellationToken ct)
    {
        int? personaId = int.TryParse(User.FindFirstValue("persona_id"), out var pid) ? pid : null;
        var result = await _validacionQr.ValidarAntesDeCorteAsync(ordenId, personaId, request, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("delta-sync")]
    public async Task<ActionResult<IReadOnlyList<OrdenDeltaItem>>> ObtenerDeltaSync(
        [FromQuery] DateTime? desdeUtc,
        CancellationToken ct)
    {
        var desde = desdeUtc ?? DateTime.UtcNow.AddHours(-12);
        int? personaId = User.IsInRole(RolesSistema.Admin) || User.IsInRole(RolesSistema.Supervisor)
            ? null
            : int.TryParse(User.FindFirstValue("persona_id"), out var pid) ? pid : null;

        var items = await _repositorio.ObtenerDeltaSyncAsync(desde, personaId, ct);
        return Ok(items);
    }

    [HttpPost("{ordenId:long}/ejecucion")]
    [Authorize(Roles = $"{RolesSistema.Cortador},{RolesSistema.Reconectador},{RolesSistema.Hibrido},{RolesSistema.Admin}")]
    public async Task<IActionResult> RegistrarEjecucion(
        long ordenId,
        [FromBody] RegistrarEjecucionRequest request,
        CancellationToken ct)
    {
        var coord = new Coordenada(request.Latitud, request.Longitud);
        if (!coord.EsGeograficamenteValida())
        {
            return BadRequest(new { mensaje = "Coordenadas GPS inválidas." });
        }

        var ok = await _repositorio.RegistrarEjecucionAsync(
            ordenId,
            request.Lectura,
            request.Observacion,
            request.FotoRuta,
            coord,
            request.ValidadoOffline,
            request.FechaEjecucionUtc ?? DateTime.UtcNow,
            ct);

        return ok ? NoContent() : Conflict(new { mensaje = "La orden no existe o fue cancelada por pago QR." });
    }

    [HttpPost("{ordenId:long}/foto")]
    [Authorize(Roles = $"{RolesSistema.Cortador},{RolesSistema.Reconectador},{RolesSistema.Hibrido},{RolesSistema.Admin}")]
    [RequestSizeLimit(10_485_760)]
    public async Task<ActionResult<FotoSubidaResponse>> SubirFotoEvidencia(
        long ordenId,
        IFormFile? archivo,
        CancellationToken ct)
    {
        if (archivo is null || archivo.Length == 0)
        {
            return BadRequest(new { mensaje = "Debe adjuntar una fotografía válida." });
        }

        var ext = Path.GetExtension(archivo.FileName).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png"))
        {
            return BadRequest(new { mensaje = "Formato de imagen no soportado. Use JPG o PNG." });
        }

        var baseFolder = _configuration["Storage:EvidenciasPath"]
            ?? Path.Combine(AppContext.BaseDirectory, "uploads", "evidencias");
        Directory.CreateDirectory(baseFolder);

        var fileName = $"orden_{ordenId}_{DateTime.UtcNow:yyyyMMddHHmmssfff}{ext}";
        var fullPath = Path.Combine(baseFolder, fileName);

        await using (var fs = System.IO.File.Create(fullPath))
        {
            await archivo.CopyToAsync(fs, ct);
        }

        var relativePath = Path.Combine("uploads", "evidencias", fileName).Replace('\\', '/');
        return Ok(new FotoSubidaResponse(relativePath));
    }

    /// <summary>
    /// Verifica la vigencia de una orden antes de registrar el restablecimiento de servicio (reconexión).
    /// </summary>
    [HttpGet("{ordenId:long}/estado")]
    public async Task<ActionResult<EstadoVigenciaOrdenDto>> ObtenerEstadoVigencia(
        long ordenId,
        CancellationToken ct)
    {
        var orden = await _repositorio.ObtenerPorIdAsync(ordenId, ct);
        if (orden is null)
        {
            return NotFound();
        }

        var (vigente, motivo) = orden.Estado switch
        {
            EstadoOrden.Pendiente or EstadoOrden.Asignada or EstadoOrden.EnRuta =>
                (true, "Orden vigente para atención en campo."),
            EstadoOrden.CanceladoPorPago =>
                (false, "La orden fue cancelada por pago acreditado."),
            EstadoOrden.Ejecutada =>
                (false, "La orden ya fue ejecutada previamente."),
            EstadoOrden.Observada =>
                (false, "La orden se encuentra observada."),
            _ => (false, "Estado de orden no habilitado para ejecución.")
        };

        return Ok(new EstadoVigenciaOrdenDto(
            orden.OrdenId,
            orden.TipoOrden,
            orden.Estado,
            vigente,
            motivo,
            DateTime.UtcNow));
    }

    /// <summary>
    /// Crea e inyecta una orden de reconexión urgente en vivo (por pago validado o despacho manual)
    /// y notifica inmediatamente a los operarios por SignalR.
    /// </summary>
    [HttpPost("reconexiones")]
    [Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
    public async Task<ActionResult<OrdenMovilDto>> CrearReconexionEnVivo(
        [FromBody] CrearReconexionEnVivoRequest request,
        CancellationToken ct)
    {
        var coord = new Coordenada(request.Latitud, request.Longitud);
        if (!coord.EsGeograficamenteValida())
        {
            return BadRequest(new { mensaje = "Coordenadas GPS inválidas para la reconexión." });
        }

        var numeroWs = request.NumeroOrdenWs
            ?? (int)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() % int.MaxValue);

        var orden = new Orden
        {
            TipoOrden = TipoOrden.Reconexion,
            NumeroOrdenWs = numeroWs,
            CodigoSocio = request.CodigoSocio,
            CodigoRuta = request.CodigoRuta,
            Periodo = request.Periodo,
            Medidor = request.Medidor,
            ClienteNombre = request.ClienteNombre,
            Direccion = request.Direccion,
            DeudaReferencial = 0m,
            UbicacionOriginal = coord,
            UbicacionSnapped = coord,
            ZonaId = request.ZonaId,
            PersonaAsignadaId = request.PersonaAsignadaId,
            Estado = request.PersonaAsignadaId.HasValue ? EstadoOrden.Asignada : EstadoOrden.Pendiente,
            Prioridad = PrioridadOrden.Alta,
            FechaIngesta = DateTime.UtcNow,
            FechaActualizacion = DateTime.UtcNow
        };

        var guardada = await _repositorio.InsertarReconexionEnVivoAsync(orden, ct);
        var dto = guardada.ToMovilDto();

        if (_notificador is not null)
        {
            await _notificador.NotificarNuevasReconexionesAsync(new[] { dto }, ct);
        }

        return Created($"/api/ordenes/{dto.OrdenId}/estado", dto);
    }
}
