using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;

namespace SystemCorteReconex.Application.Services;

/// <summary>
/// Orquesta la sincronización de órdenes de reconexión desde el WebMethod SOAP configurado.
/// </summary>
public sealed class SincronizacionReconexionesService
{
    private readonly ISoapInstitucionalClient _soapClient;
    private readonly IRepositorioOrdenes _repositorio;
    private readonly SnapToRoadService _snapService;
    private readonly SoapInstitutionalOptions _options;
    private readonly ILogger<SincronizacionReconexionesService> _logger;
    private readonly INotificacionReconexionService? _notificador;

    public SincronizacionReconexionesService(
        ISoapInstitucionalClient soapClient,
        IRepositorioOrdenes repositorio,
        SnapToRoadService snapService,
        IOptions<SoapInstitutionalOptions> options,
        ILogger<SincronizacionReconexionesService> logger,
        INotificacionReconexionService? notificador = null)
    {
        _soapClient = soapClient;
        _repositorio = repositorio;
        _snapService = snapService;
        _options = options.Value;
        _logger = logger;
        _notificador = notificador;
    }

    public async Task<SincronizacionReconexionesResponse> SincronizarAsync(
        int? codigoRuta,
        int? codigoSocio,
        int? periodo,
        CancellationToken ct)
    {
        var p = periodo ?? _options.PeriodoPorDefecto;
        var r = codigoRuta ?? _options.RutaGlobalParametro;
        var s = codigoSocio ?? 0;

        var registros = await _soapClient.ObtenerReconexionesAsync(r, s, p, ct);
        var ordenes = new List<Orden>(registros.Count);

        foreach (var item in registros)
        {
            if (!item.Ubicacion.EsGeograficamenteValida())
            {
                continue;
            }

            ordenes.Add(new Orden
            {
                TipoOrden = TipoOrden.Reconexion,
                NumeroOrdenWs = item.NumeroOrdenWs,
                CodigoSocio = item.CodigoSocio,
                CodigoRuta = item.CodigoRuta > 0 ? item.CodigoRuta : r,
                Periodo = item.Periodo > 0 ? item.Periodo : p,
                Medidor = item.Medidor,
                ClienteNombre = item.ClienteNombre,
                Direccion = item.Direccion,
                DeudaReferencial = item.DeudaReferencial,
                UbicacionOriginal = item.Ubicacion,
                Estado = EstadoOrden.Pendiente,
                Prioridad = PrioridadOrden.Alta
            });
        }

        var inicioSyncUtc = DateTime.UtcNow.AddSeconds(-2);
        var resumen = await _repositorio.UpsertLoteOrdenesAsync(ordenes, ct);
        var snapped = ordenes.Count > 0
            ? await _snapService.ProcesarPendientesAsync(5_000, ct)
            : 0;

        if (resumen.Insertados > 0 && _notificador is not null)
        {
            var recientes = await _repositorio.ObtenerReconexionesRecientesAsync(inicioSyncUtc, ct);
            if (recientes.Count > 0)
            {
                await _notificador.NotificarNuevasReconexionesAsync(
                    recientes.Select(o => o.ToMovilDto()).ToList(),
                    ct);
            }
        }

        _logger.LogInformation(
            "Sincronización {WebMethod}: {Recibidos} recibidos, {Insertados} nuevas reconexiones.",
            _options.ReconexionesWebMethod,
            registros.Count,
            resumen.Insertados);

        return new SincronizacionReconexionesResponse(
            registros.Count,
            ordenes.Count,
            resumen.Insertados,
            resumen.Actualizados,
            snapped,
            _options.ReconexionesWebMethod);
    }
}
