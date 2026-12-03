using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Application.Services;
using SystemCorteReconex.Domain.Interfaces;

namespace SystemCorteReconex.Api.Workers;

/// <summary>
/// Compila o carga bolivia.routerdb al arranque sin bloquear el levantamiento del servidor HTTP.
/// </summary>
public sealed class ItineroWarmupService : BackgroundService
{
    private readonly IRoutingEngine _routingEngine;
    private readonly ILogger<ItineroWarmupService> _logger;

    public ItineroWarmupService(IRoutingEngine routingEngine, ILogger<ItineroWarmupService> logger)
    {
        _routingEngine = routingEngine;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            await _routingEngine.InicializarAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error inicializando el motor Itinero en background.");
        }
    }
}

/// <summary>
/// Worker periódico de ingesta masiva (~17,000 puntos) invocando W2Corte_ReporteParaCortesSIG.
/// </summary>
public sealed class IngestaCortesWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SyncWorkersOptions _options;
    private readonly ILogger<IngestaCortesWorker> _logger;

    public IngestaCortesWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<SyncWorkersOptions> options,
        ILogger<IngestaCortesWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Habilitado)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(5, _options.IngestaCortesIntervalMinutes)));
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IngestaCortesService>();
                await service.EjecutarIngestaAsync(new IngestaCortesRequest(null, null, null, true), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error en ciclo de IngestaCortesWorker.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>
/// Worker periódico de Delta Sync para bajas automáticas por pago QR contra wsBS.
/// </summary>
public sealed class DeltaPagoQrWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SyncWorkersOptions _options;
    private readonly ILogger<DeltaPagoQrWorker> _logger;

    public DeltaPagoQrWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<SyncWorkersOptions> options,
        ILogger<DeltaPagoQrWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Habilitado)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(30, _options.DeltaQrIntervalSeconds)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<ValidacionQrJustInTimeService>();
                var bajas = await service.EjecutarDeltaSyncPagosAsync(200, stoppingToken);
                if (bajas > 0)
                {
                    _logger.LogInformation("DeltaPagoQrWorker dio de baja {Bajas} órdenes por pago QR.", bajas);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error en ciclo de DeltaPagoQrWorker.");
            }
        }
    }
}

/// <summary>
/// Worker periódico de consulta de reconexiones (marca lista para enlazar el WebMethod SOAP definitivo).
/// </summary>
public sealed class ConsultaReconexionesWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SyncWorkersOptions _options;
    private readonly ILogger<ConsultaReconexionesWorker> _logger;

    public ConsultaReconexionesWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<SyncWorkersOptions> options,
        ILogger<ConsultaReconexionesWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Habilitado)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(30, _options.ReconexionesIntervalSeconds)));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<SincronizacionReconexionesService>();
                await service.SincronizarAsync(null, null, null, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error en ciclo de ConsultaReconexionesWorker.");
            }
        }
    }
}
