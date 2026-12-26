/* =====================================================================
   Migración : V0069 · Permisos para cancelar un pedido sin pagar
   La cancelación y el vencimiento pasan al backend .NET: anular el uso del cupón, que hacía SP_Orders_CancelPending, necesita columnas
   que la cuenta de la aplicación no tenía.
   ===================================================================== */
SET NOCOUNT ON;

GRANT SELECT (IDOrder) ON dbo.CouponUsages TO shopcart_writer;
GRANT UPDATE (IsVoided) ON dbo.CouponUsages TO shopcart_writer;
