using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Domain.Enums;

namespace SystemCorteReconex.Api.Controllers;

[ApiController]
[Route("api/reportes")]
[Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
public sealed class ReportesController : ControllerBase
{
    private readonly IRepositorioReportes _repositorio;

    public ReportesController(IRepositorioReportes repositorio)
    {
        _repositorio = repositorio;
    }

    [HttpGet("resumen")]
    public async Task<ActionResult<ResumenOperativoDto>> ObtenerResumen(
        [FromQuery] int? periodo,
        CancellationToken ct)
    {
        var resumen = await _repositorio.ObtenerResumenAsync(periodo, ct);
        return Ok(resumen);
    }

    [HttpGet("tiempos-atencion")]
    public async Task<ActionResult<IReadOnlyList<TiempoAtencionItemDto>>> ObtenerTiemposAtencion(
        [FromQuery] int? periodo,
        CancellationToken ct)
    {
        var items = await _repositorio.ObtenerTiemposAtencionAsync(periodo, ct);
        return Ok(items);
    }

    [HttpGet("rutas-itinero")]
    public async Task<ActionResult<IReadOnlyList<RutaItineroReporteDto>>> ObtenerRutasItinero(CancellationToken ct)
    {
        var items = await _repositorio.ObtenerRutasItineroAsync(ct);
        return Ok(items);
    }

    [HttpGet("cortes-evitados")]
    public async Task<ActionResult<IReadOnlyList<CorteEvitadoItemDto>>> ObtenerCortesEvitados(
        [FromQuery] int? periodo,
        [FromQuery] int maxRegistros = 500,
        CancellationToken ct = default)
    {
        var items = await _repositorio.ObtenerCortesEvitadosAsync(periodo, maxRegistros, ct);
        return Ok(items);
    }
}
