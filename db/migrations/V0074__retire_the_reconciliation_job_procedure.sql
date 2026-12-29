/* =====================================================================
   Migración  : V0074__retire_the_reconciliation_job_procedure
   Propósito  : La conciliación de importes e inventario corre en el backend .NET; nadie más llamaba a este procedimiento
   Rollback   : Volver a crear el objeto desde el historial de git
   ===================================================================== */
DROP PROCEDURE IF EXISTS dbo.SP_Jobs_ReconcileAmounts;

GO
UPDATE dbo.ObjectVersions SET IsCurrent = 0
WHERE ObjectName = N'SP_Jobs_ReconcileAmounts' AND IsCurrent = 1;
GO
