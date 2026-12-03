using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Domain.Enums;

namespace SystemCorteReconex.Api.Controllers;

[ApiController]
[Route("api/configuracion")]
[Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
public sealed class ConfiguracionController : ControllerBase
{
    private readonly IRepositorioConfiguracion _repositorio;

    public ConfiguracionController(IRepositorioConfiguracion repositorio)
    {
        _repositorio = repositorio;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ParametroOperacionDto>>> Listar(CancellationToken ct)
    {
        var items = await _repositorio.ListarParametrosAsync(ct);
        return Ok(items);
    }

    [HttpGet("movil")]
    [Authorize]
    public async Task<ActionResult<ConfiguracionMovilDto>> ObtenerConfiguracionMovil(CancellationToken ct)
    {
        var radioRaw = await _repositorio.ObtenerValorAsync("RadioGeocercaMetros", ct);
        var deltaRaw = await _repositorio.ObtenerValorAsync("IntervaloDeltaSyncSegundos", ct);

        var radio = int.TryParse(radioRaw, out var r) && r > 0 ? r : 50;
        var delta = int.TryParse(deltaRaw, out var d) && d >= 60 ? d : 180;

        return Ok(new ConfiguracionMovilDto(radio, delta));
    }

    [HttpPut]
    public async Task<ActionResult<object>> Actualizar(
        [FromBody] ActualizarParametrosRequest request,
        CancellationToken ct)
    {
        var actualizados = await _repositorio.ActualizarParametrosAsync(request.Parametros, ct);
        return Ok(new { actualizados });
    }
}
