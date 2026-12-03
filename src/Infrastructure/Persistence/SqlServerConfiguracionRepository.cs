using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;

namespace SystemCorteReconex.Infrastructure.Persistence;

public sealed class SqlServerConfiguracionRepository : IRepositorioConfiguracion
{
    private readonly string _connectionString;

    public SqlServerConfiguracionRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:DefaultConnection.");
    }

    public async Task<IReadOnlyList<ParametroOperacionDto>> ListarParametrosAsync(CancellationToken ct)
    {
        const string sql = """
            SELECT ParametroId, Clave, Valor, TipoDato, Descripcion, FechaActualizacion
            FROM dbo.ParametrosOperacion
            ORDER BY ParametroId;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var items = await conn.QueryAsync<ParametroOperacionDto>(new CommandDefinition(sql, cancellationToken: ct));
        return items.ToList();
    }

    public async Task<string?> ObtenerValorAsync(string clave, CancellationToken ct)
    {
        const string sql = "SELECT Valor FROM dbo.ParametrosOperacion WHERE Clave = @Clave;";
        await using var conn = new SqlConnection(_connectionString);
        return await conn.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(sql, new { Clave = clave }, cancellationToken: ct));
    }

    public async Task<int> ActualizarParametrosAsync(IReadOnlyList<ParametroUpdateItem> parametros, CancellationToken ct)
    {
        if (parametros.Count == 0)
        {
            return 0;
        }

        const string sql = """
            UPDATE dbo.ParametrosOperacion
            SET Valor = @Valor,
                FechaActualizacion = SYSUTCDATETIME()
            WHERE Clave = @Clave;
            """;

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var updated = 0;
        foreach (var item in parametros)
        {
            updated += await conn.ExecuteAsync(new CommandDefinition(
                sql,
                new { Clave = item.Clave.Trim(), Valor = item.Valor.Trim() },
                transaction: tx,
                cancellationToken: ct));
        }

        await tx.CommitAsync(ct);
        return updated;
    }
}
