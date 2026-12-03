using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Infrastructure.Auth;

namespace SystemCorteReconex.Api.Controllers;

[ApiController]
[Route("api/operarios")]
[Authorize(Roles = $"{RolesSistema.Admin},{RolesSistema.Supervisor}")]
public sealed class OperariosController : ControllerBase
{
    private static readonly HashSet<string> RolesPermitidos = new(StringComparer.OrdinalIgnoreCase)
    {
        RolesSistema.Admin,
        RolesSistema.Supervisor,
        RolesSistema.Cortador,
        RolesSistema.Reconectador,
        RolesSistema.Hibrido
    };

    private readonly IRepositorioOperarios _repositorio;

    public OperariosController(IRepositorioOperarios repositorio)
    {
        _repositorio = repositorio;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<OperarioListItemDto>>> Listar(
        [FromQuery] bool? soloActivos,
        [FromQuery] string? rol,
        [FromQuery] string? buscar,
        CancellationToken ct)
    {
        var items = await _repositorio.ListarAsync(soloActivos, rol, buscar, ct);
        return Ok(items);
    }

    [HttpPost]
    public async Task<ActionResult<object>> Crear([FromBody] CrearOperarioRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { mensaje = "Username y Password son obligatorio." });
        }

        var rolesInvalidos = request.Roles.Where(r => !RolesPermitidos.Contains(r)).ToList();
        if (rolesInvalidos.Count > 0)
        {
            return BadRequest(new { mensaje = $"Roles inválidos: {string.Join(", ", rolesInvalidos)}" });
        }

        var hash = JwtTokenGenerator.HashPassword(request.Password);
        var personaId = await _repositorio.CrearAsync(request, hash, ct);
        return CreatedAtAction(nameof(Listar), new { personaId }, new { personaId });
    }

    [HttpPut("{personaId:int}")]
    public async Task<IActionResult> Actualizar(
        int personaId,
        [FromBody] ActualizarOperarioRequest request,
        CancellationToken ct)
    {
        var rolesInvalidos = request.Roles.Where(r => !RolesPermitidos.Contains(r)).ToList();
        if (rolesInvalidos.Count > 0)
        {
            return BadRequest(new { mensaje = $"Roles inválidos: {string.Join(", ", rolesInvalidos)}" });
        }

        string? nuevoHash = string.IsNullOrWhiteSpace(request.NuevoPassword)
            ? null
            : JwtTokenGenerator.HashPassword(request.NuevoPassword);

        var ok = await _repositorio.ActualizarAsync(personaId, request, nuevoHash, ct);
        return ok ? NoContent() : NotFound();
    }

    [HttpPatch("{personaId:int}/estado")]
    public async Task<IActionResult> CambiarEstado(
        int personaId,
        [FromBody] CambiarEstadoOperarioRequest request,
        CancellationToken ct)
    {
        var ok = await _repositorio.CambiarEstadoAsync(personaId, request.Activo, ct);
        return ok ? NoContent() : NotFound();
    }
}
