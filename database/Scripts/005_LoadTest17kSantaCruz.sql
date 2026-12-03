-- 005_LoadTest17kSantaCruz.sql
-- Generador de Carga y Prueba de Estrés (~17,000 puntos reales en Santa Cruz de la Sierra, Bolivia)
-- Verifica tiempos de respuesta en milisegundos con GEOGRAPHY (SRID 4326) y SPATIAL INDEX.

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DECLARE @PeriodoEstres INT = 999999;

-- Limpieza preventiva idempotente de ejecuciones previas de prueba
UPDATE dbo.Ordenes
SET ZonaId = NULL
WHERE ZonaId IN (SELECT ZonaId FROM dbo.Zonas WHERE Nombre = N'ZONA_ESTRES_17K_SCZ');

DELETE FROM dbo.Zonas WHERE Nombre = N'ZONA_ESTRES_17K_SCZ';
DELETE FROM dbo.AuditoriaQR WHERE OrdenId IN (SELECT OrdenId FROM dbo.Ordenes WHERE Periodo = @PeriodoEstres);
DELETE FROM dbo.Ordenes WHERE Periodo = @PeriodoEstres;

-- 1. Insertar 17,000 órdenes distribuidas sobre la mancha urbana de Santa Cruz de la Sierra
-- Centro referencia: Plaza 24 de Septiembre (-17.783327, -63.182140)
-- Dispersión urbana real: latitud [-17.845, -17.720], longitud [-63.240, -63.120]
DECLARE @T0 DATETIME2(3) = SYSUTCDATETIME();

;WITH E1(N) AS (SELECT 1 FROM (VALUES (1),(1),(1),(1),(1),(1),(1),(1),(1),(1)) a(N)),
      E2(N) AS (SELECT 1 FROM E1 a CROSS JOIN E1 b),
      E4(N) AS (SELECT 1 FROM E2 a CROSS JOIN E2 b),
      Nums AS (
          SELECT TOP (17000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
          FROM E4 a CROSS JOIN E2 b
      ),
      Coords AS (
          SELECT
              n,
              CASE WHEN n % 10 = 0 THEN CAST(2 AS TINYINT) ELSE CAST(1 AS TINYINT) END AS TipoOrden,
              9000000 + n AS NumeroOrdenWs,
              500000 + n AS CodigoSocio,
              901 + (n % 50) AS CodigoRuta,
              CAST(-17.783327 + (((((n * 37) % 1000) / 1000.0) - 0.5) * 0.11) AS FLOAT) AS Lat,
              CAST(-63.182140 + (((((n * 73) % 1000) / 1000.0) - 0.5) * 0.11) AS FLOAT) AS Lon
          FROM Nums
      )
INSERT INTO dbo.Ordenes (
    TipoOrden, NumeroOrdenWs, CodigoSocio, CodigoRuta, Periodo,
    Medidor, ClienteNombre, Direccion, DeudaReferencial,
    UbicacionOriginal, UbicacionSnapped,
    Estado, Prioridad, FechaIngesta, FechaActualizacion
)
SELECT
    TipoOrden,
    NumeroOrdenWs,
    CodigoSocio,
    CodigoRuta,
    @PeriodoEstres,
    CONCAT(N'MED-SCZ-', n),
    CONCAT(N'Socio Prueba SCZ #', n),
    CONCAT(N'Anillo ', 1 + (n % 4), N' Radial ', 1 + (n % 27), N' #', (n % 450) + 1),
    CAST(85.50 + (n % 500) AS DECIMAL(18,2)),
    geography::Point(Lat, Lon, 4326),
    geography::Point(Lat, Lon, 4326),
    CAST(1 AS TINYINT),
    CASE WHEN TipoOrden = 2 THEN CAST(1 AS TINYINT) ELSE CAST(2 AS TINYINT) END,
    SYSUTCDATETIME(),
    SYSUTCDATETIME()
FROM Coords;

DECLARE @InsertMs INT = DATEDIFF(MILLISECOND, @T0, SYSUTCDATETIME());
PRINT CONCAT('Insertados 17,000 puntos en Santa Cruz de la Sierra en ', @InsertMs, ' ms.');

-- 2. Crear polígono espacial antihorario (Zona Norte/Centro de Santa Cruz)
DECLARE @ZonaId INT;
DECLARE @Poligono GEOGRAPHY = geography::STGeomFromText(
    'POLYGON ((-63.205 -17.805, -63.155 -17.805, -63.155 -17.755, -63.205 -17.755, -63.205 -17.805))',
    4326
);

INSERT INTO dbo.Zonas (CodigoRutaWs, Nombre, Descripcion, Poligono, Activa)
VALUES (901, N'ZONA_ESTRES_17K_SCZ', N'Cuadrante de estrés 17k puntos Santa Cruz', @Poligono, 1);

SET @ZonaId = SCOPE_IDENTITY();

-- 3. Benchmark espacial con SPATIAL INDEX: STIntersects + Asignación masiva
DECLARE @T1 DATETIME2(3) = SYSUTCDATETIME();
DECLARE @DentroPoligono INT;

SELECT @DentroPoligono = COUNT(*)
FROM dbo.Ordenes o WITH (INDEX(IX_Ordenes_UbicacionSnapped))
INNER JOIN dbo.Zonas z ON z.ZonaId = @ZonaId
WHERE o.Periodo = @PeriodoEstres
  AND o.UbicacionSnapped.STIntersects(z.Poligono) = 1;

DECLARE @IntersectsMs INT = DATEDIFF(MILLISECOND, @T1, SYSUTCDATETIME());

-- 4. Benchmark espacial: Vecinos más cercanos (STDistance <= 500m desde Plaza 24 de Septiembre)
DECLARE @T2 DATETIME2(3) = SYSUTCDATETIME();
DECLARE @Centro GEOGRAPHY = geography::Point(-17.783327, -63.182140, 4326);
DECLARE @Cercanos500m INT;

SELECT @Cercanos500m = COUNT(*)
FROM dbo.Ordenes o WITH (INDEX(IX_Ordenes_UbicacionSnapped))
WHERE o.Periodo = @PeriodoEstres
  AND o.UbicacionSnapped.STDistance(@Centro) <= 500;

DECLARE @DistanceMs INT = DATEDIFF(MILLISECOND, @T2, SYSUTCDATETIME());

SELECT
    @InsertMs AS TiempoInsercion17kMs,
    @DentroPoligono AS OrdenesDentroPoligono,
    @IntersectsMs AS TiempoSTIntersectsMs,
    @Cercanos500m AS MedidoresEnRadio500m,
    @DistanceMs AS TiempoSTDistanceMs;
GO
