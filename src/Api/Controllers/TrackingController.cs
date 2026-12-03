using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using SystemCorteReconex.Api.Hubs;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Api.Controllers;

[ApiController]
[Route("api/tracking")]
[Authorize]
public sealed class TrackingController : ControllerBase
{
    private readonly IRepositorioTracking _repositorio;
    private readonly IRepositorioOperarios _operariosRepo;
    private readonly IHubContext<MonitoreoHub> _hub;

    public TrackingController(
        IRepositorioTracking repositorio,
        IRepositorioOperarios operariosRepo,
        IHubContext<MonitoreoHub> hub)
    {
        _repositorio = repositorio;
        _operariosRepo = operariosRepo;
        _hub = hub;
    }

    [HttpPost("ubicacion")]
    public async Task<IActionResult> ReportarUbicacion(
        [FromBody] ReporteUbicacionRequest request,
        CancellationToken ct)
    {
        var personaIdClaim = User.FindFirstValue("persona_id");
        if (!int.TryParse(personaIdClaim, out var personaId))
        {
            return Unauthorized();
        }

        var coord = new Coordenada(request.Latitud, request.Longitud);
        if (!coord.EsGeograficamenteValida())
        {
            return BadRequest(new { mensaje = "Coordenadas GPS inválidas." });
        }

        await _repositorio.RegistrarUbicacionAsync(personaId, request, ct);

        var roles = await _operariosRepo.ObtenerRolesPersonaAsync(personaId, ct);
        var nombre = User.FindFirstValue("nombre_completo") ?? User.Identity?.Name ?? $"Operario #{personaId}";

        var payload = new OperarioUbicacionEnVivoDto(
            personaId,
            nombre,
            roles,
            request.Latitud,
            request.Longitud,
            request.VelocidadKmh,
            request.PrecisionMetros,
            request.BateriaPorcentaje,
            DateTime.UtcNow);

        await _hub.Clients.All.SendAsync("UbicacionActualizada", payload, ct);
        return NoContent();
    }

    [HttpGet("operarios-activos")]
    [Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
    public async Task<ActionResult<IReadOnlyList<OperarioUbicacionEnVivoDto>>> ObtenerOperariosActivos(CancellationToken ct)
    {
        var items = await _repositorio.ObtenerUltimasUbicacionesAsync(ct);
        return Ok(items);
    }
}
