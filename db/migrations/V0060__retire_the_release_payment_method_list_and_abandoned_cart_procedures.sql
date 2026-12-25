/* =====================================================================
   Migración  : V0060__retire_the_release_payment_method_list_and_abandoned_cart_procedures
   Propósito  : El backend .NET libera las reservas, lista las formas de pago y los carritos abandonados; nadie más llamaba a estos
                procedimientos
   Rollback   : Volver a crear los objetos desde el historial de git
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Inventory_ReleaseCartReservation;
DROP PROCEDURE IF EXISTS dbo.SP_PaymentMethods_List;
DROP PROCEDURE IF EXISTS dbo.SP_Dashboard_AbandonedCarts;

GO
UPDATE dbo.ObjectVersions SET IsCurrent = 0
WHERE ObjectName IN (N'SP_Inventory_ReleaseCartReservation', N'SP_PaymentMethods_List', N'SP_Dashboard_AbandonedCarts') AND IsCurrent = 1;
GO
