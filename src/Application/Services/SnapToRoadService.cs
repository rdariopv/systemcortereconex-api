using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Application.Services;

/// <summary>
/// Aplica snap-to-road por lotes usando Itinero sobre las órdenes pendientes en SQL Server.
/// </summary>
public sealed class SnapToRoadService
{
    private readonly IRoutingEngine _routingEngine;
    private readonly IRepositorioOrdenes _repositorio;
    private readonly ItineroOptions _options;
    private readonly ILogger<SnapToRoadService> _logger;

    public SnapToRoadService(
        IRoutingEngine routingEngine,
        IRepositorioOrdenes repositorio,
        IOptions<ItineroOptions> options,
        ILogger<SnapToRoadService> logger)
    {
        _routingEngine = routingEngine;
        _repositorio = repositorio;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<int> ProcesarPendientesAsync(int maxRegistros, CancellationToken ct)
    {
        if (!_routingEngine.EstaListo)
        {
            await _routingEngine.InicializarAsync(ct);
        }

        if (!_routingEngine.EstaListo)
        {
            _logger.LogWarning("El motor Itinero aún no está inicializado; se omite snap-to-road.");
            return 0;
        }

        var pendientes = await _repositorio.ObtenerPendientesDeSnapAsync(maxRegistros, ct);
        if (pendientes.Count == 0)
        {
            return 0;
        }

        var resultados = _routingEngine.SnapLote(pendientes, _options.SnapRadiusMeters);
        var actualizados = new List<(long OrdenId, Coordenada Snapped)>(resultados.Count);

        foreach (var item in resultados)
        {
            if (item.Snapped is not null)
            {
                actualizados.Add((item.OrdenId, item.Snapped.Value));
            }
        }

        if (actualizados.Count > 0)
        {
            await _repositorio.ActualizarUbicacionesSnappedAsync(actualizados, ct);
        }

        return actualizados.Count;
    }
}
