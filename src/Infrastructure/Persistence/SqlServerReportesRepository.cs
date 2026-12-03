using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Domain.Enums;

namespace SystemCorteReconex.Infrastructure.Persistence;

public sealed class SqlServerReportesRepository : IRepositorioReportes
{
    private readonly string _connectionString;

    public SqlServerReportesRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:DefaultConnection.");
    }

    public async Task<IReadOnlyList<OrdenMapaPinDto>> ObtenerOrdenesMapaAsync(
        int? periodo,
        TipoOrden? tipoOrden,
        EstadoOrden? estado,
        int? zonaId,
        int? personaId,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                o.OrdenId,
                o.TipoOrden,
                o.Estado,
                o.Prioridad,
                COALESCE(o.UbicacionSnapped.Lat, o.UbicacionOriginal.Lat) AS Lat,
                COALESCE(o.UbicacionSnapped.Long, o.UbicacionOriginal.Long) AS Lon,
                o.CodigoSocio,
                o.NumeroOrdenWs,
                o.CodigoRuta,
                o.ZonaId,
                o.PersonaAsignadaId,
                o.ClienteNombre,
                o.Medidor,
                o.Direccion
            FROM dbo.Ordenes o
            WHERE (@Periodo IS NULL OR o.Periodo = @Periodo)
              AND (@TipoOrden IS NULL OR o.TipoOrden = @TipoOrden)
              AND (@Estado IS NULL OR o.Estado = @Estado)
              AND (@ZonaId IS NULL OR o.ZonaId = @ZonaId)
              AND (@PersonaId IS NULL OR o.PersonaAsignadaId = @PersonaId);
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<MapaRow>(new CommandDefinition(sql, new
        {
            Periodo = periodo,
            TipoOrden = tipoOrden.HasValue ? (byte?)tipoOrden.Value : null,
            Estado = estado.HasValue ? (byte?)estado.Value : null,
            ZonaId = zonaId,
            PersonaId = personaId
        }, commandTimeout: 60, cancellationToken: ct));

        return rows.Select(r => new OrdenMapaPinDto(
            r.OrdenId,
            (TipoOrden)r.TipoOrden,
            (EstadoOrden)r.Estado,
            (PrioridadOrden)r.Prioridad,
            r.Lat,
            r.Lon,
            r.CodigoSocio,
            r.NumeroOrdenWs,
            r.CodigoRuta,
            r.ZonaId,
            r.PersonaAsignadaId,
            r.ClienteNombre,
            r.Medidor,
            r.Direccion)).ToList();
    }

    public async Task<PagedResultDto<OrdenListadoItemDto>> ObtenerOrdenesPaginadasAsync(
        int? periodo,
        TipoOrden? tipoOrden,
        EstadoOrden? estado,
        int? zonaId,
        string? buscar,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        var safePage = Math.Max(1, page);
        var safeSize = Math.Clamp(pageSize, 10, 200);
        var offset = (safePage - 1) * safeSize;

        const string sql = """
            SELECT COUNT(*)
            FROM dbo.Ordenes o
            WHERE (@Periodo IS NULL OR o.Periodo = @Periodo)
              AND (@TipoOrden IS NULL OR o.TipoOrden = @TipoOrden)
              AND (@Estado IS NULL OR o.Estado = @Estado)
              AND (@ZonaId IS NULL OR o.ZonaId = @ZonaId)
              AND (@Buscar IS NULL OR o.ClienteNombre LIKE @LikeBuscar OR o.Medidor LIKE @LikeBuscar OR CAST(o.CodigoSocio AS NVARCHAR(20)) = @Buscar);

            SELECT
                o.OrdenId,
                o.TipoOrden,
                o.NumeroOrdenWs,
                o.CodigoSocio,
                o.CodigoRuta,
                o.Periodo,
                o.Medidor,
                o.ClienteNombre,
                o.Direccion,
                o.DeudaReferencial,
                o.Estado,
                o.Prioridad,
                o.ZonaId,
                o.PersonaAsignadaId,
                CASE WHEN p.PersonaId IS NULL THEN NULL ELSE CONCAT(p.Nombres, ' ', p.Apellidos) END AS OperarioNombre,
                o.FechaIngesta,
                o.FechaEjecucion
            FROM dbo.Ordenes o
            LEFT JOIN dbo.Personas p ON p.PersonaId = o.PersonaAsignadaId
            WHERE (@Periodo IS NULL OR o.Periodo = @Periodo)
              AND (@TipoOrden IS NULL OR o.TipoOrden = @TipoOrden)
              AND (@Estado IS NULL OR o.Estado = @Estado)
              AND (@ZonaId IS NULL OR o.ZonaId = @ZonaId)
              AND (@Buscar IS NULL OR o.ClienteNombre LIKE @LikeBuscar OR o.Medidor LIKE @LikeBuscar OR CAST(o.CodigoSocio AS NVARCHAR(20)) = @Buscar)
            ORDER BY o.Prioridad ASC, o.OrdenId DESC
            OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
            """;

        await using var conn = new SqlConnection(_connectionString);
        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            Periodo = periodo,
            TipoOrden = tipoOrden.HasValue ? (byte?)tipoOrden.Value : null,
            Estado = estado.HasValue ? (byte?)estado.Value : null,
            ZonaId = zonaId,
            Buscar = string.IsNullOrWhiteSpace(buscar) ? null : buscar.Trim(),
            LikeBuscar = string.IsNullOrWhiteSpace(buscar) ? null : $"%{buscar.Trim()}%",
            Offset = offset,
            PageSize = safeSize
        }, cancellationToken: ct));

        var total = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<OrdenListadoRow>()).Select(r => new OrdenListadoItemDto(
            r.OrdenId,
            (TipoOrden)r.TipoOrden,
            r.NumeroOrdenWs,
            r.CodigoSocio,
            r.CodigoRuta,
            r.Periodo,
            r.Medidor,
            r.ClienteNombre,
            r.Direccion,
            r.DeudaReferencial,
            (EstadoOrden)r.Estado,
            (PrioridadOrden)r.Prioridad,
            r.ZonaId,
            r.PersonaAsignadaId,
            r.OperarioNombre,
            r.FechaIngesta,
            r.FechaEjecucion)).ToList();

        return new PagedResultDto<OrdenListadoItemDto>(items, total, safePage, safeSize);
    }

    public async Task<ResumenOperativoDto> ObtenerResumenAsync(int? periodo, CancellationToken ct)
    {
        const string sql = """
            SELECT
                COUNT(*) AS TotalOrdenes,
                ISNULL(SUM(CASE WHEN Estado = 1 THEN 1 ELSE 0 END), 0) AS Pendientes,
                ISNULL(SUM(CASE WHEN Estado = 2 THEN 1 ELSE 0 END), 0) AS Asignadas,
                ISNULL(SUM(CASE WHEN Estado = 3 THEN 1 ELSE 0 END), 0) AS EnRuta,
                ISNULL(SUM(CASE WHEN Estado = 4 THEN 1 ELSE 0 END), 0) AS Ejecutadas,
                ISNULL(SUM(CASE WHEN Estado = 5 THEN 1 ELSE 0 END), 0) AS CanceladasPorPago,
                ISNULL(SUM(CASE WHEN Estado = 6 THEN 1 ELSE 0 END), 0) AS Observadas,
                ISNULL(SUM(CASE WHEN TipoOrden = 1 THEN 1 ELSE 0 END), 0) AS TotalCortes,
                ISNULL(SUM(CASE WHEN TipoOrden = 2 THEN 1 ELSE 0 END), 0) AS TotalReconexiones,
                ISNULL(SUM(CASE WHEN ValidadoOffline = 1 THEN 1 ELSE 0 END), 0) AS ValidacionesOffline,
                (SELECT COUNT(*) FROM dbo.Personas WHERE Activo = 1) AS OperariosActivos
            FROM dbo.Ordenes
            WHERE (@Periodo IS NULL OR Periodo = @Periodo);
            """;

        await using var conn = new SqlConnection(_connectionString);
        return await conn.QuerySingleAsync<ResumenOperativoDto>(
            new CommandDefinition(sql, new { Periodo = periodo }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<TiempoAtencionItemDto>> ObtenerTiemposAtencionAsync(int? periodo, CancellationToken ct)
    {
        const string sql = """
            SELECT
                o.PersonaAsignadaId AS PersonaId,
                COALESCE(CONCAT(p.Nombres, ' ', p.Apellidos), N'Sin asignar') AS OperarioNombre,
                o.ZonaId,
                COALESCE(z.Nombre, N'Sin zona') AS ZonaNombre,
                COUNT(*) AS OrdenesEjecutadas,
                AVG(CAST(DATEDIFF(SECOND, o.FechaIngesta, o.FechaEjecucion) AS FLOAT) / 60.0) AS PromedioMinutosAtencion,
                MIN(CAST(DATEDIFF(SECOND, o.FechaIngesta, o.FechaEjecucion) AS FLOAT) / 60.0) AS MinimoMinutos,
                MAX(CAST(DATEDIFF(SECOND, o.FechaIngesta, o.FechaEjecucion) AS FLOAT) / 60.0) AS MaximoMinutos
            FROM dbo.Ordenes o
            LEFT JOIN dbo.Personas p ON p.PersonaId = o.PersonaAsignadaId
            LEFT JOIN dbo.Zonas z ON z.ZonaId = o.ZonaId
            WHERE o.Estado = 4
              AND o.FechaEjecucion IS NOT NULL
              AND (@Periodo IS NULL OR o.Periodo = @Periodo)
            GROUP BY o.PersonaAsignadaId, p.Nombres, p.Apellidos, o.ZonaId, z.Nombre
            ORDER BY OrdenesEjecutadas DESC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var items = await conn.QueryAsync<TiempoAtencionItemDto>(
            new CommandDefinition(sql, new { Periodo = periodo }, cancellationToken: ct));
        return items.ToList();
    }

    public async Task<IReadOnlyList<RutaItineroReporteDto>> ObtenerRutasItineroAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT
                rc.RutaCalculadaId,
                rc.ZonaId,
                COALESCE(z.Nombre, N'Zona eliminada') AS ZonaNombre,
                rc.PersonaId,
                COALESCE(CONCAT(p.Nombres, ' ', p.Apellidos), N'Sin operario') AS OperarioNombre,
                rc.CantidadPuntos,
                ROUND(rc.DistanciaTotalMetros / 1000.0, 2) AS DistanciaKm,
                ROUND(rc.TiempoEstimadoSegundos / 60.0, 1) AS TiempoEstimadoMinutos,
                rc.GeometriaJson,
                rc.FechaCalculoUtc
            FROM dbo.RutasCalculadas rc
            LEFT JOIN dbo.Zonas z ON z.ZonaId = rc.ZonaId
            LEFT JOIN dbo.Personas p ON p.PersonaId = rc.PersonaId
            ORDER BY rc.FechaCalculoUtc DESC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<RutaItineroReporteDto>(new CommandDefinition(sql, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<CorteEvitadoItemDto>> ObtenerCortesEvitadosAsync(
        int? periodo,
        int maxRegistros,
        CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (@MaxRegistros)
                o.OrdenId,
                o.CodigoSocio,
                o.NumeroOrdenWs,
                o.ClienteNombre,
                o.Direccion,
                o.DeudaReferencial,
                COALESCE(a.WebMethodInvocado, N'Desconocido') AS WebMethodInvocado,
                COALESCE(a.TipoValidacion, 1) AS TipoValidacion,
                COALESCE(a.FechaConsulta, o.FechaActualizacion) AS FechaDeteccionUtc
            FROM dbo.Ordenes o
            OUTER APPLY (
                SELECT TOP 1 WebMethodInvocado, TipoValidacion, FechaConsulta
                FROM dbo.AuditoriaQR aq
                WHERE aq.OrdenId = o.OrdenId AND aq.PagoDetectado = 1
                ORDER BY aq.FechaConsulta DESC
            ) a
            WHERE o.Estado = 5
              AND (@Periodo IS NULL OR o.Periodo = @Periodo)
            ORDER BY FechaDeteccionUtc DESC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var items = await conn.QueryAsync<CorteEvitadoItemDto>(
            new CommandDefinition(sql, new { Periodo = periodo, MaxRegistros = maxRegistros }, cancellationToken: ct));
        return items.ToList();
    }

    private sealed class MapaRow
    {
        public long OrdenId { get; set; }
        public byte TipoOrden { get; set; }
        public byte Estado { get; set; }
        public byte Prioridad { get; set; }
        public double Lat { get; set; }
        public double Lon { get; set; }
        public int CodigoSocio { get; set; }
        public int NumeroOrdenWs { get; set; }
        public int CodigoRuta { get; set; }
        public int? ZonaId { get; set; }
        public int? PersonaAsignadaId { get; set; }
        public string? ClienteNombre { get; set; }
        public string? Medidor { get; set; }
        public string? Direccion { get; set; }
    }

    private sealed class OrdenListadoRow
    {
        public long OrdenId { get; set; }
        public byte TipoOrden { get; set; }
        public int NumeroOrdenWs { get; set; }
        public int CodigoSocio { get; set; }
        public int CodigoRuta { get; set; }
        public int Periodo { get; set; }
        public string? Medidor { get; set; }
        public string? ClienteNombre { get; set; }
        public string? Direccion { get; set; }
        public decimal DeudaReferencial { get; set; }
        public byte Estado { get; set; }
        public byte Prioridad { get; set; }
        public int? ZonaId { get; set; }
        public int? PersonaAsignadaId { get; set; }
        public string? OperarioNombre { get; set; }
        public DateTime FechaIngesta { get; set; }
        public DateTime? FechaEjecucion { get; set; }
    }
}
