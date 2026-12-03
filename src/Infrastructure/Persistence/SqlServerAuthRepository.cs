using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Interfaces;

namespace SystemCorteReconex.Infrastructure.Persistence;

public sealed class SqlServerAuthRepository : IRepositorioAuth
{
    private readonly string _connectionString;

    public SqlServerAuthRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:DefaultConnection.");
    }

    public async Task<UsuarioAuth?> ObtenerUsuarioPorUsernameAsync(string username, CancellationToken ct)
    {
        const string sql = """
            SELECT
                u.UsuarioId,
                u.PersonaId,
                u.Username,
                u.PasswordHash,
                CONCAT(p.Nombres, ' ', p.Apellidos) AS NombreCompleto,
                CAST(CASE WHEN u.Activo = 1 AND p.Activo = 1 THEN 1 ELSE 0 END AS BIT) AS Activo
            FROM dbo.Usuarios u
            INNER JOIN dbo.Personas p ON p.PersonaId = u.PersonaId
            WHERE u.Username = @Username;

            SELECT r.Nombre
            FROM dbo.Usuarios u
            INNER JOIN dbo.PersonaRoles pr ON pr.PersonaId = u.PersonaId
            INNER JOIN dbo.Roles r ON r.RolId = pr.RolId
            WHERE u.Username = @Username
              AND r.Activo = 1;
            """;

        await using var conn = new SqlConnection(_connectionString);
        using var multi = await conn.QueryMultipleAsync(
            new CommandDefinition(sql, new { Username = username }, cancellationToken: ct));

        var user = await multi.ReadSingleOrDefaultAsync<UsuarioAuth>();
        if (user is null)
        {
            return null;
        }

        var roles = (await multi.ReadAsync<string>()).ToList();
        user.Roles = roles;
        return user;
    }

    public async Task ActualizarRefreshTokenAsync(
        int usuarioId,
        string refreshToken,
        DateTime expiracionUtc,
        CancellationToken ct)
    {
        const string sql = """
            UPDATE dbo.Usuarios
            SET RefreshToken = @RefreshToken,
                RefreshTokenExp = @ExpiracionUtc,
                UltimoAcceso = SYSUTCDATETIME()
            WHERE UsuarioId = @UsuarioId;
            """;

        await using var conn = new SqlConnection(_connectionString);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new { UsuarioId = usuarioId, RefreshToken = refreshToken, ExpiracionUtc = expiracionUtc },
            cancellationToken: ct));
    }

    public async Task ActualizarDeviceTokenPushAsync(int personaId, string deviceToken, CancellationToken ct)
    {
        const string sql = """
            UPDATE dbo.Usuarios
            SET DeviceTokenPush = @DeviceToken
            WHERE PersonaId = @PersonaId;
            """;

        await using var conn = new SqlConnection(_connectionString);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new { PersonaId = personaId, DeviceToken = deviceToken },
            cancellationToken: ct));
    }
}
