-- 004_CreatePhase2TablesAndAdminSeed.sql
-- Tablas de Fase 2: Parámetros globales de operación, monitoreo GPS en vivo, rutas calculadas Itinero y usuario Admin inicial

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.ParametrosOperacion', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ParametrosOperacion
    (
        ParametroId        INT           IDENTITY(1,1) NOT NULL CONSTRAINT PK_ParametrosOperacion PRIMARY KEY,
        Clave              NVARCHAR(80)  NOT NULL,
        Valor              NVARCHAR(500) NOT NULL,
        TipoDato           NVARCHAR(30)  NOT NULL, -- int, decimal, string, bool
        Descripcion        NVARCHAR(300) NULL,
        FechaActualizacion DATETIME2(3)  NOT NULL CONSTRAINT DF_ParametrosOperacion_Fecha DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_ParametrosOperacion_Clave UNIQUE (Clave)
    );
END
GO

MERGE dbo.ParametrosOperacion AS target
USING (VALUES
    (N'PeriodoIngestaPorDefecto',   N'5229',                            N'int',    N'Periodo operativo (liCper) usado por defecto en W2Corte_ReporteParaCortesSIG'),
    (N'RutaIngestaPorDefecto',      N'0',                               N'int',    N'Ruta por defecto (liNrut) para ingesta masiva (0 = todas según WS)'),
    (N'RadioGeocercaMetros',        N'50',                              N'int',    N'Radio máximo en metros para habilitar ejecución de corte/reconexión en campo'),
    (N'RadioSnapItineroMetros',     N'150',                             N'int',    N'Radio máximo de búsqueda snap-to-road en metros para Itinero'),
    (N'IntervaloDeltaSyncSegundos', N'180',                             N'int',    N'Frecuencia de Delta Sync en segundos para bajas por pago y nuevas reconexiones'),
    (N'ValidacionPagoWebMethod',    N'PENDIENTE_WEBMETHOD_VALIDAR_PAGO',N'string', N'Marca del WebMethod SOAP para validación Just-In-Time de pagos'),
    (N'ReconexionesWebMethod',      N'PENDIENTE_WEBMETHOD_RECONEXIONES',N'string', N'Marca del WebMethod SOAP para consulta de reconexiones')
) AS src (Clave, Valor, TipoDato, Descripcion)
ON target.Clave = src.Clave
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Clave, Valor, TipoDato, Descripcion) VALUES (src.Clave, src.Valor, src.TipoDato, src.Descripcion);
GO

IF OBJECT_ID(N'dbo.UbicacionesOperarios', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.UbicacionesOperarios
    (
        UbicacionId        BIGINT        IDENTITY(1,1) NOT NULL CONSTRAINT PK_UbicacionesOperarios PRIMARY KEY,
        PersonaId          INT           NOT NULL,
        Ubicacion          GEOGRAPHY     NOT NULL, -- SRID 4326
        VelocidadKmh       DECIMAL(6,2)  NULL,
        PrecisionMetros    DECIMAL(6,2)  NULL,
        BateriaPorcentaje  TINYINT       NULL,
        FechaReporteUtc    DATETIME2(3)  NOT NULL CONSTRAINT DF_UbicacionesOperarios_Fecha DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_UbicacionesOperarios_Personas FOREIGN KEY (PersonaId) REFERENCES dbo.Personas(PersonaId)
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_UbicacionesOperarios_Persona_Fecha'
      AND object_id = OBJECT_ID(N'dbo.UbicacionesOperarios')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_UbicacionesOperarios_Persona_Fecha
        ON dbo.UbicacionesOperarios(PersonaId, FechaReporteUtc DESC);
END
GO

IF OBJECT_ID(N'dbo.RutasCalculadas', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.RutasCalculadas
    (
        RutaCalculadaId        BIGINT         IDENTITY(1,1) NOT NULL CONSTRAINT PK_RutasCalculadas PRIMARY KEY,
        ZonaId                 INT            NULL,
        PersonaId              INT            NULL,
        CantidadPuntos         INT            NOT NULL,
        DistanciaTotalMetros   FLOAT          NOT NULL,
        TiempoEstimadoSegundos FLOAT          NOT NULL,
        GeometriaJson          NVARCHAR(MAX)  NOT NULL,
        FechaCalculoUtc        DATETIME2(3)   NOT NULL CONSTRAINT DF_RutasCalculadas_Fecha DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_RutasCalculadas_Zonas FOREIGN KEY (ZonaId) REFERENCES dbo.Zonas(ZonaId),
        CONSTRAINT FK_RutasCalculadas_Personas FOREIGN KEY (PersonaId) REFERENCES dbo.Personas(PersonaId)
    );
END
GO

-- Usuario Administrador inicial (usuario: admin / clave inicial: Admin2026! - cambiar tras primer ingreso)
IF NOT EXISTS (SELECT 1 FROM dbo.Usuarios WHERE Username = N'admin')
BEGIN
    DECLARE @AdminPersonaId INT;

    SELECT @AdminPersonaId = PersonaId FROM dbo.Personas WHERE CodigoEmpleado = N'ADM-001';
    IF @AdminPersonaId IS NULL
    BEGIN
        INSERT INTO dbo.Personas (CodigoEmpleado, Nombres, Apellidos, Documento, Telefono, Activo)
        VALUES (N'ADM-001', N'Administrador', N'Sistema', N'0000000', NULL, 1);
        SET @AdminPersonaId = SCOPE_IDENTITY();
    END

    INSERT INTO dbo.Usuarios (PersonaId, Username, PasswordHash, Activo)
    VALUES (@AdminPersonaId, N'admin', N'nH9x5C9oQp9bwcy8Ocv5Wg==.k/BPaLRZjGA9XG34yqhzyUyMEvdM2ij3RySlSy7y9go=', 1);

    DECLARE @AdminRolId INT = (SELECT TOP 1 RolId FROM dbo.Roles WHERE Nombre = N'Admin');
    IF @AdminRolId IS NOT NULL AND NOT EXISTS (
        SELECT 1 FROM dbo.PersonaRoles WHERE PersonaId = @AdminPersonaId AND RolId = @AdminRolId
    )
    BEGIN
        INSERT INTO dbo.PersonaRoles (PersonaId, RolId) VALUES (@AdminPersonaId, @AdminRolId);
    END
END
GO
