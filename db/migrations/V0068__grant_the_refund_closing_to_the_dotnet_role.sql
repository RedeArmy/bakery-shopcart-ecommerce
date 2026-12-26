/* =====================================================================
   Migración : V0068 · Permisos para cerrar un reembolso
   El backend .NET marca los reembolsos como procesados o fallidos, lo que hacía SP_Refunds_Mark.
   ===================================================================== */
SET NOCOUNT ON;

GRANT UPDATE (Status, ExternalReference, ProcessedAt) ON dbo.Refunds TO shopcart_writer;
-- Para saber si el cobro ya está en el libro antes de anotarlo
GRANT SELECT (IDPayment, Type) ON dbo.FinancialMovements TO shopcart_writer;
GO
