using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;

namespace SystemCorteReconex.Infrastructure.Persistence;

public sealed class SqlServerOperariosRepository : IRepositorioOperarios
{
    private readonly string _connectionString;

    public SqlServerOperariosRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:DefaultConnection.");
    }

    public async Task<IReadOnlyList<OperarioListItemDto>> ListarAsync(
        bool? soloActivos,
        string? rol,
        string? buscar,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                p.PersonaId,
                p.CodigoEmpleado,
                p.Nombres,
                p.Apellidos,
                p.Documento,
                p.Telefono,
                u.Username,
                CAST(CASE WHEN p.Activo = 1 AND u.Activo = 1 THEN 1 ELSE 0 END AS BIT) AS Activo
            FROM dbo.Personas p
            INNER JOIN dbo.Usuarios u ON u.PersonaId = p.PersonaId
            WHERE (@SoloActivos IS NULL OR (p.Activo = @SoloActivos AND u.Activo = @SoloActivos))
              AND (@Buscar IS NULL OR p.CodigoEmpleado LIKE @LikeBuscar OR p.Nombres LIKE @LikeBuscar OR p.Apellidos LIKE @LikeBuscar OR u.Username LIKE @LikeBuscar)
              AND (@Rol IS NULL OR EXISTS (
                    SELECT 1
                    FROM dbo.PersonaRoles pr
                    INNER JOIN dbo.Roles r ON r.RolId = pr.RolId
                    WHERE pr.PersonaId = p.PersonaId AND r.Nombre = @Rol
              ))
            ORDER BY p.Apellidos, p.Nombres;

            SELECT pr.PersonaId, r.Nombre AS RolNombre
            FROM dbo.PersonaRoles pr
            INNER JOIN dbo.Roles r ON r.RolId = pr.RolId
            WHERE r.Activo = 1;
            """;

        await using var conn = new SqlConnection(_connectionString);
        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(sql, new
        {
            SoloActivos = soloActivos,
            Rol = string.IsNullOrWhiteSpace(rol) ? null : rol.Trim(),
            Buscar = string.IsNullOrWhiteSpace(buscar) ? null : buscar.Trim(),
            LikeBuscar = string.IsNullOrWhiteSpace(buscar) ? null : $"%{buscar.Trim()}%"
        }, cancellationToken: ct));

        var personas = (await multi.ReadAsync<OperarioRow>()).ToList();
        var rolesRows = (await multi.ReadAsync<(int PersonaId, string RolNombre)>()).ToList();
        var rolesByPersona = rolesRows
            .GroupBy(x => x.PersonaId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.RolNombre).ToList());

        return personas.Select(p => new OperarioListItemDto(
            p.PersonaId,
            p.CodigoEmpleado,
            p.Nombres,
            p.Apellidos,
            p.Documento,
            p.Telefono,
            p.Username,
            p.Activo,
            rolesByPersona.GetValueOrDefault(p.PersonaId, Array.Empty<string>()))).ToList();
    }

    public async Task<int> CrearAsync(CrearOperarioRequest request, string passwordHash, CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        const string insertPersonaSql = """
            INSERT INTO dbo.Personas (CodigoEmpleado, Nombres, Apellidos, Documento, Telefono, Activo)
            VALUES (@CodigoEmpleado, @Nombres, @Apellidos, @Documento, @Telefono, 1);
            SELECT CAST(SCOPE_IDENTITY() AS INT);
            """;

        var personaId = await conn.ExecuteScalarAsync<int>(new CommandDefinition(insertPersonaSql, new
        {
            CodigoEmpleado = request.CodigoEmpleado.Trim(),
            Nombres = request.Nombres.Trim(),
            Apellidos = request.Apellidos.Trim(),
            Documento = request.Documento?.Trim(),
            Telefono = request.Telefono?.Trim()
        }, transaction: tx, cancellationToken: ct));

        const string insertUsuarioSql = """
            INSERT INTO dbo.Usuarios (PersonaId, Username, PasswordHash, Activo)
            VALUES (@PersonaId, @Username, @PasswordHash, 1);
            """;

        await conn.ExecuteAsync(new CommandDefinition(insertUsuarioSql, new
        {
            PersonaId = personaId,
            Username = request.Username.Trim(),
            PasswordHash = passwordHash
        }, transaction: tx, cancellationToken: ct));

        await ReemplazarRolesAsync(conn, tx, personaId, request.Roles, ct);

        await tx.CommitAsync(ct);
        return personaId;
    }

    public async Task<bool> ActualizarAsync(
        int personaId,
        ActualizarOperarioRequest request,
        string? nuevoPasswordHash,
        CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        const string updateSql = """
            UPDATE dbo.Personas
            SET Nombres = @Nombres,
                Apellidos = @Apellidos,
                Documento = @Documento,
                Telefono = @Telefono,
                Activo = @Activo
            WHERE PersonaId = @PersonaId;

            UPDATE dbo.Usuarios
            SET Activo = @Activo,
                PasswordHash = COALESCE(@NuevoPasswordHash, PasswordHash)
            WHERE PersonaId = @PersonaId;
            """;

        var affected = await conn.ExecuteAsync(new CommandDefinition(updateSql, new
        {
            PersonaId = personaId,
            Nombres = request.Nombres.Trim(),
            Apellidos = request.Apellidos.Trim(),
            Documento = request.Documento?.Trim(),
            Telefono = request.Telefono?.Trim(),
            request.Activo,
            NuevoPasswordHash = nuevoPasswordHash
        }, transaction: tx, cancellationToken: ct));

        if (affected == 0)
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        await ReemplazarRolesAsync(conn, tx, personaId, request.Roles, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> CambiarEstadoAsync(int personaId, bool activo, CancellationToken ct)
    {
        const string sql = """
            UPDATE dbo.Personas SET Activo = @Activo WHERE PersonaId = @PersonaId;
            UPDATE dbo.Usuarios SET Activo = @Activo WHERE PersonaId = @PersonaId;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var affected = await conn.ExecuteAsync(new CommandDefinition(sql, new { PersonaId = personaId, Activo = activo }, cancellationToken: ct));
        return affected > 0;
    }

    public async Task<IReadOnlyList<string>> ObtenerRolesPersonaAsync(int personaId, CancellationToken ct)
    {
        const string sql = """
            SELECT r.Nombre
            FROM dbo.PersonaRoles pr
            INNER JOIN dbo.Roles r ON r.RolId = pr.RolId
            WHERE pr.PersonaId = @PersonaId AND r.Activo = 1;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var roles = await conn.QueryAsync<string>(new CommandDefinition(sql, new { PersonaId = personaId }, cancellationToken: ct));
        return roles.ToList();
    }

    private static async Task ReemplazarRolesAsync(
        SqlConnection conn,
        System.Data.Common.DbTransaction tx,
        int personaId,
        IReadOnlyList<string> roles,
        CancellationToken ct)
    {
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM dbo.PersonaRoles WHERE PersonaId = @PersonaId;",
            new { PersonaId = personaId },
            transaction: tx,
            cancellationToken: ct));

        if (roles.Count == 0)
        {
            return;
        }

        const string insertRoleSql = """
            INSERT INTO dbo.PersonaRoles (PersonaId, RolId)
            SELECT @PersonaId, r.RolId
            FROM dbo.Roles r
            WHERE r.Nombre IN @Roles AND r.Activo = 1;
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            insertRoleSql,
            new { PersonaId = personaId, Roles = roles.Distinct(StringComparer.OrdinalIgnoreCase).ToArray() },
            transaction: tx,
            cancellationToken: ct));
    }

    private sealed class OperarioRow
    {
        public int PersonaId { get; set; }
        public string CodigoEmpleado { get; set; } = string.Empty;
        public string Nombres { get; set; } = string.Empty;
        public string Apellidos { get; set; } = string.Empty;
        public string? Documento { get; set; }
        public string? Telefono { get; set; }
        public string Username { get; set; } = string.Empty;
        public bool Activo { get; set; }
    }
}
