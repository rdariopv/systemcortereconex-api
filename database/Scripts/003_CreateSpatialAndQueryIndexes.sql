-- 003_CreateSpatialAndQueryIndexes.sql
-- Índices espaciales (SPATIAL INDEX) para ~17,000+ coordenadas e índices operativos

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.spatial_indexes si
    WHERE si.name = N'IX_Zonas_Poligono'
      AND si.object_id = OBJECT_ID(N'dbo.Zonas')
)
BEGIN
    CREATE SPATIAL INDEX IX_Zonas_Poligono
        ON dbo.Zonas(Poligono)
        USING GEOGRAPHY_AUTO_GRID
        WITH (CELLS_PER_OBJECT = 16);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.spatial_indexes si
    WHERE si.name = N'IX_Ordenes_UbicacionOriginal'
      AND si.object_id = OBJECT_ID(N'dbo.Ordenes')
)
BEGIN
    CREATE SPATIAL INDEX IX_Ordenes_UbicacionOriginal
        ON dbo.Ordenes(UbicacionOriginal)
        USING GEOGRAPHY_AUTO_GRID
        WITH (CELLS_PER_OBJECT = 16);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.spatial_indexes si
    WHERE si.name = N'IX_Ordenes_UbicacionSnapped'
      AND si.object_id = OBJECT_ID(N'dbo.Ordenes')
)
BEGIN
    CREATE SPATIAL INDEX IX_Ordenes_UbicacionSnapped
        ON dbo.Ordenes(UbicacionSnapped)
        USING GEOGRAPHY_AUTO_GRID
        WITH (CELLS_PER_OBJECT = 16);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes i
    WHERE i.name = N'IX_Ordenes_Estado_Tipo_Periodo'
      AND i.object_id = OBJECT_ID(N'dbo.Ordenes')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Ordenes_Estado_Tipo_Periodo
        ON dbo.Ordenes(Estado, TipoOrden, Periodo)
        INCLUDE (CodigoSocio, CodigoRuta, NumeroOrdenWs, ZonaId, PersonaAsignadaId, Prioridad, FechaActualizacion);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes i
    WHERE i.name = N'IX_Ordenes_Persona_Estado'
      AND i.object_id = OBJECT_ID(N'dbo.Ordenes')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Ordenes_Persona_Estado
        ON dbo.Ordenes(PersonaAsignadaId, Estado)
        INCLUDE (TipoOrden, Prioridad, OrdenRutaSecuencia, CodigoSocio, FechaActualizacion);
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes i
    WHERE i.name = N'IX_AuditoriaQR_Orden_Fecha'
      AND i.object_id = OBJECT_ID(N'dbo.AuditoriaQR')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_AuditoriaQR_Orden_Fecha
        ON dbo.AuditoriaQR(OrdenId, FechaConsulta DESC);
END
GO
