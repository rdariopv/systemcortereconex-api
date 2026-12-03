using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;
using SystemCorteReconex.Domain.Enums;

namespace SystemCorteReconex.Infrastructure.Persistence;

public sealed class SqlServerZonasRepository : IRepositorioZonas
{
    private readonly string _connectionString;

    public SqlServerZonasRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:DefaultConnection.");
    }

    public async Task<IReadOnlyList<ZonaDto>> ListarZonasAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT
                z.ZonaId,
                z.CodigoRutaWs,
                z.Nombre,
                z.Descripcion,
                COALESCE(z.GeoJson, N'{}') AS GeoJson,
                z.PersonaAsignadaId,
                CASE WHEN p.PersonaId IS NULL THEN NULL ELSE CONCAT(p.Nombres, ' ', p.Apellidos) END AS PersonaAsignadaNombre,
                z.Activa,
                (SELECT COUNT(*) FROM dbo.Ordenes o WHERE o.ZonaId = z.ZonaId) AS CantidadOrdenesAsignadas,
                z.FechaActualizacion
            FROM dbo.Zonas z
            LEFT JOIN dbo.Personas p ON p.PersonaId = z.PersonaAsignadaId
            ORDER BY z.Nombre;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<ZonaDto>(new CommandDefinition(sql, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<ZonaDto?> ObtenerPorIdAsync(int zonaId, CancellationToken ct)
    {
        const string sql = """
            SELECT
                z.ZonaId,
                z.CodigoRutaWs,
                z.Nombre,
                z.Descripcion,
                COALESCE(z.GeoJson, N'{}') AS GeoJson,
                z.PersonaAsignadaId,
                CASE WHEN p.PersonaId IS NULL THEN NULL ELSE CONCAT(p.Nombres, ' ', p.Apellidos) END AS PersonaAsignadaNombre,
                z.Activa,
                (SELECT COUNT(*) FROM dbo.Ordenes o WHERE o.ZonaId = z.ZonaId) AS CantidadOrdenesAsignadas,
                z.FechaActualizacion
            FROM dbo.Zonas z
            LEFT JOIN dbo.Personas p ON p.PersonaId = z.PersonaAsignadaId
            WHERE z.ZonaId = @ZonaId;
            """;

        await using var conn = new SqlConnection(_connectionString);
        return await conn.QuerySingleOrDefaultAsync<ZonaDto>(new CommandDefinition(sql, new { ZonaId = zonaId }, cancellationToken: ct));
    }

    public async Task<int> CrearZonaAsync(GuardarZonaRequest request, string wktPoligono, CancellationToken ct)
    {
        const string sql = """
            DECLARE @Poly GEOGRAPHY = geography::STGeomFromText(@Wkt, 4326).MakeValid();
            IF @Poly.EnvelopeAngle() > 90
                SET @Poly = @Poly.ReorientObject();

            INSERT INTO dbo.Zonas (CodigoRutaWs, Nombre, Descripcion, Poligono, GeoJson, PersonaAsignadaId, Activa, FechaActualizacion)
            VALUES (@CodigoRutaWs, @Nombre, @Descripcion, @Poly, @GeoJson, @PersonaAsignadaId, @Activa, SYSUTCDATETIME());

            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """;

        await using var conn = new SqlConnection(_connectionString);
        return await conn.ExecuteScalarAsync<int>(new CommandDefinition(sql, new
        {
            request.CodigoRutaWs,
            Nombre = request.Nombre.Trim(),
            Descripcion = request.Descripcion?.Trim(),
            Wkt = wktPoligono,
            request.GeoJson,
            request.PersonaAsignadaId,
            request.Activa
        }, cancellationToken: ct));
    }

    public async Task<bool> ActualizarZonaAsync(int zonaId, GuardarZonaRequest request, string wktPoligono, CancellationToken ct)
    {
        const string sql = """
            DECLARE @Poly GEOGRAPHY = geography::STGeomFromText(@Wkt, 4326).MakeValid();
            IF @Poly.EnvelopeAngle() > 90
                SET @Poly = @Poly.ReorientObject();

            UPDATE dbo.Zonas
            SET CodigoRutaWs       = @CodigoRutaWs,
                Nombre             = @Nombre,
                Descripcion        = @Descripcion,
                Poligono           = @Poly,
                GeoJson            = @GeoJson,
                PersonaAsignadaId  = @PersonaAsignadaId,
                Activa             = @Activa,
                FechaActualizacion = SYSUTCDATETIME()
            WHERE ZonaId = @ZonaId;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var affected = await conn.ExecuteAsync(new CommandDefinition(sql, new
        {
            ZonaId = zonaId,
            request.CodigoRutaWs,
            Nombre = request.Nombre.Trim(),
            Descripcion = request.Descripcion?.Trim(),
            Wkt = wktPoligono,
            request.GeoJson,
            request.PersonaAsignadaId,
            request.Activa
        }, cancellationToken: ct));

        return affected > 0;
    }

    public async Task<bool> EliminarZonaAsync(int zonaId, CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE dbo.Ordenes
            SET ZonaId = NULL,
                PersonaAsignadaId = CASE WHEN Estado = 2 THEN NULL ELSE PersonaAsignadaId END,
                Estado = CASE WHEN Estado = 2 THEN 1 ELSE Estado END,
                FechaActualizacion = SYSUTCDATETIME()
            WHERE ZonaId = @ZonaId;

            UPDATE dbo.RutasCalculadas SET ZonaId = NULL WHERE ZonaId = @ZonaId;
            """,
            new { ZonaId = zonaId },
            transaction: tx,
            cancellationToken: ct));

        var affected = await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM dbo.Zonas WHERE ZonaId = @ZonaId;",
            new { ZonaId = zonaId },
            transaction: tx,
            cancellationToken: ct));

        await tx.CommitAsync(ct);
        return affected > 0;
    }

    public async Task<ResultadoAsignacionZonaDto?> AsignarOrdenesPorPoligonoAsync(
        int zonaId,
        int? personaIdOverride,
        CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);

        var zonaInfo = await conn.QuerySingleOrDefaultAsync<(int ZonaId, int? PersonaAsignadaId)>(
            new CommandDefinition(
                "SELECT ZonaId, PersonaAsignadaId FROM dbo.Zonas WHERE ZonaId = @ZonaId;",
                new { ZonaId = zonaId },
                cancellationToken: ct));

        if (zonaInfo.ZonaId == 0)
        {
            return null;
        }

        var personaId = personaIdOverride ?? zonaInfo.PersonaAsignadaId;
        var roles = personaId.HasValue
            ? (await conn.QueryAsync<string>(new CommandDefinition(
                """
                SELECT r.Nombre
                FROM dbo.PersonaRoles pr
                INNER JOIN dbo.Roles r ON r.RolId = pr.RolId
                WHERE pr.PersonaId = @PersonaId AND r.Activo = 1;
                """,
                new { PersonaId = personaId.Value },
                cancellationToken: ct))).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var (permiteCortes, permiteReconexiones, perfilLabel) = DeterminarPermisosPerfil(roles);

        const string asignarSql = """
            DECLARE @Poly GEOGRAPHY = (SELECT Poligono FROM dbo.Zonas WHERE ZonaId = @ZonaId);

            IF @PersonaId IS NOT NULL
            BEGIN
                UPDATE dbo.Zonas
                SET PersonaAsignadaId = @PersonaId,
                    FechaActualizacion = SYSUTCDATETIME()
                WHERE ZonaId = @ZonaId;
            END

            SELECT o.OrdenId, o.TipoOrden
            INTO #OrdenesEnZona
            FROM dbo.Ordenes o
            WHERE o.Estado IN (1, 2)
              AND (
                    (o.UbicacionSnapped IS NOT NULL AND o.UbicacionSnapped.STIntersects(@Poly) = 1)
                 OR (o.UbicacionSnapped IS NULL AND o.UbicacionOriginal.STIntersects(@Poly) = 1)
              );

            UPDATE o
            SET o.ZonaId = @ZonaId,
                o.PersonaAsignadaId = CASE
                    WHEN @PersonaId IS NOT NULL
                     AND ((o.TipoOrden = 1 AND @PermiteCortes = 1) OR (o.TipoOrden = 2 AND @PermiteReconexiones = 1))
                    THEN @PersonaId
                    ELSE o.PersonaAsignadaId
                END,
                o.Estado = CASE
                    WHEN @PersonaId IS NOT NULL
                     AND ((o.TipoOrden = 1 AND @PermiteCortes = 1) OR (o.TipoOrden = 2 AND @PermiteReconexiones = 1))
                    THEN 2
                    ELSE o.Estado
                END,
                o.FechaActualizacion = SYSUTCDATETIME()
            FROM dbo.Ordenes o
            INNER JOIN #OrdenesEnZona oz ON oz.OrdenId = o.OrdenId;

            SELECT
                (SELECT COUNT(*) FROM #OrdenesEnZona) AS OrdenesDentroPoligono,
                (SELECT COUNT(*) FROM #OrdenesEnZona oz
                 WHERE @PersonaId IS NOT NULL
                   AND ((oz.TipoOrden = 1 AND @PermiteCortes = 1) OR (oz.TipoOrden = 2 AND @PermiteReconexiones = 1))) AS OrdenesAsignadas;
            """;

        var counts = await conn.QuerySingleAsync<(int OrdenesDentroPoligono, int OrdenesAsignadas)>(
            new CommandDefinition(asignarSql, new
            {
                ZonaId = zonaId,
                PersonaId = personaId,
                PermiteCortes = permiteCortes,
                PermiteReconexiones = permiteReconexiones
            }, commandTimeout: 120, cancellationToken: ct));

        return new ResultadoAsignacionZonaDto(
            zonaId,
            counts.OrdenesDentroPoligono,
            counts.OrdenesAsignadas,
            perfilLabel);
    }

    public async Task<IReadOnlyList<(double Lat, double Lon)>> ObtenerCoordenadasOrdenesZonaAsync(
        int zonaId,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                COALESCE(UbicacionSnapped.Lat, UbicacionOriginal.Lat) AS Lat,
                COALESCE(UbicacionSnapped.Long, UbicacionOriginal.Long) AS Lon
            FROM dbo.Ordenes
            WHERE ZonaId = @ZonaId
              AND Estado IN (1, 2, 3)
            ORDER BY Prioridad ASC, OrdenId ASC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var coords = await conn.QueryAsync<(double Lat, double Lon)>(
            new CommandDefinition(sql, new { ZonaId = zonaId }, cancellationToken: ct));

        return coords.ToList();
    }

    public async Task<long> GuardarRutaCalculadaAsync(
        int zonaId,
        int? personaId,
        int cantidadPuntos,
        double distanciaMetros,
        double tiempoSegundos,
        string geometriaJson,
        CancellationToken ct)
    {
        const string sql = """
            INSERT INTO dbo.RutasCalculadas (
                ZonaId, PersonaId, CantidadPuntos, DistanciaTotalMetros, TiempoEstimadoSegundos, GeometriaJson
            )
            VALUES (
                @ZonaId, @PersonaId, @CantidadPuntos, @DistanciaTotalMetros, @TiempoEstimadoSegundos, @GeometriaJson
            );
            SELECT CAST(SCOPE_IDENTITY() AS BIGINT);
            """;

        await using var conn = new SqlConnection(_connectionString);
        return await conn.ExecuteScalarAsync<long>(new CommandDefinition(sql, new
        {
            ZonaId = zonaId,
            PersonaId = personaId,
            CantidadPuntos = cantidadPuntos,
            DistanciaTotalMetros = distanciaMetros,
            TiempoEstimadoSegundos = tiempoSegundos,
            GeometriaJson = geometriaJson
        }, cancellationToken: ct));
    }

    public static (bool PermiteCortes, bool PermiteReconexiones, string PerfilLabel) DeterminarPermisosPerfil(
        IReadOnlySet<string> roles)
    {
        if (roles.Count == 0)
        {
            return (false, false, "SinOperario");
        }

        if (roles.Contains(RolesSistema.Hibrido) ||
            (roles.Contains(RolesSistema.Cortador) && roles.Contains(RolesSistema.Reconectador)) ||
            roles.Contains(RolesSistema.Admin) ||
            roles.Contains(RolesSistema.Supervisor))
        {
            return (true, true, RolesSistema.Hibrido);
        }

        if (roles.Contains(RolesSistema.Reconectador))
        {
            return (false, true, RolesSistema.Reconectador);
        }

        if (roles.Contains(RolesSistema.Cortador))
        {
            return (true, false, RolesSistema.Cortador);
        }

        return (false, false, "SinRolOperativo");
    }
}
