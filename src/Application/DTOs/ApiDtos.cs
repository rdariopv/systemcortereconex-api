using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;

namespace SystemCorteReconex.Application.DTOs;

public sealed record LoginRequest(string Username, string Password);

public sealed record LoginResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    int PersonaId,
    string Username,
    string NombreCompleto,
    IReadOnlyList<string> Roles);

public sealed record DeviceTokenRequest(string DeviceTokenPush);

public sealed record IngestaCortesRequest(int? CodigoRuta, int? CodigoSocio, int? Periodo, bool EjecutarSnapToRoad = true);

public sealed record IngestaCortesResponse(
    int TotalRecibidosWs,
    int ValidosGeograficamente,
    int DescartadosCoordenadaInvalida,
    int Insertados,
    int Actualizados,
    int SnappedExitosos,
    string WebMethodInvocado);

public sealed record ValidarQrRequest(double? LatitudOperario, double? LongitudOperario);

public sealed record ValidarQrResponse(
    long OrdenId,
    int CodigoSocio,
    bool PuedeEjecutarCorte,
    EstadoOrden EstadoActual,
    bool PagoAcreditado,
    decimal DeudaPendiente,
    string CodigoResultado,
    string WebMethodInvocado,
    DateTime FechaVerificacionUtc);

public sealed record RegistrarEjecucionRequest(
    int Lectura,
    string? Observacion,
    string? FotoRuta,
    double Latitud,
    double Longitud,
    bool ValidadoOffline,
    DateTime? FechaEjecucionUtc);

public sealed record SincronizacionReconexionesResponse(
    int TotalRecibidosWs,
    int ValidosGeograficamente,
    int Insertados,
    int Actualizados,
    int SnappedExitosos,
    string WebMethodInvocado);

public sealed record OrdenMovilDto(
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
    double Latitud,
    double Longitud,
    int? ZonaId,
    EstadoOrden Estado,
    PrioridadOrden Prioridad,
    int? OrdenRutaSecuencia,
    DateTime FechaActualizacionUtc,
    int? PersonaAsignadaId = null);

public sealed record CrearReconexionEnVivoRequest(
    int CodigoSocio,
    int? NumeroOrdenWs,
    int CodigoRuta,
    int Periodo,
    string? Medidor,
    string? ClienteNombre,
    string? Direccion,
    double Latitud,
    double Longitud,
    int? ZonaId,
    int? PersonaAsignadaId);

public sealed record EstadoVigenciaOrdenDto(
    long OrdenId,
    TipoOrden TipoOrden,
    EstadoOrden Estado,
    bool Vigente,
    string Motivo,
    DateTime FechaConsultaUtc);

public sealed record ConfiguracionMovilDto(
    int RadioGeocercaMetros,
    int IntervaloDeltaSyncSegundos);

public sealed record FotoSubidaResponse(string FotoRuta);

public static class OrdenMovilMapper
{
    public static OrdenMovilDto ToMovilDto(this Orden orden) => new(
        orden.OrdenId,
        orden.TipoOrden,
        orden.NumeroOrdenWs,
        orden.CodigoSocio,
        orden.CodigoRuta,
        orden.Periodo,
        orden.Medidor,
        orden.ClienteNombre,
        orden.Direccion,
        orden.DeudaReferencial,
        orden.UbicacionSnapped?.Latitud ?? orden.UbicacionOriginal.Latitud,
        orden.UbicacionSnapped?.Longitud ?? orden.UbicacionOriginal.Longitud,
        orden.ZonaId,
        orden.Estado,
        orden.Prioridad,
        orden.OrdenRutaSecuencia,
        orden.FechaActualizacion,
        orden.PersonaAsignadaId);
}
