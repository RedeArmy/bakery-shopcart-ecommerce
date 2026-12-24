/* =====================================================================
   Migración  : V0054__retire_the_return_procedure_and_the_order_rule_functions
   Propósito  : El backend .NET registra las devoluciones y decide qué se puede hacer con un pedido
   Rollback   : Volver a crear los objetos desde el historial de git
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Returns_Register;
DROP FUNCTION IF EXISTS dbo.FU_Orders_RefundableAmount;
DROP FUNCTION IF EXISTS dbo.FU_Orders_AllowedActions;

GO

UPDATE dbo.ObjectVersions SET IsCurrent = 0
WHERE ObjectName IN (N'SP_Returns_Register', N'FU_Orders_RefundableAmount', N'FU_Orders_AllowedActions') AND IsCurrent = 1;
GO
