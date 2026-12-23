/* =====================================================================
   Migración  : V0052__retire_the_order_status_cancel_and_detail_procedures
   Propósito  : El backend .NET avanza, cancela y muestra los pedidos
   Rollback   : Volver a crear los objetos desde el historial de git
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Orders_ChangeStatus;
DROP PROCEDURE IF EXISTS dbo.SP_Orders_Cancel;
DROP PROCEDURE IF EXISTS dbo.SP_Orders_GetDetail;
DROP FUNCTION IF EXISTS dbo.FU_Orders_CurrentPaymentStatus;
DROP FUNCTION IF EXISTS dbo.FU_Orders_PaymentEvents;

GO

UPDATE dbo.ObjectVersions SET IsCurrent = 0
WHERE ObjectName IN (N'SP_Orders_ChangeStatus', N'SP_Orders_Cancel', N'SP_Orders_GetDetail', N'FU_Orders_CurrentPaymentStatus', N'FU_Orders_PaymentEvents') AND IsCurrent = 1;
GO
