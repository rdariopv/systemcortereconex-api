using Microsoft.Extensions.Logging;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Application.Services;

/// <summary>
/// Ejecuta la verificación síncrona Just-In-Time de pago acreditado (QR simple, efectivo, tarjeta u otro medio)
/// contra el Web Service SOAP institucional.
/// </summary>
public sealed class ValidacionQrJustInTimeService
{
    private readonly ISoapInstitucionalClient _soapClient;
    private readonly IRepositorioOrdenes _repositorio;
    private readonly ILogger<ValidacionQrJustInTimeService> _logger;

    public ValidacionQrJustInTimeService(
        ISoapInstitucionalClient soapClient,
        IRepositorioOrdenes repositorio,
        ILogger<ValidacionQrJustInTimeService> logger)
    {
        _soapClient = soapClient;
        _repositorio = repositorio;
        _logger = logger;
    }

    public async Task<ValidarQrResponse?> ValidarAntesDeCorteAsync(
        long ordenId,
        int? personaId,
        ValidarQrRequest request,
        CancellationToken ct)
    {
        var orden = await _repositorio.ObtenerPorIdAsync(ordenId, ct);
        if (orden is null)
        {
            return null;
        }

        if (orden.Estado == EstadoOrden.CanceladoPorPago)
        {
            return new ValidarQrResponse(
                orden.OrdenId,
                orden.CodigoSocio,
                PuedeEjecutarCorte: false,
                EstadoOrden.CanceladoPorPago,
                PagoAcreditado: true,
                DeudaPendiente: 0m,
                CodigoResultado: "CanceladoPorPago",
                WebMethodInvocado: "CacheLocal",
                FechaVerificacionUtc: DateTime.UtcNow);
        }

        Coordenada? ubicacionOperario = request.LatitudOperario.HasValue && request.LongitudOperario.HasValue
            ? new Coordenada(request.LatitudOperario.Value, request.LongitudOperario.Value)
            : null;

        ResultadoValidacionPagoWsDto resultadoWs;
        var ahora = DateTime.UtcNow;

        try
        {
            resultadoWs = await _soapClient.VerificarPagoJustInTimeAsync(orden.CodigoSocio, orden.NumeroOrdenWs, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(
                ex,
                "Fallo o timeout SOAP Just-In-Time para OrdenId={OrdenId}, Socio={CodigoSocio}. Aplicando contingencia local.",
                orden.OrdenId,
                orden.CodigoSocio);

            await _repositorio.RegistrarAuditoriaQrAsync(new AuditoriaQr
            {
                OrdenId = orden.OrdenId,
                CodigoSocio = orden.CodigoSocio,
                TipoValidacion = TipoValidacionQr.OfflineFallback,
                WebMethodInvocado = "SOAP_UNAVAILABLE",
                PagoDetectado = false,
                ValidadoOffline = true,
                DetalleRespuesta = ex.Message,
                UbicacionOperario = ubicacionOperario,
                PersonaId = personaId,
                FechaConsulta = ahora
            }, ct);

            return new ValidarQrResponse(
                orden.OrdenId,
                orden.CodigoSocio,
                PuedeEjecutarCorte: true,
                orden.Estado,
                PagoAcreditado: false,
                DeudaPendiente: orden.DeudaReferencial,
                CodigoResultado: "ContingenciaOffline",
                WebMethodInvocado: "CacheLocal",
                FechaVerificacionUtc: ahora);
        }

        await _repositorio.RegistrarAuditoriaQrAsync(new AuditoriaQr
        {
            OrdenId = orden.OrdenId,
            CodigoSocio = orden.CodigoSocio,
            TipoValidacion = TipoValidacionQr.JustInTime,
            WebMethodInvocado = resultadoWs.WebMethodInvocado,
            PagoDetectado = resultadoWs.PagoAcreditado,
            ValidadoOffline = false,
            DetalleRespuesta = resultadoWs.DetalleCrudo,
            UbicacionOperario = ubicacionOperario,
            PersonaId = personaId,
            FechaConsulta = ahora
        }, ct);

        if (resultadoWs.EsMarcadorPendiente)
        {
            return new ValidarQrResponse(
                orden.OrdenId,
                orden.CodigoSocio,
                PuedeEjecutarCorte: true,
                orden.Estado,
                PagoAcreditado: false,
                DeudaPendiente: resultadoWs.DeudaPendiente,
                CodigoResultado: "PendienteConfiguracionWs",
                WebMethodInvocado: resultadoWs.WebMethodInvocado,
                FechaVerificacionUtc: ahora);
        }

        if (resultadoWs.PagoAcreditado)
        {
            await _repositorio.MarcarCanceladoPorPagoAsync(orden.OrdenId, ct);
            _logger.LogWarning(
                "Corte abortado Just-In-Time (CanceladoPorPago) para OrdenId={OrdenId}, Socio={CodigoSocio} vía {WebMethod}.",
                orden.OrdenId,
                orden.CodigoSocio,
                resultadoWs.WebMethodInvocado);

            return new ValidarQrResponse(
                orden.OrdenId,
                orden.CodigoSocio,
                PuedeEjecutarCorte: false,
                EstadoOrden.CanceladoPorPago,
                PagoAcreditado: true,
                DeudaPendiente: resultadoWs.DeudaPendiente,
                CodigoResultado: "CanceladoPorPago",
                WebMethodInvocado: resultadoWs.WebMethodInvocado,
                FechaVerificacionUtc: ahora);
        }

        return new ValidarQrResponse(
            orden.OrdenId,
            orden.CodigoSocio,
            PuedeEjecutarCorte: true,
            orden.Estado,
            PagoAcreditado: false,
            DeudaPendiente: resultadoWs.DeudaPendiente,
            CodigoResultado: "Autorizado",
            WebMethodInvocado: resultadoWs.WebMethodInvocado,
            FechaVerificacionUtc: ahora);
    }

    public async Task<int> EjecutarDeltaSyncPagosAsync(int maxOrdenes, CancellationToken ct)
    {
        var activas = await _repositorio.ObtenerOrdenesActivasParaDeltaAsync(TipoOrden.Corte, maxOrdenes, ct);
        var bajas = 0;

        foreach (var item in activas)
        {
            ct.ThrowIfCancellationRequested();

            var resultadoWs = await _soapClient.VerificarPagoJustInTimeAsync(item.CodigoSocio, item.NumeroOrdenWs, ct);
            if (resultadoWs.EsMarcadorPendiente || !resultadoWs.PagoAcreditado)
            {
                continue;
            }

            await _repositorio.MarcarCanceladoPorPagoAsync(item.OrdenId, ct);
            await _repositorio.RegistrarAuditoriaQrAsync(new AuditoriaQr
            {
                OrdenId = item.OrdenId,
                CodigoSocio = item.CodigoSocio,
                TipoValidacion = TipoValidacionQr.DeltaSyncBackground,
                WebMethodInvocado = resultadoWs.WebMethodInvocado,
                PagoDetectado = true,
                ValidadoOffline = false,
                DetalleRespuesta = resultadoWs.DetalleCrudo,
                FechaConsulta = DateTime.UtcNow
            }, ct);
            bajas++;
        }

        return bajas;
    }
}
