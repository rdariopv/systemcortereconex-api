using Microsoft.AspNetCore.SignalR;
using SystemCorteReconex.Api.Hubs;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;

namespace SystemCorteReconex.Api.Services;

public sealed class SignalRReconexionNotifier : INotificacionReconexionService
{
    private readonly IHubContext<MonitoreoHub> _hubContext;
    private readonly ILogger<SignalRReconexionNotifier> _logger;

    public SignalRReconexionNotifier(
        IHubContext<MonitoreoHub> hubContext,
        ILogger<SignalRReconexionNotifier> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task NotificarNuevasReconexionesAsync(
        IReadOnlyList<OrdenMovilDto> reconexiones,
        CancellationToken ct = default)
    {
        if (reconexiones.Count == 0)
        {
            return;
        }

        foreach (var orden in reconexiones)
        {
            if (orden.PersonaAsignadaId is int personaId && personaId > 0)
            {
                await _hubContext.Clients
                    .Group($"persona_{personaId}")
                    .SendAsync("NuevaReconexionEnVivo", orden, ct);
            }
            else
            {
                await _hubContext.Clients
                    .Group("rol_reconectadores")
                    .SendAsync("NuevaReconexionEnVivo", orden, ct);
            }
        }

        _logger.LogInformation(
            "Notificación SignalR 'NuevaReconexionEnVivo' emitida para {Cantidad} reconexión(es).",
            reconexiones.Count);
    }
}
