/* =====================================================================
   Migración  : V0073__retire_the_purge_procedures
   Propósito  : La purga de datos y la limpieza de comprobantes huérfanos corren en el backend .NET; nadie más llamaba a estos objetos
   Rollback   : Volver a crear los objetos desde el historial de git
   ===================================================================== */
DROP PROCEDURE IF EXISTS dbo.SP_Jobs_PurgeExpired;
DROP PROCEDURE IF EXISTS dbo.SP_Retention_Purge;
DROP PROCEDURE IF EXISTS dbo.SP_Idempotency_PurgeExpired;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_ListUnreferencedProofKeys;
DROP FUNCTION IF EXISTS dbo.FU_Configuration_PositiveInteger;

GO
UPDATE dbo.ObjectVersions SET IsCurrent = 0
WHERE ObjectName IN (
  N'SP_Jobs_PurgeExpired',
  N'SP_Retention_Purge',
  N'SP_Idempotency_PurgeExpired',
  N'SP_Payments_ListUnreferencedProofKeys',
  N'FU_Configuration_PositiveInteger') AND IsCurrent = 1;
GO
