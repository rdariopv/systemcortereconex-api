using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Services;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Api.Controllers;

[ApiController]
[Route("api/sync")]
[Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
public sealed class SyncController : ControllerBase
{
    private readonly IngestaCortesService _ingestaCortes;
    private readonly SincronizacionReconexionesService _reconexiones;
    private readonly SnapToRoadService _snapService;
    private readonly IRoutingEngine _routingEngine;

    public SyncController(
        IngestaCortesService ingestaCortes,
        SincronizacionReconexionesService reconexiones,
        SnapToRoadService snapService,
        IRoutingEngine routingEngine)
    {
        _ingestaCortes = ingestaCortes;
        _reconexiones = reconexiones;
        _snapService = snapService;
        _routingEngine = routingEngine;
    }

    [HttpPost("ingesta-cortes")]
    public async Task<ActionResult<IngestaCortesResponse>> EjecutarIngestaCortes(
        [FromBody] IngestaCortesRequest request,
        CancellationToken ct)
    {
        var result = await _ingestaCortes.EjecutarIngestaAsync(request, ct);
        return Ok(result);
    }

    /// <summary>
    /// Marca de endpoint lista para sincronizar reconexiones cuando se enlace el WebMethod SOAP definitivo.
    /// </summary>
    [HttpPost("reconexiones")]
    public async Task<ActionResult<SincronizacionReconexionesResponse>> SincronizarReconexiones(
        [FromQuery] int? codigoRuta,
        [FromQuery] int? codigoSocio,
        [FromQuery] int? periodo,
        CancellationToken ct = default)
    {
        var result = await _reconexiones.SincronizarAsync(codigoRuta, codigoSocio, periodo, ct);
        return Ok(result);
    }

    [HttpPost("snap-to-road")]
    public async Task<ActionResult<object>> EjecutarSnapToRoad(
        [FromQuery] int maxRegistros = 25_000,
        CancellationToken ct = default)
    {
        var actualizados = await _snapService.ProcesarPendientesAsync(maxRegistros, ct);
        return Ok(new { actualizados, motorListo = _routingEngine.EstaListo });
    }

    [HttpPost("ruta-base")]
    public async Task<ActionResult<ResultadoRutaBase>> CalcularRutaBase(
        [FromBody] IReadOnlyList<Coordenada> puntos,
        CancellationToken ct)
    {
        if (!_routingEngine.EstaListo)
        {
            await _routingEngine.InicializarAsync(ct);
        }

        var ruta = _routingEngine.CalcularRutaBase(puntos);
        return ruta.Exitoso ? Ok(ruta) : BadRequest(ruta);
    }
}
