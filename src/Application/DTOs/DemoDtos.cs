using SystemCorteReconex.Domain.Enums;

namespace SystemCorteReconex.Application.DTOs;

public sealed record DemoEstadoDto(
    bool Habilitado,
    int PeriodoDemo,
    int OrdenesDemoActivas,
    int OrdenesDemoEjecutadas,
    int OrdenesDemoCanceladas);

public sealed record SembrarDemoRequest(
    int? PersonaId,
    double LatitudBase = -17.783327,
    double LongitudBase = -63.182140,
    int CantidadCortes = 3,
    int CantidadReconexiones = 1);

public sealed record SembrarDemoResponse(
    int PeriodoDemo,
    int PersonaAsignadaId,
    IReadOnlyList<OrdenMovilDto> Ordenes);

public sealed record InyectarReconexionDemoRequest(
    int? PersonaId,
    double? Latitud,
    double? Longitud,
    string? ClienteNombre,
    string? Direccion);

public sealed record SimularGpsDemoRequest(
    int PersonaId,
    double Latitud,
    double Longitud,
    decimal? VelocidadKmh = 28m,
    decimal? PrecisionMetros = 4.5m,
    byte? BateriaPorcentaje = 92);

public sealed record SimularPagoDemoResponse(
    long OrdenId,
    int CodigoSocio,
    EstadoOrden EstadoActual,
    string Mensaje);

public sealed record LimpiarDemoResponse(
    int OrdenesEliminadas,
    int AuditoriasEliminadas);
