using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Domain.Enums;

namespace SystemCorteReconex.Application.Interfaces;

public interface IRepositorioOperarios
{
    Task<IReadOnlyList<OperarioListItemDto>> ListarAsync(bool? soloActivos, string? rol, string? buscar, CancellationToken ct);
    Task<int> CrearAsync(CrearOperarioRequest request, string passwordHash, CancellationToken ct);
    Task<bool> ActualizarAsync(int personaId, ActualizarOperarioRequest request, string? nuevoPasswordHash, CancellationToken ct);
    Task<bool> CambiarEstadoAsync(int personaId, bool activo, CancellationToken ct);
    Task<IReadOnlyList<string>> ObtenerRolesPersonaAsync(int personaId, CancellationToken ct);
}

public interface IRepositorioConfiguracion
{
    Task<IReadOnlyList<ParametroOperacionDto>> ListarParametrosAsync(CancellationToken ct);
    Task<string?> ObtenerValorAsync(string clave, CancellationToken ct);
    Task<int> ActualizarParametrosAsync(IReadOnlyList<ParametroUpdateItem> parametros, CancellationToken ct);
}

public interface IRepositorioZonas
{
    Task<IReadOnlyList<ZonaDto>> ListarZonasAsync(CancellationToken ct);
    Task<ZonaDto?> ObtenerPorIdAsync(int zonaId, CancellationToken ct);
    Task<int> CrearZonaAsync(GuardarZonaRequest request, string wktPoligono, CancellationToken ct);
    Task<bool> ActualizarZonaAsync(int zonaId, GuardarZonaRequest request, string wktPoligono, CancellationToken ct);
    Task<bool> EliminarZonaAsync(int zonaId, CancellationToken ct);
    Task<ResultadoAsignacionZonaDto?> AsignarOrdenesPorPoligonoAsync(int zonaId, int? personaIdOverride, CancellationToken ct);
    Task<IReadOnlyList<(double Lat, double Lon)>> ObtenerCoordenadasOrdenesZonaAsync(int zonaId, CancellationToken ct);
    Task<long> GuardarRutaCalculadaAsync(
        int zonaId,
        int? personaId,
        int cantidadPuntos,
        double distanciaMetros,
        double tiempoSegundos,
        string geometriaJson,
        CancellationToken ct);
}

public interface IRepositorioTracking
{
    Task RegistrarUbicacionAsync(int personaId, ReporteUbicacionRequest request, CancellationToken ct);
    Task<IReadOnlyList<OperarioUbicacionEnVivoDto>> ObtenerUltimasUbicacionesAsync(CancellationToken ct);
}

public interface IRepositorioReportes
{
    Task<IReadOnlyList<OrdenMapaPinDto>> ObtenerOrdenesMapaAsync(
        int? periodo,
        TipoOrden? tipoOrden,
        EstadoOrden? estado,
        int? zonaId,
        int? personaId,
        CancellationToken ct);

    Task<PagedResultDto<OrdenListadoItemDto>> ObtenerOrdenesPaginadasAsync(
        int? periodo,
        TipoOrden? tipoOrden,
        EstadoOrden? estado,
        int? zonaId,
        string? buscar,
        int page,
        int pageSize,
        CancellationToken ct);

    Task<ResumenOperativoDto> ObtenerResumenAsync(int? periodo, CancellationToken ct);
    Task<IReadOnlyList<TiempoAtencionItemDto>> ObtenerTiemposAtencionAsync(int? periodo, CancellationToken ct);
    Task<IReadOnlyList<RutaItineroReporteDto>> ObtenerRutasItineroAsync(CancellationToken ct);
    Task<IReadOnlyList<CorteEvitadoItemDto>> ObtenerCortesEvitadosAsync(int? periodo, int maxRegistros, CancellationToken ct);
}
