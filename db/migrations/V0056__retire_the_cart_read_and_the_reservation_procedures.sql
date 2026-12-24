/* =====================================================================
   Migración  : V0056__retire_the_cart_read_and_the_reservation_procedures
   Propósito  : El backend .NET lee el carrito y aparta sus unidades
   Rollback   : Volver a crear los objetos desde el historial de git
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Cart_Get;
DROP PROCEDURE IF EXISTS dbo.SP_Inventory_ReserveStock;

GO

UPDATE dbo.ObjectVersions SET IsCurrent = 0
WHERE ObjectName IN (N'SP_Cart_Get', N'SP_Inventory_ReserveStock') AND IsCurrent = 1;
GO
