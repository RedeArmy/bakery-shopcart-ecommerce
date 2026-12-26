/* =====================================================================
   Migración : V0066 · Permisos para atender el webhook del proveedor de tarjeta
   El backend .NET anota cada aviso una sola vez, registra la comisión y abre el reembolso de un cobro que llega tarde.
   ===================================================================== */
SET NOCOUNT ON;

GRANT INSERT ON dbo.ReceivedWebhooks TO shopcart_writer;
GRANT SELECT (IDReceivedWebhook), UPDATE (Result) ON dbo.ReceivedWebhooks TO shopcart_writer;
GRANT UPDATE (ProviderFee) ON dbo.Payments TO shopcart_writer;
GRANT SELECT (IDPayment, IDReturn, Status) ON dbo.Refunds TO shopcart_writer;
GO
