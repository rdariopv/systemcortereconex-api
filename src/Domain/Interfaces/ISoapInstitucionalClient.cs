using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Domain.Interfaces;

public sealed record OrdenIngestaWsDto(
    TipoOrden TipoOrden,
    int NumeroOrdenWs,
    int CodigoSocio,
    int CodigoRuta,
    int Periodo,
    string? Medidor,
    string? ClienteNombre,
    string? Direccion,
    decimal DeudaReferencial,
    Coordenada Ubicacion);

public sealed record ResultadoValidacionPagoWsDto(
    bool PagoAcreditado,
    decimal DeudaPendiente,
    string WebMethodInvocado,
    string? DetalleCrudo,
    DateTime? FechaUltimoPago,
    bool EsMarcadorPendiente = false);

/// <summary>
/// Puerto hacia el Web Service SOAP institucional (wsBS) consumido mediante System.ServiceModel.
/// </summary>
public interface ISoapInstitucionalClient
{
    /// <summary>
    /// Único WebMethod activo para obtener puntos de corte: W2Corte_ReporteParaCortesSIG(liNrut, liNcnt, liCper).
    /// </summary>
    Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerPuntosCorteSigAsync(
        int codigoRuta,
        int codigoSocio,
        int periodo,
        CancellationToken ct);

    /// <summary>
    /// Marca/contrato reservado para consumir el WebMethod SOAP de validación Just-In-Time de pagos
    /// (sin distinguir medio de pago: QR simple, efectivo, tarjeta, etc.).
    /// </summary>
    Task<ResultadoValidacionPagoWsDto> VerificarPagoJustInTimeAsync(
        int codigoSocio,
        int numeroOrden,
        CancellationToken ct);

    /// <summary>
    /// Marca/contrato reservado para consumir el WebMethod SOAP de consulta de reconexiones.
    /// </summary>
    Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerReconexionesAsync(
        int codigoRuta,
        int codigoSocio,
        int periodo,
        CancellationToken ct);
}
