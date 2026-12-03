using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Infrastructure.Auth;

namespace SystemCorteReconex.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly IRepositorioAuth _authRepo;
    private readonly JwtTokenGenerator _jwtGenerator;

    public AuthController(IRepositorioAuth authRepo, JwtTokenGenerator jwtGenerator)
    {
        _authRepo = authRepo;
        _jwtGenerator = jwtGenerator;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var usuario = await _authRepo.ObtenerUsuarioPorUsernameAsync(request.Username, ct);
        if (usuario is null || !usuario.Activo || !JwtTokenGenerator.VerifyPassword(request.Password, usuario.PasswordHash))
        {
            return Unauthorized(new { mensaje = "Credenciales inválidas o usuario inactivo." });
        }

        var (token, expires) = _jwtGenerator.GenerarToken(usuario);
        return Ok(new LoginResponse(
            token,
            expires,
            usuario.PersonaId,
            usuario.Username,
            usuario.NombreCompleto,
            usuario.Roles));
    }

    [HttpPut("device-token")]
    [Authorize]
    public async Task<IActionResult> ActualizarDeviceToken([FromBody] DeviceTokenRequest request, CancellationToken ct)
    {
        var personaIdClaim = User.FindFirstValue("persona_id");
        if (!int.TryParse(personaIdClaim, out var personaId))
        {
            return Unauthorized();
        }

        await _authRepo.ActualizarDeviceTokenPushAsync(personaId, request.DeviceTokenPush, ct);
        return NoContent();
    }
}
