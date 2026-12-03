namespace SystemCorteReconex.Application.DTOs;

public sealed record GenerarEntornoSimulacionRequest(
    double Latitud,
    double Longitud,
    int? CortadorPersonaId = null,
    int? ReconectadorPersonaId = null);

public sealed record OperarioSimuladoResumenDto(
    int PersonaId,
    string Username,
    string NombreCompleto,
    string Rol,
    IReadOnlyList<OrdenMovilDto> Ordenes,
    IReadOnlyList<double[]> RutaGeometria,
    double? InicioLat = null,
    double? InicioLon = null);

public sealed record GenerarEntornoSimulacionResponse(
    double CentroLat,
    double CentroLon,
    OperarioSimuladoResumenDto Cortador,
    OperarioSimuladoResumenDto Reconectador);

public sealed record TransicionarCorteRequest(
    long? OrdenCorteId = null,
    int? ReconectadorPersonaId = null,
    double? CentroLat = null,
    double? CentroLon = null,
    double? ReconectadorLat = null,
    double? ReconectadorLon = null);

public sealed record TransicionarCorteResponse(
    long OrdenCorteId,
    OrdenMovilDto NuevaReconexion,
    IReadOnlyList<OrdenMovilDto> RutaActualizadaReconectador,
    IReadOnlyList<double[]> RutaGeometriaReconectador);

public sealed record TickSimulacionGpsRequest(
    IReadOnlyList<SimularGpsDemoRequest> Posiciones);

public sealed record UltimoGpsMovilDto(
    int PersonaId,
    string NombreCompleto,
    double Latitud,
    double Longitud,
    DateTime FechaReporteUtc);

public sealed record RutaVialMovilDto(
    double DistanciaTotalMetros,
    double TiempoEstimadoSegundos,
    IReadOnlyList<double[]> RutaGeometria);
