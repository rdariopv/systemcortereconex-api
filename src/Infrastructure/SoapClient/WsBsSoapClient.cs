using System.ServiceModel;
using System.ServiceModel.Channels;
using System.Text;
using System.Xml;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;

namespace SystemCorteReconex.Infrastructure.SoapClient;

/// <summary>
/// Cliente SOAP WCF (System.ServiceModel) para el servicio institucional wsBS.
/// </summary>
public sealed class WsBsSoapClient : ISoapInstitucionalClient
{
    private readonly SoapInstitutionalOptions _options;
    private readonly ILogger<WsBsSoapClient> _logger;
    private readonly object _cbLock = new();
    private int _consecutiveFailures;
    private DateTime? _circuitOpenedUntilUtc;

    public WsBsSoapClient(
        IOptions<SoapInstitutionalOptions> options,
        ILogger<WsBsSoapClient> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Invoca exclusivamente el WebMethod W2Corte_ReporteParaCortesSIG para ingerir los ~17,000 puntos.
    /// </summary>
    public async Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerPuntosCorteSigAsync(
        int codigoRuta,
        int codigoSocio,
        int periodo,
        CancellationToken ct)
    {
        _logger.LogInformation(
            "Invocando W2Corte_ReporteParaCortesSIG(liNrut={Ruta}, liNcnt={Socio}, liCper={Periodo}) en {Endpoint}.",
            codigoRuta,
            codigoSocio,
            periodo,
            _options.EndpointUrl);

        return await EjecutarConCanalAsync(_options.TimeoutSeconds, async channel =>
        {
            var resp = await channel.W2Corte_ReporteParaCortesSIGAsync(new W2CorteReporteParaCortesSigRequest
            {
                liNrut = codigoRuta,
                liNcnt = codigoSocio,
                liCper = periodo
            });

            return WsBsDataSetParser.ParseOrdenes(
                resp.W2Corte_ReporteParaCortesSIGResult,
                TipoOrden.Corte,
                _options.Columnas);
        }, ct);
    }

    /// <summary>
    /// MARCA / PLACEHOLDER: Punto de extensión para consumir el WebMethod SOAP definitivo de validación de pago
    /// Just-In-Time (sin distinguir si el socio pagó por QR simple, efectivo, tarjeta u otro medio).
    /// </summary>
    public Task<ResultadoValidacionPagoWsDto> VerificarPagoJustInTimeAsync(
        int codigoSocio,
        int numeroOrden,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // TODO: Reemplazar este marcador invocando el WebMethod SOAP definitivo en IWsBsSoapChannel
        // utilizando _options.ValidacionPagoWebMethod cuando se confirme el nombre y firma del método.
        _logger.LogWarning(
            "Validación de pago Just-In-Time ejecutada en modo marcador ({WebMethod}) para Socio={CodigoSocio}, Orden={NumeroOrden}.",
            _options.ValidacionPagoWebMethod,
            codigoSocio,
            numeroOrden);

        return Task.FromResult(new ResultadoValidacionPagoWsDto(
            PagoAcreditado: false,
            DeudaPendiente: 0m,
            WebMethodInvocado: _options.ValidacionPagoWebMethod,
            DetalleCrudo: "MARCA_ENDPOINT_PENDIENTE_WEBMETHOD_SOAP",
            FechaUltimoPago: null,
            EsMarcadorPendiente: true));
    }

    /// <summary>
    /// MARCA / PLACEHOLDER: Punto de extensión para consumir el WebMethod SOAP definitivo de consulta de reconexiones.
    /// </summary>
    public Task<IReadOnlyList<OrdenIngestaWsDto>> ObtenerReconexionesAsync(
        int codigoRuta,
        int codigoSocio,
        int periodo,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // TODO: Reemplazar este marcador invocando el WebMethod SOAP definitivo de reconexiones en IWsBsSoapChannel
        // utilizando _options.ReconexionesWebMethod cuando se confirme el nombre y firma del método.
        _logger.LogWarning(
            "Consulta de reconexiones ejecutada en modo marcador ({WebMethod}) para Ruta={Ruta}, Socio={Socio}, Periodo={Periodo}.",
            _options.ReconexionesWebMethod,
            codigoRuta,
            codigoSocio,
            periodo);

        return Task.FromResult<IReadOnlyList<OrdenIngestaWsDto>>(Array.Empty<OrdenIngestaWsDto>());
    }

    private async Task<T> EjecutarConCanalAsync<T>(
        int timeoutSeconds,
        Func<IWsBsSoapChannel, Task<T>> accion,
        CancellationToken ct)
    {
        lock (_cbLock)
        {
            if (_circuitOpenedUntilUtc.HasValue && DateTime.UtcNow < _circuitOpenedUntilUtc.Value)
            {
                throw new InvalidOperationException(
                    $"Circuit breaker SOAP abierto hasta {_circuitOpenedUntilUtc.Value:O}.");
            }
        }

        var maxIntentos = 1 + Math.Max(0, _options.MaxRetries);
        Exception? ultimoError = null;

        for (var intento = 1; intento <= maxIntentos; intento++)
        {
            var binding = CrearBinding(timeoutSeconds);
            var endpoint = new EndpointAddress(_options.EndpointUrl);
            using var factory = new ChannelFactory<IWsBsSoapChannel>(binding, endpoint);
            var channel = factory.CreateChannel();

            try
            {
                ct.ThrowIfCancellationRequested();
                var result = await accion(channel);
                ((ICommunicationObject)channel).Close();

                lock (_cbLock)
                {
                    _consecutiveFailures = 0;
                    _circuitOpenedUntilUtc = null;
                }
                return result;
            }
            catch (OperationCanceledException)
            {
                ((ICommunicationObject)channel).Abort();
                throw;
            }
            catch (Exception ex)
            {
                ((ICommunicationObject)channel).Abort();
                ultimoError = ex;
                _logger.LogWarning(ex,
                    "Fallo SOAP wsBS en intento {Intento}/{MaxIntentos}.",
                    intento,
                    maxIntentos);

                if (intento < maxIntentos)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * intento), ct);
                }
            }
        }

        lock (_cbLock)
        {
            _consecutiveFailures++;
            var threshold = Math.Max(1, _options.CircuitBreakerFailureThreshold);
            if (_consecutiveFailures >= threshold)
            {
                _circuitOpenedUntilUtc = DateTime.UtcNow.AddSeconds(Math.Max(5, _options.CircuitBreakerOpenSeconds));
                _logger.LogError(
                    "Circuit breaker SOAP abierto por {Segundos}s tras {Fallos} fallos consecutivos.",
                    _options.CircuitBreakerOpenSeconds,
                    _consecutiveFailures);
            }
        }

        throw ultimoError ?? new CommunicationException("Error desconocido en llamada SOAP wsBS.");
    }

    private Binding CrearBinding(int timeoutSeconds)
    {
        var timeout = TimeSpan.FromSeconds(Math.Max(2, timeoutSeconds));
        var isHttps = _options.EndpointUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        var securityMode = isHttps ? BasicHttpSecurityMode.Transport : BasicHttpSecurityMode.None;

        return new BasicHttpBinding(securityMode)
        {
            MaxReceivedMessageSize = _options.MaxReceivedMessageSizeBytes,
            MaxBufferSize = _options.MaxReceivedMessageSizeBytes,
            OpenTimeout = timeout,
            SendTimeout = timeout,
            ReceiveTimeout = timeout,
            TextEncoding = Encoding.UTF8,
            ReaderQuotas = new XmlDictionaryReaderQuotas
            {
                MaxDepth = 64,
                MaxStringContentLength = _options.MaxReceivedMessageSizeBytes,
                MaxArrayLength = _options.MaxReceivedMessageSizeBytes,
                MaxBytesPerRead = _options.MaxReceivedMessageSizeBytes
            }
        };
    }
}
