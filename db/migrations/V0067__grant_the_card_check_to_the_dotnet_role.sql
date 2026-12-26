/* =====================================================================
   Migración : V0067 · Permisos para completar la comisión de un cobro ya confirmado
   Si la verificación o la conciliación confirman antes que el webhook, la comisión llega después: se anota entonces, una sola vez.
   ===================================================================== */
SET NOCOUNT ON;

GRANT SELECT (ProviderFee) ON dbo.Payments TO shopcart_writer;
GO
