using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using SystemCorteReconex.Domain.Entities;
using SystemCorteReconex.Domain.Enums;
using SystemCorteReconex.Domain.Interfaces;
using SystemCorteReconex.Domain.ValueObjects;

namespace SystemCorteReconex.Infrastructure.Persistence;

public sealed class SqlServerOrdenesRepository : IRepositorioOrdenes
{
    private readonly string _connectionString;

    public SqlServerOrdenesRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("No se encontró ConnectionStrings:DefaultConnection.");
    }

    public async Task<ResumenUpsertOrdenes> UpsertLoteOrdenesAsync(
        IReadOnlyCollection<Orden> ordenes,
        CancellationToken ct)
    {
        if (ordenes.Count == 0)
        {
            return new ResumenUpsertOrdenes(0, 0, 0);
        }

        // Evitar duplicados en el mismo lote antes de SqlBulkCopy/MERGE
        var unicas = ordenes
            .GroupBy(o => (o.TipoOrden, o.CodigoSocio, o.Periodo, o.NumeroOrdenWs))
            .Select(g => g.Last())
            .ToList();

        var totalInsertados = 0;
        var totalActualizados = 0;
        const int chunkSize = 2_500;

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);

        foreach (var chunk in unicas.Chunk(chunkSize))
        {
            await using var tx = await conn.BeginTransactionAsync(ct);

            const string createTempSql = """
                CREATE TABLE #StagingOrdenes
                (
                    TipoOrden         TINYINT        NOT NULL,
                    NumeroOrdenWs     INT            NOT NULL,
                    CodigoSocio       INT            NOT NULL,
                    CodigoRuta        INT            NOT NULL,
                    Periodo           INT            NOT NULL,
                    Medidor           NVARCHAR(50)   NULL,
                    ClienteNombre     NVARCHAR(200)  NULL,
                    Direccion         NVARCHAR(300)  NULL,
                    DeudaReferencial  DECIMAL(18,2)  NOT NULL,
                    Latitud           FLOAT          NOT NULL,
                    Longitud          FLOAT          NOT NULL,
                    Prioridad         TINYINT        NOT NULL
                );
                """;

            await conn.ExecuteAsync(new CommandDefinition(createTempSql, transaction: tx, cancellationToken: ct));

            var table = new DataTable();
            table.Columns.Add("TipoOrden", typeof(byte));
            table.Columns.Add("NumeroOrdenWs", typeof(int));
            table.Columns.Add("CodigoSocio", typeof(int));
            table.Columns.Add("CodigoRuta", typeof(int));
            table.Columns.Add("Periodo", typeof(int));
            table.Columns.Add("Medidor", typeof(string));
            table.Columns.Add("ClienteNombre", typeof(string));
            table.Columns.Add("Direccion", typeof(string));
            table.Columns.Add("DeudaReferencial", typeof(decimal));
            table.Columns.Add("Latitud", typeof(double));
            table.Columns.Add("Longitud", typeof(double));
            table.Columns.Add("Prioridad", typeof(byte));

            foreach (var o in chunk)
            {
                table.Rows.Add(
                    (byte)o.TipoOrden,
                    o.NumeroOrdenWs,
                    o.CodigoSocio,
                    o.CodigoRuta,
                    o.Periodo,
                    (object?)o.Medidor ?? DBNull.Value,
                    (object?)o.ClienteNombre ?? DBNull.Value,
                    (object?)o.Direccion ?? DBNull.Value,
                    o.DeudaReferencial,
                    o.UbicacionOriginal.Latitud,
                    o.UbicacionOriginal.Longitud,
                    (byte)o.Prioridad);
            }

            using (var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, (SqlTransaction)tx))
            {
                bulk.DestinationTableName = "#StagingOrdenes";
                bulk.BatchSize = chunkSize;
                bulk.BulkCopyTimeout = 180;
                await bulk.WriteToServerAsync(table, ct);
            }

            const string mergeSql = """
                DECLARE @Resumen TABLE (Accion NVARCHAR(10));

                MERGE dbo.Ordenes AS target
                USING #StagingOrdenes AS src
                ON target.TipoOrden = src.TipoOrden
                   AND target.CodigoSocio = src.CodigoSocio
                   AND target.Periodo = src.Periodo
                   AND target.NumeroOrdenWs = src.NumeroOrdenWs
                WHEN MATCHED THEN
                    UPDATE SET
                        target.CodigoRuta         = src.CodigoRuta,
                        target.Medidor            = COALESCE(src.Medidor, target.Medidor),
                        target.ClienteNombre      = COALESCE(src.ClienteNombre, target.ClienteNombre),
                        target.Direccion          = COALESCE(src.Direccion, target.Direccion),
                        target.DeudaReferencial   = src.DeudaReferencial,
                        target.Prioridad          = src.Prioridad,
                        target.FechaActualizacion = SYSUTCDATETIME()
                WHEN NOT MATCHED BY TARGET THEN
                    INSERT (
                        TipoOrden, NumeroOrdenWs, CodigoSocio, CodigoRuta, Periodo,
                        Medidor, ClienteNombre, Direccion, DeudaReferencial,
                        UbicacionOriginal, Estado, Prioridad
                    )
                    VALUES (
                        src.TipoOrden, src.NumeroOrdenWs, src.CodigoSocio, src.CodigoRuta, src.Periodo,
                        src.Medidor, src.ClienteNombre, src.Direccion, src.DeudaReferencial,
                        geography::Point(src.Latitud, src.Longitud, 4326), 1, src.Prioridad
                    )
                OUTPUT $action INTO @Resumen;

                SELECT
                    SUM(CASE WHEN Accion = 'INSERT' THEN 1 ELSE 0 END) AS Insertados,
                    SUM(CASE WHEN Accion = 'UPDATE' THEN 1 ELSE 0 END) AS Actualizados
                FROM @Resumen;

                DROP TABLE #StagingOrdenes;
                """;

            var result = await conn.QuerySingleAsync<(int? Insertados, int? Actualizados)>(
                new CommandDefinition(mergeSql, transaction: tx, commandTimeout: 300, cancellationToken: ct));

            await tx.CommitAsync(ct);

            totalInsertados += result.Insertados ?? 0;
            totalActualizados += result.Actualizados ?? 0;
        }

        return new ResumenUpsertOrdenes(
            ordenes.Count,
            totalInsertados,
            totalActualizados);
    }

    public async Task<IReadOnlyList<(long OrdenId, Coordenada Origen)>> ObtenerPendientesDeSnapAsync(
        int maxRegistros,
        CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (@MaxRegistros)
                OrdenId,
                UbicacionOriginal.Lat AS Latitud,
                UbicacionOriginal.Long AS Longitud
            FROM dbo.Ordenes
            WHERE UbicacionSnapped IS NULL
            ORDER BY Prioridad ASC, OrdenId ASC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<(long OrdenId, double Latitud, double Longitud)>(
            new CommandDefinition(sql, new { MaxRegistros = maxRegistros }, cancellationToken: ct));

        return rows.Select(r => (r.OrdenId, new Coordenada(r.Latitud, r.Longitud))).ToList();
    }

    public async Task ActualizarUbicacionesSnappedAsync(
        IReadOnlyCollection<(long OrdenId, Coordenada Snapped)> actualizados,
        CancellationToken ct)
    {
        if (actualizados.Count == 0)
        {
            return;
        }

        const int chunkSize = 2_500;
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);

        foreach (var chunk in actualizados.Chunk(chunkSize))
        {
            await using var tx = await conn.BeginTransactionAsync(ct);

            await conn.ExecuteAsync(new CommandDefinition(
                "CREATE TABLE #SnapBatch (OrdenId BIGINT NOT NULL PRIMARY KEY, Latitud FLOAT NOT NULL, Longitud FLOAT NOT NULL);",
                transaction: tx,
                cancellationToken: ct));

            var table = new DataTable();
            table.Columns.Add("OrdenId", typeof(long));
            table.Columns.Add("Latitud", typeof(double));
            table.Columns.Add("Longitud", typeof(double));

            foreach (var (ordenId, coord) in chunk)
            {
                table.Rows.Add(ordenId, coord.Latitud, coord.Longitud);
            }

            using (var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, (SqlTransaction)tx))
            {
                bulk.DestinationTableName = "#SnapBatch";
                bulk.BatchSize = chunkSize;
                bulk.BulkCopyTimeout = 180;
                await bulk.WriteToServerAsync(table, ct);
            }

            const string updateSql = """
                UPDATE o
                SET o.UbicacionSnapped = geography::Point(s.Latitud, s.Longitud, 4326),
                    o.FechaActualizacion = SYSUTCDATETIME()
                FROM dbo.Ordenes o
                INNER JOIN #SnapBatch s ON o.OrdenId = s.OrdenId;

                DROP TABLE #SnapBatch;
                """;

            await conn.ExecuteAsync(new CommandDefinition(updateSql, transaction: tx, commandTimeout: 300, cancellationToken: ct));
            await tx.CommitAsync(ct);
        }
    }

    public async Task<Orden?> ObtenerPorIdAsync(long ordenId, CancellationToken ct)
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
                UbicacionOriginal.Lat AS Latitud,
                UbicacionOriginal.Long AS Longitud,
                ZonaId,
                PersonaAsignadaId,
                Estado,
                Prioridad,
                OrdenRutaSecuencia,
                LecturaEjecucion,
                ObservacionEjecucion,
                FotoRuta,
                FechaEjecucion,
                ValidadoOffline,
                FechaIngesta,
                FechaActualizacion
            FROM dbo.Ordenes
            WHERE OrdenId = @OrdenId;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var row = await conn.QuerySingleOrDefaultAsync<OrdenRow>(
            new CommandDefinition(sql, new { OrdenId = ordenId }, cancellationToken: ct));

        if (row is null)
        {
            return null;
        }

        return new Orden
        {
            OrdenId = row.OrdenId,
            TipoOrden = (TipoOrden)row.TipoOrden,
            NumeroOrdenWs = row.NumeroOrdenWs,
            CodigoSocio = row.CodigoSocio,
            CodigoRuta = row.CodigoRuta,
            Periodo = row.Periodo,
            Medidor = row.Medidor,
            ClienteNombre = row.ClienteNombre,
            Direccion = row.Direccion,
            DeudaReferencial = row.DeudaReferencial,
            UbicacionOriginal = new Coordenada(row.Latitud, row.Longitud),
            ZonaId = row.ZonaId,
            PersonaAsignadaId = row.PersonaAsignadaId,
            Estado = (EstadoOrden)row.Estado,
            Prioridad = (PrioridadOrden)row.Prioridad,
            OrdenRutaSecuencia = row.OrdenRutaSecuencia,
            LecturaEjecucion = row.LecturaEjecucion,
            ObservacionEjecucion = row.ObservacionEjecucion,
            FotoRuta = row.FotoRuta,
            FechaEjecucion = row.FechaEjecucion,
            ValidadoOffline = row.ValidadoOffline,
            FechaIngesta = row.FechaIngesta,
            FechaActualizacion = row.FechaActualizacion
        };
    }

    public async Task MarcarCanceladoPorPagoAsync(long ordenId, CancellationToken ct)
    {
        const string sql = """
            UPDATE dbo.Ordenes
            SET Estado = @EstadoCancelado,
                FechaActualizacion = SYSUTCDATETIME()
            WHERE OrdenId = @OrdenId
              AND Estado <> @EstadoEjecutada;
            """;

        await using var conn = new SqlConnection(_connectionString);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                OrdenId = ordenId,
                EstadoCancelado = (byte)EstadoOrden.CanceladoPorPago,
                EstadoEjecutada = (byte)EstadoOrden.Ejecutada
            },
            cancellationToken: ct));
    }

    public async Task RegistrarAuditoriaQrAsync(AuditoriaQr auditoria, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO dbo.AuditoriaQR (
                OrdenId, CodigoSocio, TipoValidacion, WebMethodInvocado,
                PagoDetectado, ValidadoOffline, DetalleRespuesta,
                LatitudOperario, LongitudOperario, PersonaId, FechaConsulta
            )
            VALUES (
                @OrdenId, @CodigoSocio, @TipoValidacion, @WebMethodInvocado,
                @PagoDetectado, @ValidadoOffline, @DetalleRespuesta,
                @LatitudOperario, @LongitudOperario, @PersonaId, @FechaConsulta
            );
            """;

        await using var conn = new SqlConnection(_connectionString);
        await conn.ExecuteAsync(new CommandDefinition(sql, new
        {
            auditoria.OrdenId,
            auditoria.CodigoSocio,
            TipoValidacion = (byte)auditoria.TipoValidacion,
            auditoria.WebMethodInvocado,
            auditoria.PagoDetectado,
            auditoria.ValidadoOffline,
            auditoria.DetalleRespuesta,
            LatitudOperario = auditoria.UbicacionOperario?.Latitud,
            LongitudOperario = auditoria.UbicacionOperario?.Longitud,
            auditoria.PersonaId,
            auditoria.FechaConsulta
        }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<OrdenParaValidacionDelta>> ObtenerOrdenesActivasParaDeltaAsync(
        TipoOrden tipoOrden,
        int maxRegistros,
        CancellationToken ct)
    {
        const string sql = """
            SELECT TOP (@MaxRegistros)
                OrdenId,
                CodigoSocio,
                NumeroOrdenWs,
                Estado
            FROM dbo.Ordenes
            WHERE TipoOrden = @TipoOrden
              AND Estado IN (1, 2, 3)
            ORDER BY FechaActualizacion ASC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<(long OrdenId, int CodigoSocio, int NumeroOrdenWs, byte Estado)>(
            new CommandDefinition(sql, new { TipoOrden = (byte)tipoOrden, MaxRegistros = maxRegistros }, cancellationToken: ct));

        return rows.Select(r => new OrdenParaValidacionDelta(
            r.OrdenId,
            r.CodigoSocio,
            r.NumeroOrdenWs,
            (EstadoOrden)r.Estado)).ToList();
    }

    public async Task<IReadOnlyList<OrdenDeltaItem>> ObtenerDeltaSyncAsync(
        DateTime desdeUtc,
        int? personaId,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                OrdenId,
                TipoOrden,
                NumeroOrdenWs,
                CodigoSocio,
                Estado,
                Prioridad,
                COALESCE(UbicacionSnapped.Lat, UbicacionOriginal.Lat) AS Latitud,
                COALESCE(UbicacionSnapped.Long, UbicacionOriginal.Long) AS Longitud,
                ClienteNombre,
                Direccion,
                Medidor,
                FechaActualizacion
            FROM dbo.Ordenes
            WHERE FechaActualizacion >= @DesdeUtc
              AND (@PersonaId IS NULL OR PersonaAsignadaId = @PersonaId)
            ORDER BY Prioridad ASC, FechaActualizacion ASC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<OrdenDeltaRow>(
            new CommandDefinition(sql, new { DesdeUtc = desdeUtc, PersonaId = personaId }, cancellationToken: ct));

        return rows.Select(r => new OrdenDeltaItem(
            r.OrdenId,
            (TipoOrden)r.TipoOrden,
            r.NumeroOrdenWs,
            r.CodigoSocio,
            (EstadoOrden)r.Estado,
            (PrioridadOrden)r.Prioridad,
            r.Latitud,
            r.Longitud,
            r.ClienteNombre,
            r.Direccion,
            r.Medidor,
            r.FechaActualizacion)).ToList();
    }

    public async Task<IReadOnlyList<OrdenAsignadaMovilItem>> ObtenerOrdenesAsignadasMovilAsync(
        int personaId,
        bool permiteCortes,
        bool permiteReconexiones,
        CancellationToken ct)
    {
        if (!permiteCortes && !permiteReconexiones)
        {
            return Array.Empty<OrdenAsignadaMovilItem>();
        }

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
                Estado,
                Prioridad,
                OrdenRutaSecuencia,
                FechaActualizacion AS FechaActualizacionUtc
            FROM dbo.Ordenes
            WHERE PersonaAsignadaId = @PersonaId
              AND Estado IN (1, 2, 3)
              AND ((@PermiteCortes = 1 AND TipoOrden = 1) OR (@PermiteReconexiones = 1 AND TipoOrden = 2))
            ORDER BY Prioridad ASC, COALESCE(OrdenRutaSecuencia, 2147483647) ASC, OrdenId ASC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<OrdenMovilRow>(new CommandDefinition(
            sql,
            new { PersonaId = personaId, PermiteCortes = permiteCortes, PermiteReconexiones = permiteReconexiones },
            cancellationToken: ct));

        return rows.Select(r => new OrdenAsignadaMovilItem(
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
            r.Latitud,
            r.Longitud,
            r.ZonaId,
            (EstadoOrden)r.Estado,
            (PrioridadOrden)r.Prioridad,
            r.OrdenRutaSecuencia,
            r.FechaActualizacionUtc)).ToList();
    }

    public async Task<bool> RegistrarEjecucionAsync(
        long ordenId,
        int lectura,
        string? observacion,
        string? fotoRuta,
        Coordenada ubicacion,
        bool validadoOffline,
        DateTime fechaEjecucionUtc,
        CancellationToken ct)
    {
        const string sql = """
            UPDATE dbo.Ordenes
            SET Estado               = @EstadoEjecutada,
                LecturaEjecucion     = @Lectura,
                ObservacionEjecucion = @Observacion,
                FotoRuta             = @FotoRuta,
                LatitudEjecucion     = @Latitud,
                LongitudEjecucion    = @Longitud,
                ValidadoOffline      = @ValidadoOffline,
                FechaEjecucion       = @FechaEjecucionUtc,
                FechaActualizacion   = SYSUTCDATETIME()
            WHERE OrdenId = @OrdenId
              AND Estado <> @EstadoCancelado;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var affected = await conn.ExecuteAsync(new CommandDefinition(sql, new
        {
            OrdenId = ordenId,
            EstadoEjecutada = (byte)EstadoOrden.Ejecutada,
            EstadoCancelado = (byte)EstadoOrden.CanceladoPorPago,
            Lectura = lectura,
            Observacion = observacion,
            FotoRuta = fotoRuta,
            Latitud = ubicacion.Latitud,
            Longitud = ubicacion.Longitud,
            ValidadoOffline = validadoOffline,
            FechaEjecucionUtc = fechaEjecucionUtc
        }, cancellationToken: ct));

        return affected > 0;
    }

    public async Task<Orden> InsertarReconexionEnVivoAsync(Orden orden, CancellationToken ct)
    {
        const string sql = """
            INSERT INTO dbo.Ordenes (
                TipoOrden, NumeroOrdenWs, CodigoSocio, CodigoRuta, Periodo,
                Medidor, ClienteNombre, Direccion, DeudaReferencial,
                UbicacionOriginal, UbicacionSnapped, ZonaId, PersonaAsignadaId,
                Estado, Prioridad, FechaIngesta, FechaActualizacion
            )
            OUTPUT INSERTED.OrdenId
            VALUES (
                @TipoOrden, @NumeroOrdenWs, @CodigoSocio, @CodigoRuta, @Periodo,
                @Medidor, @ClienteNombre, @Direccion, @DeudaReferencial,
                geography::Point(@Latitud, @Longitud, 4326),
                geography::Point(@Latitud, @Longitud, 4326),
                @ZonaId, @PersonaAsignadaId,
                @Estado, @Prioridad, SYSUTCDATETIME(), SYSUTCDATETIME()
            );
            """;

        await using var conn = new SqlConnection(_connectionString);
        var newId = await conn.ExecuteScalarAsync<long>(new CommandDefinition(sql, new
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
            Latitud = orden.UbicacionOriginal.Latitud,
            Longitud = orden.UbicacionOriginal.Longitud,
            orden.ZonaId,
            orden.PersonaAsignadaId,
            Estado = (byte)orden.Estado,
            Prioridad = (byte)orden.Prioridad
        }, cancellationToken: ct));

        orden.OrdenId = newId;
        orden.UbicacionSnapped = orden.UbicacionOriginal;
        return orden;
    }

    public async Task<IReadOnlyList<Orden>> ObtenerReconexionesActivasPorZonaAsync(int zonaId, CancellationToken ct)
    {
        const string sql = """
            SELECT
                OrdenId, TipoOrden, NumeroOrdenWs, CodigoSocio, CodigoRuta, Periodo,
                Medidor, ClienteNombre, Direccion, DeudaReferencial,
                COALESCE(UbicacionSnapped.Lat, UbicacionOriginal.Lat) AS Latitud,
                COALESCE(UbicacionSnapped.Long, UbicacionOriginal.Long) AS Longitud,
                ZonaId, PersonaAsignadaId, Estado, Prioridad, OrdenRutaSecuencia,
                LecturaEjecucion, ObservacionEjecucion, FotoRuta, FechaEjecucion,
                ValidadoOffline, FechaIngesta, FechaActualizacion
            FROM dbo.Ordenes
            WHERE ZonaId = @ZonaId
              AND TipoOrden = @TipoReconexion
              AND Estado IN (1, 2, 3)
            ORDER BY Prioridad ASC, FechaActualizacion DESC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<OrdenRow>(new CommandDefinition(
            sql,
            new { ZonaId = zonaId, TipoReconexion = (byte)TipoOrden.Reconexion },
            cancellationToken: ct));

        return rows.Select(MapOrdenRow).ToList();
    }

    public async Task<IReadOnlyList<Orden>> ObtenerReconexionesRecientesAsync(DateTime desdeUtc, CancellationToken ct)
    {
        const string sql = """
            SELECT
                OrdenId, TipoOrden, NumeroOrdenWs, CodigoSocio, CodigoRuta, Periodo,
                Medidor, ClienteNombre, Direccion, DeudaReferencial,
                COALESCE(UbicacionSnapped.Lat, UbicacionOriginal.Lat) AS Latitud,
                COALESCE(UbicacionSnapped.Long, UbicacionOriginal.Long) AS Longitud,
                ZonaId, PersonaAsignadaId, Estado, Prioridad, OrdenRutaSecuencia,
                LecturaEjecucion, ObservacionEjecucion, FotoRuta, FechaEjecucion,
                ValidadoOffline, FechaIngesta, FechaActualizacion
            FROM dbo.Ordenes
            WHERE TipoOrden = @TipoReconexion
              AND Estado IN (1, 2, 3)
              AND FechaActualizacion >= @DesdeUtc
            ORDER BY Prioridad ASC, FechaActualizacion DESC;
            """;

        await using var conn = new SqlConnection(_connectionString);
        var rows = await conn.QueryAsync<OrdenRow>(new CommandDefinition(
            sql,
            new { TipoReconexion = (byte)TipoOrden.Reconexion, DesdeUtc = desdeUtc },
            cancellationToken: ct));

        return rows.Select(MapOrdenRow).ToList();
    }

    private static Orden MapOrdenRow(OrdenRow row) => new()
    {
        OrdenId = row.OrdenId,
        TipoOrden = (TipoOrden)row.TipoOrden,
        NumeroOrdenWs = row.NumeroOrdenWs,
        CodigoSocio = row.CodigoSocio,
        CodigoRuta = row.CodigoRuta,
        Periodo = row.Periodo,
        Medidor = row.Medidor,
        ClienteNombre = row.ClienteNombre,
        Direccion = row.Direccion,
        DeudaReferencial = row.DeudaReferencial,
        UbicacionOriginal = new Coordenada(row.Latitud, row.Longitud),
        ZonaId = row.ZonaId,
        PersonaAsignadaId = row.PersonaAsignadaId,
        Estado = (EstadoOrden)row.Estado,
        Prioridad = (PrioridadOrden)row.Prioridad,
        OrdenRutaSecuencia = row.OrdenRutaSecuencia,
        LecturaEjecucion = row.LecturaEjecucion,
        ObservacionEjecucion = row.ObservacionEjecucion,
        FotoRuta = row.FotoRuta,
        FechaEjecucion = row.FechaEjecucion,
        ValidadoOffline = row.ValidadoOffline,
        FechaIngesta = row.FechaIngesta,
        FechaActualizacion = row.FechaActualizacion
    };

    private sealed class OrdenRow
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
        public int? LecturaEjecucion { get; set; }
        public string? ObservacionEjecucion { get; set; }
        public string? FotoRuta { get; set; }
        public DateTime? FechaEjecucion { get; set; }
        public bool ValidadoOffline { get; set; }
        public DateTime FechaIngesta { get; set; }
        public DateTime FechaActualizacion { get; set; }
    }

    private sealed class OrdenDeltaRow
    {
        public long OrdenId { get; set; }
        public byte TipoOrden { get; set; }
        public int NumeroOrdenWs { get; set; }
        public int CodigoSocio { get; set; }
        public byte Estado { get; set; }
        public byte Prioridad { get; set; }
        public double Latitud { get; set; }
        public double Longitud { get; set; }
        public string? ClienteNombre { get; set; }
        public string? Direccion { get; set; }
        public string? Medidor { get; set; }
        public DateTime FechaActualizacion { get; set; }
    }

    private sealed class OrdenMovilRow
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
        public byte Estado { get; set; }
        public byte Prioridad { get; set; }
        public int? OrdenRutaSecuencia { get; set; }
        public DateTime FechaActualizacionUtc { get; set; }
    }
}
