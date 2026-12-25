/* =====================================================================
   Migración  : V0058__retire_the_order_creation_procedures_and_functions
   Propósito  : El backend .NET ofrece las formas de pago y crea el pedido; los importes y las fechas se calculan en C#
   Rollback   : Volver a crear los objetos desde el historial de git
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Orders_CreateOrder;
DROP PROCEDURE IF EXISTS dbo.SP_Payments_GetMethodsAndWindow;
DROP FUNCTION IF EXISTS dbo.FU_Cart_Totals;
DROP FUNCTION IF EXISTS dbo.FU_Coupons_DiscountCalculation;
DROP FUNCTION IF EXISTS dbo.FU_Coupons_Status;
DROP FUNCTION IF EXISTS dbo.FU_Coupons_Rejection;
DROP FUNCTION IF EXISTS dbo.FU_Catalogue_CurrentPrice;
DROP FUNCTION IF EXISTS dbo.FU_Checkout_EstimatedDeliveryDate;
DROP FUNCTION IF EXISTS dbo.FU_Payments_DepositWindow;
DROP FUNCTION IF EXISTS dbo.FU_Money_VatIncluded;

GO

UPDATE dbo.ObjectVersions SET IsCurrent = 0
WHERE ObjectName IN (N'SP_Orders_CreateOrder', N'SP_Payments_GetMethodsAndWindow', N'FU_Cart_Totals', N'FU_Coupons_DiscountCalculation',
                     N'FU_Coupons_Status', N'FU_Coupons_Rejection', N'FU_Catalogue_CurrentPrice', N'FU_Checkout_EstimatedDeliveryDate',
                     N'FU_Payments_DepositWindow', N'FU_Money_VatIncluded') AND IsCurrent = 1;
GO
