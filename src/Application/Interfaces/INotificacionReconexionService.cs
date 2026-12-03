using SystemCorteReconex.Application.DTOs;

namespace SystemCorteReconex.Application.Interfaces;

/// <summary>
/// Despacha notificaciones en vivo (SignalR y/o push) cuando ingresan o se asignan órdenes de reconexión.
/// </summary>
public interface INotificacionReconexionService
{
    Task NotificarNuevasReconexionesAsync(IReadOnlyList<OrdenMovilDto> reconexiones, CancellationToken ct = default);
}
