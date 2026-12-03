using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;

namespace SystemCorteReconex.Application.Interfaces;

public interface IRepositorioDemo
{
    Task<DemoEstadoDto> ObtenerEstadoDemoAsync(int periodoDemo, bool habilitado, CancellationToken ct);
    Task<IReadOnlyList<Orden>> SembrarOrdenesDemoAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct);
    Task<LimpiarDemoResponse> LimpiarOrdenesDemoAsync(int periodoDemo, CancellationToken ct);
    Task<string?> ObtenerNombrePersonaAsync(int personaId, CancellationToken ct);
    Task<int> AsegurarOperarioSimuladoAsync(
        string username,
        string codigoEmpleado,
        string nombres,
        string apellidos,
        string rol,
        string passwordHash,
        CancellationToken ct);
    Task<IReadOnlyList<Orden>> ObtenerOrdenesDemoPorPersonaAsync(
        int personaId,
        TipoOrden? tipoOrden,
        int periodoDemo,
        CancellationToken ct);
    Task<UltimoGpsMovilDto?> ObtenerUltimoGpsMovilRealAsync(CancellationToken ct);
}
