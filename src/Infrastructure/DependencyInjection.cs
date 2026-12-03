using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Application.Options;
using SystemCorteReconex.Application.Services;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Infrastructure.Auth;
using SystemCorteReconex.Infrastructure.Persistence;
using SystemCorteReconex.Infrastructure.Routing;
using SystemCorteReconex.Infrastructure.SoapClient;

namespace SystemCorteReconex.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddBackendServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<SoapInstitutionalOptions>(
            configuration.GetSection(SoapInstitutionalOptions.SectionName));
        services.Configure<ItineroOptions>(
            configuration.GetSection(ItineroOptions.SectionName));
        services.Configure<JwtOptions>(
            configuration.GetSection(JwtOptions.SectionName));
        services.Configure<SyncWorkersOptions>(
            configuration.GetSection(SyncWorkersOptions.SectionName));
        services.Configure<DemoSimulationOptions>(
            configuration.GetSection(DemoSimulationOptions.SectionName));

        services.AddScoped<ISoapInstitucionalClient, WsBsSoapClient>();
        services.AddScoped<IRepositorioOrdenes, SqlServerOrdenesRepository>();
        services.AddScoped<IRepositorioAuth, SqlServerAuthRepository>();
        services.AddScoped<IRepositorioOperarios, SqlServerOperariosRepository>();
        services.AddScoped<IRepositorioConfiguracion, SqlServerConfiguracionRepository>();
        services.AddScoped<IRepositorioZonas, SqlServerZonasRepository>();
        services.AddScoped<IRepositorioTracking, SqlServerTrackingRepository>();
        services.AddScoped<IRepositorioReportes, SqlServerReportesRepository>();
        services.AddScoped<IRepositorioDemo, SqlServerDemoRepository>();
        services.AddSingleton<IRoutingEngine, ItineroRoutingEngine>();
        services.AddSingleton<JwtTokenGenerator>();

        services.AddScoped<IngestaCortesService>();
        services.AddScoped<ValidacionQrJustInTimeService>();
        services.AddScoped<SincronizacionReconexionesService>();
        services.AddScoped<SnapToRoadService>();

        return services;
    }
}
