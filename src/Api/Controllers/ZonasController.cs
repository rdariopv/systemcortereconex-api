using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Helpers;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Api.Controllers;

[ApiController]
[Route("api/zonas")]
[Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
public sealed class ZonasController : ControllerBase
{
    private readonly IRepositorioZonas _repositorio;
    private readonly IRoutingEngine _routingEngine;
    private readonly IRepositorioOrdenes? _ordenesRepo;
    private readonly INotificacionReconexionService? _notificador;

    public ZonasController(
        IRepositorioZonas repositorio,
        IRoutingEngine routingEngine,
        IRepositorioOrdenes? ordenesRepo = null,
        INotificacionReconexionService? notificador = null)
    {
        _repositorio = repositorio;
        _routingEngine = routingEngine;
        _ordenesRepo = ordenesRepo;
        _notificador = notificador;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ZonaDto>>> Listar(CancellationToken ct)
    {
        var zonas = await _repositorio.ListarZonasAsync(ct);
        return Ok(zonas);
    }

    [HttpPost]
    public async Task<ActionResult<ZonaDto>> Crear([FromBody] GuardarZonaRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Nombre))
        {
            return BadRequest(new { mensaje = "El nombre de la zona es obligatorio." });
        }

        string wkt;
        try
        {
            wkt = GeoJsonWktConverter.PolygonGeoJsonToWkt(request.GeoJson);
        }
        catch (Exception ex)
        {
            return BadRequest(new { mensaje = $"GeoJSON inválido: {ex.Message}" });
        }

        var zonaId = await _repositorio.CrearZonaAsync(request, wkt, ct);

        if (request.PersonaAsignadaId.HasValue)
        {
            await _repositorio.AsignarOrdenesPorPoligonoAsync(zonaId, request.PersonaAsignadaId, ct);
            await NotificarReconexionesZonaAsync(zonaId, ct);
        }

        var creada = await _repositorio.ObtenerPorIdAsync(zonaId, ct);
        return CreatedAtAction(nameof(Listar), new { zonaId }, creada);
    }

    [HttpPut("{zonaId:int}")]
    public async Task<ActionResult<ZonaDto>> Actualizar(
        int zonaId,
        [FromBody] GuardarZonaRequest request,
        CancellationToken ct)
    {
        string wkt;
        try
        {
            wkt = GeoJsonWktConverter.PolygonGeoJsonToWkt(request.GeoJson);
        }
        catch (Exception ex)
        {
            return BadRequest(new { mensaje = $"GeoJSON inválido: {ex.Message}" });
        }

        var ok = await _repositorio.ActualizarZonaAsync(zonaId, request, wkt, ct);
        if (!ok)
        {
            return NotFound();
        }

        var actualizada = await _repositorio.ObtenerPorIdAsync(zonaId, ct);
        return Ok(actualizada);
    }

    [HttpDelete("{zonaId:int}")]
    public async Task<IActionResult> Eliminar(int zonaId, CancellationToken ct)
    {
        var ok = await _repositorio.EliminarZonaAsync(zonaId, ct);
        return ok ? NoContent() : NotFound();
    }

    [HttpPost("{zonaId:int}/asignar-ordenes")]
    public async Task<ActionResult<ResultadoAsignacionZonaDto>> AsignarOrdenes(
        int zonaId,
        [FromBody] AsignarZonaRequest? request,
        CancellationToken ct)
    {
        var resultado = await _repositorio.AsignarOrdenesPorPoligonoAsync(zonaId, request?.PersonaId, ct);
        if (resultado is null)
        {
            return NotFound();
        }

        await NotificarReconexionesZonaAsync(zonaId, ct);
        return Ok(resultado);
    }

    private async Task NotificarReconexionesZonaAsync(int zonaId, CancellationToken ct)
    {
        if (_ordenesRepo is null || _notificador is null)
        {
            return;
        }

        var reconexiones = await _ordenesRepo.ObtenerReconexionesActivasPorZonaAsync(zonaId, ct);
        if (reconexiones.Count > 0)
        {
            await _notificador.NotificarNuevasReconexionesAsync(
                reconexiones.Select(o => o.ToMovilDto()).ToList(),
                ct);
        }
    }

    [HttpPost("{zonaId:int}/calcular-ruta-itinero")]
    public async Task<ActionResult<RutaZonaCalculadaDto>> CalcularRutaItinero(int zonaId, CancellationToken ct)
    {
        var zona = await _repositorio.ObtenerPorIdAsync(zonaId, ct);
        if (zona is null)
        {
            return NotFound();
        }

        var coords = await _repositorio.ObtenerCoordenadasOrdenesZonaAsync(zonaId, ct);
        if (coords.Count < 2)
        {
            return BadRequest(new { mensaje = "La zona requiere al menos 2 órdenes activas para calcular ruta con Itinero." });
        }

        if (!_routingEngine.EstaListo)
        {
            await _routingEngine.InicializarAsync(ct);
        }

        // Ordenar por ruta más corta (Vecino Más Cercano + 2-Opt) y luego trazar sobre calles con Itinero
        var rawMuestra = coords.Take(100).Select(c => new Coordenada(c.Lat, c.Lon)).ToList();
        var muestra = GeoRouteOptimizerHelper.OptimizarRutaMasCorta(rawMuestra[0], rawMuestra, c => c);
        var ruta = _routingEngine.CalcularRutaBase(muestra);
        if (!ruta.Exitoso)
        {
            return BadRequest(new { mensaje = "Itinero no pudo resolver una ruta continua entre los puntos de la zona." });
        }

        var coordArrays = ruta.Geometria.Select(g => new[] { g.Latitud, g.Longitud }).ToList();
        var geomJson = JsonSerializer.Serialize(coordArrays);

        var rutaId = await _repositorio.GuardarRutaCalculadaAsync(
            zonaId,
            zona.PersonaAsignadaId,
            muestra.Count,
            ruta.DistanciaTotalMetros,
            ruta.TiempoEstimadoSegundos,
            geomJson,
            ct);

        return Ok(new RutaZonaCalculadaDto(
            rutaId,
            zonaId,
            zona.PersonaAsignadaId,
            muestra.Count,
            ruta.DistanciaTotalMetros,
            ruta.TiempoEstimadoSegundos,
            coordArrays,
            DateTime.UtcNow));
    }
}
