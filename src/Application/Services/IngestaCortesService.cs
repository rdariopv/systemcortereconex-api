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
/// Orquesta la ingesta masiva de ~17,000 puntos de corte invocando únicamente W2Corte_ReporteParaCortesSIG
/// y ejecutando snap-to-road con Itinero.
/// </summary>
public sealed class IngestaCortesService
{
    private readonly ISoapInstitucionalClient _soapClient;
    private readonly IRepositorioOrdenes _repositorio;
    private readonly SnapToRoadService _snapService;
    private readonly SoapInstitutionalOptions _options;
    private readonly ILogger<IngestaCortesService> _logger;
    private readonly IRepositorioConfiguracion? _configRepo;

    public IngestaCortesService(
        ISoapInstitucionalClient soapClient,
        IRepositorioOrdenes repositorio,
        SnapToRoadService snapService,
        IOptions<SoapInstitutionalOptions> options,
        ILogger<IngestaCortesService> logger,
        IRepositorioConfiguracion? configRepo = null)
    {
        _soapClient = soapClient;
        _repositorio = repositorio;
        _snapService = snapService;
        _options = options.Value;
        _logger = logger;
        _configRepo = configRepo;
    }

    public async Task<IngestaCortesResponse> EjecutarIngestaAsync(
        IngestaCortesRequest request,
        CancellationToken ct)
    {
        var periodo = request.Periodo ?? await LeerParametroIntAsync("PeriodoIngestaPorDefecto", _options.PeriodoPorDefecto, ct);
        var ruta = request.CodigoRuta ?? await LeerParametroIntAsync("RutaIngestaPorDefecto", _options.RutaGlobalParametro, ct);
        var socio = request.CodigoSocio ?? 0;

        // Único método SOAP utilizado para obtener los puntos de corte
        var registros = await _soapClient.ObtenerPuntosCorteSigAsync(ruta, socio, periodo, ct);
        var ordenesValidas = new List<Orden>(registros.Count);
        var descartados = 0;

        foreach (var item in registros)
        {
            if (!item.Ubicacion.EsGeograficamenteValida())
            {
                descartados++;
                continue;
            }

            ordenesValidas.Add(new Orden
            {
                TipoOrden = TipoOrden.Corte,
                NumeroOrdenWs = item.NumeroOrdenWs,
                CodigoSocio = item.CodigoSocio,
                CodigoRuta = item.CodigoRuta > 0 ? item.CodigoRuta : ruta,
                Periodo = item.Periodo > 0 ? item.Periodo : periodo,
                Medidor = item.Medidor,
                ClienteNombre = item.ClienteNombre,
                Direccion = item.Direccion,
                DeudaReferencial = item.DeudaReferencial,
                UbicacionOriginal = item.Ubicacion,
                Estado = EstadoOrden.Pendiente,
                Prioridad = PrioridadOrden.Normal
            });
        }

        var resumen = await _repositorio.UpsertLoteOrdenesAsync(ordenesValidas, ct);
        var snapped = 0;

        if (request.EjecutarSnapToRoad && ordenesValidas.Count > 0)
        {
            snapped = await _snapService.ProcesarPendientesAsync(25_000, ct);
        }

        _logger.LogInformation(
            "Ingesta W2Corte_ReporteParaCortesSIG completada: {Total} recibidos, {Validos} válidos, {Descartados} descartados, {Insertados} insertados, {Actualizados} actualizados, {Snapped} snapped.",
            registros.Count,
            ordenesValidas.Count,
            descartados,
            resumen.Insertados,
            resumen.Actualizados,
            snapped);

        return new IngestaCortesResponse(
            registros.Count,
            ordenesValidas.Count,
            descartados,
            resumen.Insertados,
            resumen.Actualizados,
            snapped,
            "W2Corte_ReporteParaCortesSIG");
    }

    private async Task<int> LeerParametroIntAsync(string clave, int fallback, CancellationToken ct)
    {
        if (_configRepo is null)
        {
            return fallback;
        }

        var raw = await _configRepo.ObtenerValorAsync(clave, ct);
        return int.TryParse(raw, out var val) ? val : fallback;
    }
}
