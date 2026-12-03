-- 006_CleanupLoadTest17k.sql
-- Limpia exclusivamente los registros sintéticos generados por 005_LoadTest17kSantaCruz / StressRunner.

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DECLARE @PeriodoEstres INT = 999999;

UPDATE dbo.Ordenes
SET ZonaId = NULL
WHERE ZonaId IN (SELECT ZonaId FROM dbo.Zonas WHERE Nombre = N'ZONA_ESTRES_17K_SCZ');

DELETE FROM dbo.AuditoriaQR
WHERE OrdenId IN (SELECT OrdenId FROM dbo.Ordenes WHERE Periodo = @PeriodoEstres);

DELETE FROM dbo.Ordenes
WHERE Periodo = @PeriodoEstres;

DELETE FROM dbo.Zonas
WHERE Nombre = N'ZONA_ESTRES_17K_SCZ';

SELECT @@ROWCOUNT AS FilasFinalesLimpiadas,
       (SELECT COUNT(*) FROM dbo.Ordenes WHERE Periodo = @PeriodoEstres) AS OrdenesEstresRestantes;
GO
