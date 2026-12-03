-- 001_CreateSchemaAndSecurityTables.sql
-- Tablas de personal, usuarios y control de acceso basado en roles (RBAC)

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.Roles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Roles
    (
        RolId        INT           IDENTITY(1,1) NOT NULL CONSTRAINT PK_Roles PRIMARY KEY,
        Nombre       NVARCHAR(50)  NOT NULL,
        Descripcion  NVARCHAR(200) NULL,
        Activo       BIT           NOT NULL CONSTRAINT DF_Roles_Activo DEFAULT (1),
        CONSTRAINT UQ_Roles_Nombre UNIQUE (Nombre)
    );
END
GO

IF OBJECT_ID(N'dbo.Personas', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Personas
    (
        PersonaId       INT           IDENTITY(1,1) NOT NULL CONSTRAINT PK_Personas PRIMARY KEY,
        CodigoEmpleado  NVARCHAR(30)  NOT NULL,
        Nombres         NVARCHAR(100) NOT NULL,
        Apellidos       NVARCHAR(100) NOT NULL,
        Documento       NVARCHAR(30)  NULL,
        Telefono        NVARCHAR(30)  NULL,
        Activo          BIT           NOT NULL CONSTRAINT DF_Personas_Activo DEFAULT (1),
        FechaCreacion   DATETIME2(3)  NOT NULL CONSTRAINT DF_Personas_FechaCreacion DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_Personas_CodigoEmpleado UNIQUE (CodigoEmpleado)
    );
END
GO

IF OBJECT_ID(N'dbo.Usuarios', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Usuarios
    (
        UsuarioId        INT           IDENTITY(1,1) NOT NULL CONSTRAINT PK_Usuarios PRIMARY KEY,
        PersonaId        INT           NOT NULL,
        Username         NVARCHAR(80)  NOT NULL,
        PasswordHash     NVARCHAR(512) NOT NULL,
        RefreshToken     NVARCHAR(512) NULL,
        RefreshTokenExp  DATETIME2(3)  NULL,
        DeviceTokenPush  NVARCHAR(512) NULL,
        UltimoAcceso     DATETIME2(3)  NULL,
        Activo           BIT           NOT NULL CONSTRAINT DF_Usuarios_Activo DEFAULT (1),
        FechaCreacion    DATETIME2(3)  NOT NULL CONSTRAINT DF_Usuarios_FechaCreacion DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_Usuarios_PersonaId UNIQUE (PersonaId),
        CONSTRAINT UQ_Usuarios_Username UNIQUE (Username),
        CONSTRAINT FK_Usuarios_Personas FOREIGN KEY (PersonaId) REFERENCES dbo.Personas(PersonaId)
    );
END
GO

IF OBJECT_ID(N'dbo.PersonaRoles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PersonaRoles
    (
        PersonaId        INT          NOT NULL,
        RolId            INT          NOT NULL,
        FechaAsignacion  DATETIME2(3) NOT NULL CONSTRAINT DF_PersonaRoles_FechaAsignacion DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_PersonaRoles PRIMARY KEY (PersonaId, RolId),
        CONSTRAINT FK_PersonaRoles_Personas FOREIGN KEY (PersonaId) REFERENCES dbo.Personas(PersonaId),
        CONSTRAINT FK_PersonaRoles_Roles FOREIGN KEY (RolId) REFERENCES dbo.Roles(RolId)
    );
END
GO

-- Seed inicial de roles operativos y administrativos
MERGE dbo.Roles AS target
USING (VALUES
    (N'Admin',        N'Administrador general del sistema'),
    (N'Supervisor',   N'Supervisor de rutas, zonas y monitoreo'),
    (N'Cortador',     N'Operario de campo habilitado solo para cortes'),
    (N'Reconectador', N'Operario de campo habilitado solo para reconexiones'),
    (N'Hibrido',      N'Operario habilitado para cortes y reconexiones con prioridad en reconexiones')
) AS source (Nombre, Descripcion)
ON target.Nombre = source.Nombre
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Nombre, Descripcion, Activo) VALUES (source.Nombre, source.Descripcion, 1);
GO
