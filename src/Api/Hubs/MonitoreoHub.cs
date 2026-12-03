using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace SystemCorteReconex.Api.Hubs;

[Authorize]
public sealed class MonitoreoHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var personaId = Context.User?.FindFirst("persona_id")?.Value;
        if (!string.IsNullOrWhiteSpace(personaId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"persona_{personaId}");
        }

        var role = Context.User?.FindFirst(ClaimTypes.Role)?.Value;
        if (string.Equals(role, "SoloReconectador", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Hibrido", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Administrador", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Supervisor", StringComparison.OrdinalIgnoreCase))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, "rol_reconectadores");
        }

        await base.OnConnectedAsync();
    }
}
