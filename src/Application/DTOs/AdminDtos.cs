using SystemCorteReconex.Domain.Enums;

namespace SystemCorteReconex.Application.DTOs;

public sealed record OperarioListItemDto(
    int PersonaId,
    string CodigoEmpleado,
    string Nombres,
    string Apellidos,
    string? Documento,
    string? Telefono,
    string Username,
    bool Activo,
    IReadOnlyList<string> Roles);

public sealed record CrearOperarioRequest(
    string CodigoEmpleado,
    string Nombres,
    string Apellidos,
    string? Documento,
    string? Telefono,
    string Username,
    string Password,
    IReadOnlyList<string> Roles);

public sealed record ActualizarOperarioRequest(
    string Nombres,
    string Apellidos,
    string? Documento,
    string? Telefono,
    bool Activo,
    IReadOnlyList<string> Roles,
    string? NuevoPassword);

public sealed record CambiarEstadoOperarioRequest(bool Activo);

public sealed record ParametroOperacionDto(
    int ParametroId,
    string Clave,
    string Valor,
    string TipoDato,
    string? Descripcion,
    DateTime FechaActualizacion);

public sealed record ParametroUpdateItem(string Clave, string Valor);

public sealed record ActualizarParametrosRequest(IReadOnlyList<ParametroUpdateItem> Parametros);

public sealed record OrdenMapaPinDto(
    long OrdenId,
    TipoOrden TipoOrden,
    EstadoOrden Estado,
    PrioridadOrden Prioridad,
    double Lat,
    double Lon,
    int CodigoSocio,
    int NumeroOrdenWs,
    int CodigoRuta,
    int? ZonaId,
    int? PersonaAsignadaId,
    string? ClienteNombre = null,
    string? Medidor = null,
    string? Direccion = null);

public sealed record OrdenListadoItemDto(
    long OrdenId,
    TipoOrden TipoOrden,
    int NumeroOrdenWs,
    int CodigoSocio,
    int CodigoRuta,
    int Periodo,
    string? Medidor,
    string? ClienteNombre,
    string? Direccion,
    decimal DeudaReferencial,
    EstadoOrden Estado,
    PrioridadOrden Prioridad,
    int? ZonaId,
    int? PersonaAsignadaId,
    string? OperarioNombre,
    DateTime FechaIngesta,
    DateTime? FechaEjecucion);

public sealed record PagedResultDto<T>(
    IReadOnlyList<T> Items,
    int Total,
    int Page,
    int PageSize);

public sealed record ZonaDto(
    int ZonaId,
    int? CodigoRutaWs,
    string Nombre,
    string? Descripcion,
    string GeoJson,
    int? PersonaAsignadaId,
    string? PersonaAsignadaNombre,
    bool Activa,
    int CantidadOrdenesAsignadas,
    DateTime FechaActualizacion);

public sealed record GuardarZonaRequest(
    int? CodigoRutaWs,
    string Nombre,
    string? Descripcion,
    string GeoJson,
    int? PersonaAsignadaId,
    bool Activa = true);

public sealed record AsignarZonaRequest(int? PersonaId);

public sealed record ResultadoAsignacionZonaDto(
    int ZonaId,
    int OrdenesDentroPoligono,
    int OrdenesAsignadas,
    string PerfilAplicado);

public sealed record RutaZonaCalculadaDto(
    long RutaCalculadaId,
    int ZonaId,
    int? PersonaId,
    int CantidadPuntos,
    double DistanciaTotalMetros,
    double TiempoEstimadoSegundos,
    IReadOnlyList<double[]> Coordenadas,
    DateTime FechaCalculoUtc);

public sealed record ReporteUbicacionRequest(
    double Latitud,
    double Longitud,
    decimal? VelocidadKmh,
    decimal? PrecisionMetros,
    byte? BateriaPorcentaje);

public sealed record OperarioUbicacionEnVivoDto(
    int PersonaId,
    string NombreCompleto,
    IReadOnlyList<string> Roles,
    double Latitud,
    double Longitud,
    decimal? VelocidadKmh,
    decimal? PrecisionMetros,
    byte? BateriaPorcentaje,
    DateTime UltimoReporteUtc);

public sealed record ResumenOperativoDto(
    int TotalOrdenes,
    int Pendientes,
    int Asignadas,
    int EnRuta,
    int Ejecutadas,
    int CanceladasPorPago,
    int Observadas,
    int TotalCortes,
    int TotalReconexiones,
    int ValidacionesOffline,
    int OperariosActivos);

public sealed record TiempoAtencionItemDto(
    int? PersonaId,
    string OperarioNombre,
    int? ZonaId,
    string ZonaNombre,
    int OrdenesEjecutadas,
    double PromedioMinutosAtencion,
    double MinimoMinutos,
    double MaximoMinutos);

public sealed record RutaItineroReporteDto(
    long RutaCalculadaId,
    int? ZonaId,
    string ZonaNombre,
    int? PersonaId,
    string OperarioNombre,
    int CantidadPuntos,
    double DistanciaKm,
    double TiempoEstimadoMinutos,
    string GeometriaJson,
    DateTime FechaCalculoUtc);

public sealed record CorteEvitadoItemDto(
    long OrdenId,
    int CodigoSocio,
    int NumeroOrdenWs,
    string? ClienteNombre,
    string? Direccion,
    decimal DeudaReferencial,
    string WebMethodInvocado,
    byte TipoValidacion,
    DateTime FechaDeteccionUtc);
