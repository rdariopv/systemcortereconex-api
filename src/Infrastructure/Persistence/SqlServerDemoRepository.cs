using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Infrastructure.Persistence;

public sealed class SqlServerDemoRepository : IRepositorioDemo
{
    private readonly string _connectionString;

    public SqlServerDemoRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:DefaultConnection.");
    }

    public async Task<DemoEstadoDto> ObtenerEstadoDemoAsync(int periodoDemo, bool habilitado, CancellationToken ct)
    {
        const string sql = """
            SELECT
                SUM(CASE WHEN Estado IN (1, 2, 3) THEN 1 ELSE 0 END) AS Activas,
                SUM(CASE WHEN Estado = 4 THEN 1 ELSE 0 END) AS Ejecutadas,
                SUM(CASE WHEN Estado = 5 THEN 1 ELSE 0 END) AS Canceladas
            FROM dbo.Ordenes
            WHERE Periodo = @PeriodoDemo;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var row = await conn.QuerySingleAsync<(int? Activas, int? Ejecutadas, int? Canceladas)>(
            new CommandDefinition(sql, new { PeriodoDemo = periodoDemo }, cancellationToken: ct));

        return new DemoEstadoDto(
            habilitado,
            periodoDemo,
            row.Activas ?? 0,
            row.Ejecutadas ?? 0,
            row.Canceladas ?? 0);
    }

    public async Task<IReadOnlyList<Orden>> SembrarOrdenesDemoAsync(IReadOnlyCollection<Orden> ordenes, CancellationToken ct)
    {
        if (ordenes.Count == 0)
        {
            return Array.Empty<Orden>();
        }

        const string insertSql = """
            INSERT INTO dbo.Ordenes (
                TipoOrden, NumeroOrdenWs, CodigoSocio, CodigoRuta, Periodo,
                Medidor, ClienteNombre, Direccion, DeudaReferencial,
                UbicacionOriginal, UbicacionSnapped, PersonaAsignadaId,
                Estado, Prioridad, OrdenRutaSecuencia, FechaIngesta, FechaActualizacion
            )
            OUTPUT INSERTED.OrdenId
            VALUES (
                @TipoOrden, @NumeroOrdenWs, @CodigoSocio, @CodigoRuta, @Periodo,
                @Medidor, @ClienteNombre, @Direccion, @DeudaReferencial,
                geography::Point(@LatitudOrig, @LongitudOrig, 4326),
                geography::Point(@LatitudSnap, @LongitudSnap, 4326),
                @PersonaAsignadaId,
                @Estado, @Prioridad, @OrdenRutaSecuencia, SYSUTCDATETIME(), SYSUTCDATETIME()
            );
            """;

        var result = new List<Orden>(ordenes.Count);
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);

        foreach (var orden in ordenes)
        {
            var snapped = orden.UbicacionSnapped ?? orden.UbicacionOriginal;
            var newId = await conn.ExecuteScalarAsync<long>(new CommandDefinition(insertSql, new
            {
                TipoOrden = (byte)orden.TipoOrden,
                orden.NumeroOrdenWs,
                orden.CodigoSocio,
                orden.CodigoRuta,
                orden.Periodo,
                orden.Medidor,
                orden.ClienteNombre,
                orden.Direccion,
                orden.DeudaReferencial,
                LatitudOrig = orden.UbicacionOriginal.Latitud,
                LongitudOrig = orden.UbicacionOriginal.Longitud,
                LatitudSnap = snapped.Latitud,
                LongitudSnap = snapped.Longitud,
                orden.PersonaAsignadaId,
                Estado = (byte)orden.Estado,
                Prioridad = (byte)orden.Prioridad,
                orden.OrdenRutaSecuencia
            }, cancellationToken: ct));

            orden.OrdenId = newId;
            orden.UbicacionSnapped = snapped;
            result.Add(orden);
        }

        return result;
    }

    public async Task<LimpiarDemoResponse> LimpiarOrdenesDemoAsync(int periodoDemo, CancellationToken ct)
    {
        const string sql = """
            DELETE FROM dbo.UbicacionesOperarios
            WHERE PersonaId IN (
                SELECT PersonaId FROM dbo.Usuarios WHERE Username IN (N'sim_cortador', N'sim_reconectador')
            );

            DELETE FROM dbo.AuditoriaQR
            WHERE OrdenId IN (SELECT OrdenId FROM dbo.Ordenes WHERE Periodo = @PeriodoDemo);
            DECLARE @Auds INT = @@ROWCOUNT;

            DELETE FROM dbo.Ordenes
            WHERE Periodo = @PeriodoDemo;
            DECLARE @Ords INT = @@ROWCOUNT;

            SELECT @Ords AS OrdenesEliminadas, @Auds AS AuditoriasEliminadas;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var res = await conn.QuerySingleAsync<(int OrdenesEliminadas, int AuditoriasEliminadas)>(
            new CommandDefinition(sql, new { PeriodoDemo = periodoDemo }, cancellationToken: ct));

        return new LimpiarDemoResponse(res.OrdenesEliminadas, res.AuditoriasEliminadas);
    }

    public async Task<string?> ObtenerNombrePersonaAsync(int personaId, CancellationToken ct)
    {
        const string sql = """
            SELECT CONCAT(Nombres, ' ', Apellidos)
            FROM dbo.Personas
            WHERE PersonaId = @PersonaId;
            """;

        await using var conn = new SqlConnection(_connectionString);
        return await conn.ExecuteScalarAsync<string?>(
            new CommandDefinition(sql, new { PersonaId = personaId }, cancellationToken: ct));
    }

    public async Task<int> AsegurarOperarioSimuladoAsync(
        string username,
        string codigoEmpleado,
        string nombres,
        string apellidos,
        string rol,
        string passwordHash,
        CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        const string findSql = """
            SELECT PersonaId
            FROM dbo.Usuarios
            WHERE Username = @Username;
            """;

        var personaId = await conn.ExecuteScalarAsync<int?>(
            new CommandDefinition(findSql, new { Username = username }, transaction: tx, cancellationToken: ct));

        if (!personaId.HasValue)
        {
            const string insertPersonaSql = """
                INSERT INTO dbo.Personas (CodigoEmpleado, Nombres, Apellidos, Activo)
                VALUES (@CodigoEmpleado, @Nombres, @Apellidos, 1);
                SELECT CAST(SCOPE_IDENTITY() AS INT);
                """;

            personaId = await conn.ExecuteScalarAsync<int>(new CommandDefinition(insertPersonaSql, new
            {
                CodigoEmpleado = codigoEmpleado,
                Nombres = nombres,
                Apellidos = apellidos
            }, transaction: tx, cancellationToken: ct));

            const string insertUsuarioSql = """
                INSERT INTO dbo.Usuarios (PersonaId, Username, PasswordHash, Activo)
                VALUES (@PersonaId, @Username, @PasswordHash, 1);
                """;

            await conn.ExecuteAsync(new CommandDefinition(insertUsuarioSql, new
            {
                PersonaId = personaId.Value,
                Username = username,
                PasswordHash = passwordHash
            }, transaction: tx, cancellationToken: ct));
        }
        else
        {
            const string activateSql = """
                UPDATE dbo.Personas SET Activo = 1 WHERE PersonaId = @PersonaId;
                UPDATE dbo.Usuarios SET Activo = 1 WHERE PersonaId = @PersonaId;
                """;
            await conn.ExecuteAsync(new CommandDefinition(
                activateSql,
                new { PersonaId = personaId.Value },
                transaction: tx,
                cancellationToken: ct));
        }

        const string ensureRoleSql = """
            DECLARE @RolId INT = (SELECT TOP 1 RolId FROM dbo.Roles WHERE Nombre = @Rol);
            IF @RolId IS NOT NULL AND NOT EXISTS (
                SELECT 1 FROM dbo.PersonaRoles WHERE PersonaId = @PersonaId AND RolId = @RolId
            )
            BEGIN
                INSERT INTO dbo.PersonaRoles (PersonaId, RolId) VALUES (@PersonaId, @RolId);
            END
            """;

        await conn.ExecuteAsync(new CommandDefinition(ensureRoleSql, new
        {
            PersonaId = personaId.Value,
            Rol = rol
        }, transaction: tx, cancellationToken: ct));

        await tx.CommitAsync(ct);
        return personaId.Value;
    }

    public async Task<IReadOnlyList<Orden>> ObtenerOrdenesDemoPorPersonaAsync(
        int personaId,
        TipoOrden? tipoOrden,
        int periodoDemo,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                OrdenId,
                TipoOrden,
                NumeroOrdenWs,
                CodigoSocio,
                CodigoRuta,
                Periodo,
                Medidor,
                ClienteNombre,
                Direccion,
                DeudaReferencial,
                COALESCE(UbicacionSnapped.Lat, UbicacionOriginal.Lat) AS Latitud,
                COALESCE(UbicacionSnapped.Long, UbicacionOriginal.Long) AS Longitud,
                ZonaId,
                PersonaAsignadaId,
                Estado,
                Prioridad,
                OrdenRutaSecuencia,
                FechaIngesta,
                FechaActualizacion
            FROM dbo.Ordenes
            WHERE Periodo = @PeriodoDemo
              AND PersonaAsignadaId = @PersonaId
              AND Estado IN (1, 2, 3)
              AND (@TipoOrden IS NULL OR TipoOrden = @TipoOrden)
            ORDER BY COALESCE(OrdenRutaSecuencia, 2147483647) ASC, OrdenId ASC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<OrdenDemoRow>(new CommandDefinition(sql, new
        {
            PeriodoDemo = periodoDemo,
            PersonaId = personaId,
            TipoOrden = tipoOrden.HasValue ? (byte?)tipoOrden.Value : null
        }, cancellationToken: ct));

        return rows.Select(r => new Orden
        {
            OrdenId = r.OrdenId,
            TipoOrden = (TipoOrden)r.TipoOrden,
            NumeroOrdenWs = r.NumeroOrdenWs,
            CodigoSocio = r.CodigoSocio,
            CodigoRuta = r.CodigoRuta,
            Periodo = r.Periodo,
            Medidor = r.Medidor,
            ClienteNombre = r.ClienteNombre,
            Direccion = r.Direccion,
            DeudaReferencial = r.DeudaReferencial,
            UbicacionOriginal = new Coordenada(r.Latitud, r.Longitud),
            UbicacionSnapped = new Coordenada(r.Latitud, r.Longitud),
            ZonaId = r.ZonaId,
            PersonaAsignadaId = r.PersonaAsignadaId,
            Estado = (EstadoOrden)r.Estado,
            Prioridad = (PrioridadOrden)r.Prioridad,
            OrdenRutaSecuencia = r.OrdenRutaSecuencia,
            FechaIngesta = r.FechaIngesta,
            FechaActualizacion = r.FechaActualizacion
        }).ToList();
    }

    public async Task<UltimoGpsMovilDto?> ObtenerUltimoGpsMovilRealAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT TOP 1
                u.PersonaId,
                CONCAT(p.Nombres, ' ', p.Apellidos) AS NombreCompleto,
                u.Ubicacion.Lat AS Latitud,
                u.Ubicacion.Long AS Longitud,
                u.FechaReporteUtc
            FROM dbo.UbicacionesOperarios u
            INNER JOIN dbo.Personas p ON p.PersonaId = u.PersonaId
            LEFT JOIN dbo.Usuarios usr ON usr.PersonaId = p.PersonaId
            WHERE ISNULL(usr.Username, N'') NOT IN (N'sim_cortador', N'sim_reconectador')
            ORDER BY u.FechaReporteUtc DESC, u.UbicacionId DESC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        return await conn.QuerySingleOrDefaultAsync<UltimoGpsMovilDto>(
            new CommandDefinition(sql, cancellationToken: ct));
    }

    private sealed class OrdenDemoRow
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
        public double Latitud { get; set; }
        public double Longitud { get; set; }
        public int? ZonaId { get; set; }
        public int? PersonaAsignadaId { get; set; }
        public byte Estado { get; set; }
        public byte Prioridad { get; set; }
        public int? OrdenRutaSecuencia { get; set; }
        public DateTime FechaIngesta { get; set; }
        public DateTime FechaActualizacion { get; set; }
    }
}
