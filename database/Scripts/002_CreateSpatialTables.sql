-- 002_CreateSpatialTables.sql
-- Tablas geoespaciales (GEOGRAPHY SRID 4326) y auditoría Just-In-Time de pagos QR

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.Zonas', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Zonas
    (
        ZonaId              INT            IDENTITY(1,1) NOT NULL CONSTRAINT PK_Zonas PRIMARY KEY,
        CodigoRutaWs        INT            NULL,
        Nombre              NVARCHAR(120)  NOT NULL,
        Descripcion         NVARCHAR(300)  NULL,
        Poligono            GEOGRAPHY      NOT NULL,
        GeoJson             NVARCHAR(MAX)  NULL,
        PersonaAsignadaId   INT            NULL,
        Activa              BIT            NOT NULL CONSTRAINT DF_Zonas_Activa DEFAULT (1),
        FechaActualizacion  DATETIME2(3)   NOT NULL CONSTRAINT DF_Zonas_FechaActualizacion DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_Zonas_Personas FOREIGN KEY (PersonaAsignadaId) REFERENCES dbo.Personas(PersonaId)
    );
END
GO

IF OBJECT_ID(N'dbo.Ordenes', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Ordenes
    (
        OrdenId             BIGINT         IDENTITY(1,1) NOT NULL CONSTRAINT PK_Ordenes PRIMARY KEY,
        TipoOrden           TINYINT        NOT NULL, -- 1 = Corte, 2 = Reconexion
        NumeroOrdenWs       INT            NOT NULL, -- liNcoc / liOrde del WS SOAP
        CodigoSocio         INT            NOT NULL, -- liNcnt
        CodigoRuta          INT            NOT NULL, -- liNrut
        Periodo             INT            NOT NULL, -- liCper
        Medidor             NVARCHAR(50)   NULL,
        ClienteNombre       NVARCHAR(200)  NULL,
        Direccion           NVARCHAR(300)  NULL,
        DeudaReferencial    DECIMAL(18,2)  NOT NULL CONSTRAINT DF_Ordenes_DeudaReferencial DEFAULT (0),
        UbicacionOriginal   GEOGRAPHY      NOT NULL, -- SRID 4326 desde W2Corte_ReporteParaCortesSIG / W4Recox_*
        UbicacionSnapped    GEOGRAPHY      NULL,     -- SRID 4326 depurada por Itinero snap-to-road
        ZonaId              INT            NULL,
        PersonaAsignadaId   INT            NULL,
        Estado              TINYINT        NOT NULL CONSTRAINT DF_Ordenes_Estado DEFAULT (1), -- 1=Pendiente,2=Asignada,3=EnRuta,4=Ejecutada,5=CanceladoPorPago,6=Observada
        Prioridad           TINYINT        NOT NULL CONSTRAINT DF_Ordenes_Prioridad DEFAULT (2), -- 1=Alta(Reconexiones), 2=Normal(Cortes)
        OrdenRutaSecuencia  INT            NULL,
        LecturaEjecucion    INT            NULL,
        ObservacionEjecucion NVARCHAR(500) NULL,
        FotoRuta            NVARCHAR(500)  NULL,
        FechaEjecucion      DATETIME2(3)   NULL,
        LatitudEjecucion    DECIMAL(9,6)   NULL,
        LongitudEjecucion   DECIMAL(9,6)   NULL,
        ValidadoOffline     BIT            NOT NULL CONSTRAINT DF_Ordenes_ValidadoOffline DEFAULT (0),
        FechaIngesta        DATETIME2(3)   NOT NULL CONSTRAINT DF_Ordenes_FechaIngesta DEFAULT (SYSUTCDATETIME()),
        FechaActualizacion  DATETIME2(3)   NOT NULL CONSTRAINT DF_Ordenes_FechaActualizacion DEFAULT (SYSUTCDATETIME()),
        RowVersion          ROWVERSION     NOT NULL,
        CONSTRAINT UQ_Ordenes_IdentidadWs UNIQUE (TipoOrden, CodigoSocio, Periodo, NumeroOrdenWs),
        CONSTRAINT FK_Ordenes_Zonas FOREIGN KEY (ZonaId) REFERENCES dbo.Zonas(ZonaId),
        CONSTRAINT FK_Ordenes_Personas FOREIGN KEY (PersonaAsignadaId) REFERENCES dbo.Personas(PersonaId)
    );
END
GO

IF OBJECT_ID(N'dbo.AuditoriaQR', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuditoriaQR
    (
        AuditoriaId       BIGINT         IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditoriaQR PRIMARY KEY,
        OrdenId           BIGINT         NOT NULL,
        CodigoSocio       INT            NOT NULL,
        TipoValidacion    TINYINT        NOT NULL, -- 1=JustInTime, 2=DeltaSyncBackground, 3=OfflineFallback
        WebMethodInvocado NVARCHAR(100)  NOT NULL,
        PagoDetectado     BIT            NOT NULL,
        ValidadoOffline   BIT            NOT NULL CONSTRAINT DF_AuditoriaQR_ValidadoOffline DEFAULT (0),
        DetalleRespuesta  NVARCHAR(MAX)  NULL,
        LatitudOperario   DECIMAL(9,6)   NULL,
        LongitudOperario  DECIMAL(9,6)   NULL,
        PersonaId         INT            NULL,
        FechaConsulta     DATETIME2(3)   NOT NULL CONSTRAINT DF_AuditoriaQR_FechaConsulta DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_AuditoriaQR_Ordenes FOREIGN KEY (OrdenId) REFERENCES dbo.Ordenes(OrdenId),
        CONSTRAINT FK_AuditoriaQR_Personas FOREIGN KEY (PersonaId) REFERENCES dbo.Personas(PersonaId)
    );
END
GO
