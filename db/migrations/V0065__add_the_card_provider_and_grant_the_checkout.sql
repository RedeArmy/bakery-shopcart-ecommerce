/* =====================================================================
   Migración : V0065 · Proveedor del pago con tarjeta y permisos para crear su cobro
   Cada pago recuerda quién creó su cobro, para que cambiar de proveedor no deje huérfanos los anteriores (ADR-0042).
   ===================================================================== */
SET NOCOUNT ON;

ALTER TABLE dbo.Payments ADD Provider NVARCHAR(20) NULL;
GO

ALTER TABLE dbo.Payments ADD CONSTRAINT CK_Payments_ProviderOnlyForCard CHECK (Provider IS NULL OR IDPaymentMethod = 1);
GO

-- La ruta lee la dirección guardada para devolver el mismo cobro. Es del contexto que escribe, no de los que solo consultan
GRANT SELECT (Provider, ExternalReference, ExternalPaymentUrl) ON dbo.Payments TO shopcart_writer;
GRANT UPDATE (Provider, ExternalReference, ExternalPaymentUrl) ON dbo.Payments TO shopcart_writer;
GO
