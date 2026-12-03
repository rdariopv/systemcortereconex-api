using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SystemCorteReconex.Application.DTOs;
using SystemCorteReconex.Application.Interfaces;

namespace SystemCorteReconex.Infrastructure.Persistence;

public sealed class SqlServerTrackingRepository : IRepositorioTracking
{
    private readonly string _connectionString;

    public SqlServerTrackingRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:DefaultConnection.");
    }

    public async Task RegistrarUbicacionAsync(int personaId, ReporteUbicacionRequest request, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO dbo.UbicacionesOperarios (
                PersonaId, Ubicacion, VelocidadKmh, PrecisionMetros, BateriaPorcentaje
            )
            VALUES (
                @PersonaId,
                geography::Point(@Latitud, @Longitud, 4326),
                @VelocidadKmh,
                @PrecisionMetros,
                @BateriaPorcentaje
            );
            """;

        await using var conn = new SqlConnection(_connectionString);
        await conn.ExecuteAsync(new CommandDefinition(sql, new
        {
            PersonaId = personaId,
            request.Latitud,
            request.Longitud,
            request.VelocidadKmh,
            request.PrecisionMetros,
            request.BateriaPorcentaje
        }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<OperarioUbicacionEnVivoDto>> ObtenerUltimasUbicacionesAsync(CancellationToken ct)
    {
        const string sql = """
            WITH UltimaPos AS (
                SELECT
                    u.PersonaId,
                    u.Ubicacion.Lat AS Latitud,
                    u.Ubicacion.Long AS Longitud,
                    u.VelocidadKmh,
                    u.PrecisionMetros,
                    u.BateriaPorcentaje,
                    u.FechaReporteUtc,
                    ROW_NUMBER() OVER (PARTITION BY u.PersonaId ORDER BY u.FechaReporteUtc DESC, u.UbicacionId DESC) AS rn
                FROM dbo.UbicacionesOperarios u
            )
            SELECT
                p.PersonaId,
                CONCAT(p.Nombres, ' ', p.Apellidos) AS NombreCompleto,
                up.Latitud,
                up.Longitud,
                up.VelocidadKmh,
                up.PrecisionMetros,
                up.BateriaPorcentaje,
                up.FechaReporteUtc AS UltimoReporteUtc
            FROM UltimaPos up
            INNER JOIN dbo.Personas p ON p.PersonaId = up.PersonaId
            WHERE up.rn = 1 AND p.Activo = 1
            ORDER BY up.FechaReporteUtc DESC;

            SELECT pr.PersonaId, r.Nombre AS RolNombre
            FROM dbo.PersonaRoles pr
            INNER JOIN dbo.Roles r ON r.RolId = pr.RolId
            WHERE r.Activo = 1;
            """;

        await using var conn = new SqlConnection(_connectionString);
        using var multi = await conn.QueryMultipleAsync(new CommandDefinition(sql, cancellationToken: ct));

        var ubicaciones = (await multi.ReadAsync<UbicacionRow>()).ToList();
        var roles = (await multi.ReadAsync<(int PersonaId, string RolNombre)>())
            .GroupBy(x => x.PersonaId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.RolNombre).ToList());

        return ubicaciones.Select(u => new OperarioUbicacionEnVivoDto(
            u.PersonaId,
            u.NombreCompleto,
            roles.GetValueOrDefault(u.PersonaId, Array.Empty<string>()),
            u.Latitud,
            u.Longitud,
            u.VelocidadKmh,
            u.PrecisionMetros,
            u.BateriaPorcentaje,
            u.UltimoReporteUtc)).ToList();
    }

    private sealed class UbicacionRow
    {
        public int PersonaId { get; set; }
        public string NombreCompleto { get; set; } = string.Empty;
        public double Latitud { get; set; }
        public double Longitud { get; set; }
        public decimal? VelocidadKmh { get; set; }
        public decimal? PrecisionMetros { get; set; }
        public byte? BateriaPorcentaje { get; set; }
        public DateTime UltimoReporteUtc { get; set; }
    }
}
