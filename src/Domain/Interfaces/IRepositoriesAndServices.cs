using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Domain.Interfaces;

public sealed record ResumenUpsertOrdenes(int TotalProcesados, int Insertados, int Actualizados);

public sealed record OrdenParaValidacionDelta(
    long OrdenId,
    int CodigoSocio,
    int NumeroOrdenWs,
    EstadoOrden Estado);

public sealed record OrdenDeltaItem(
    long OrdenId,
    TipoOrden TipoOrden,
    int NumeroOrdenWs,
    int CodigoSocio,
    EstadoOrden Estado,
    PrioridadOrden Prioridad,
    double Latitud,
    double Longitud,
    string? ClienteNombre,
    string? Direccion,
    string? Medidor,
    DateTime FechaActualizacion);

public sealed record OrdenAsignadaMovilItem(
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
    DateTime FechaActualizacionUtc);

public interface IRepositorioOrdenes
{
    Task<ResumenUpsertOrdenes> UpsertLoteOrdenesAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct);
    Task<IReadOnlyList<(long OrdenId, Coordenada Origen)>> ObtenerPendientesDeSnapAsync(int maxRegistros, CancellationToken ct);
    Task ActualizarUbicacionesSnappedAsync(IReadOnlyCollection<(long OrdenId, Coordenada Snapped)> actualizados, CancellationToken ct);
    Task<Orden?> ObtenerPorIdAsync(long ordenId, CancellationToken ct);
    Task MarcarCanceladoPorPagoAsync(long ordenId, CancellationToken ct);
    Task RegistrarAuditoriaQrAsync(AuditoriaQr auditoria, CancellationToken ct);
    Task<IReadOnlyList<OrdenParaValidacionDelta>> ObtenerOrdenesActivasParaDeltaAsync(TipoOrden tipoOrden, int maxRegistros, CancellationToken ct);
    Task<IReadOnlyList<OrdenDeltaItem>> ObtenerDeltaSyncAsync(DateTime desdeUtc, int? personaId, CancellationToken ct);
    Task<IReadOnlyList<OrdenAsignadaMovilItem>> ObtenerOrdenesAsignadasMovilAsync(
        int personaId,
        bool permiteCortes,
        bool permiteReconexiones,
        CancellationToken ct);
    Task<bool> RegistrarEjecucionAsync(
        long ordenId,
        int lectura,
        string? observacion,
        string? fotoRuta,
        Coordenada ubicacion,
        bool validadoOffline,
        DateTime fechaEjecucionUtc,
        CancellationToken ct);
    Task<Orden> InsertarReconexionEnVivoAsync(Orden orden, CancellationToken ct);
    Task<IReadOnlyList<Orden>> ObtenerReconexionesActivasPorZonaAsync(int zonaId, CancellationToken ct);
    Task<IReadOnlyList<Orden>> ObtenerReconexionesRecientesAsync(DateTime desdeUtc, CancellationToken ct);
}

public interface IRepositorioAuth
{
    Task<UsuarioAuth?> ObtenerUsuarioPorUsernameAsync(string username, CancellationToken ct);
    Task ActualizarRefreshTokenAsync(int usuarioId, string refreshToken, DateTime expiracionUtc, CancellationToken ct);
    Task ActualizarDeviceTokenPushAsync(int personaId, string deviceToken, CancellationToken ct);
}

public sealed record ResultadoSnap(bool Exitoso, Coordenada? UbicacionSnapped, float DistanciaMetros);

public sealed record ResultadoRutaBase(
    bool Exitoso,
    float DistanciaTotalMetros,
    float TiempoEstimadoSegundos,
    IReadOnlyList<Coordenada> Geometria);

public interface IRoutingEngine
{
    bool EstaListo { get; }
    Task InicializarAsync(CancellationToken ct);
    ResultadoSnap SnapToRoad(Coordenada origen, double radioBusquedaMetros = 150);
    IReadOnlyList<(long OrdenId, Coordenada? Snapped, float DistanciaMetros)> SnapLote(
        IReadOnlyCollection<(long OrdenId, Coordenada Origen)> puntos,
        double radioBusquedaMetros = 150);
    ResultadoRutaBase CalcularRutaBase(IReadOnlyList<Coordenada> puntos);
}
