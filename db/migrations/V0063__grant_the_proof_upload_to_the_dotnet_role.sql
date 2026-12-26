/* =====================================================================
   Migracion : V0063
   Cambio    : El intento de depósito, la subida del comprobante y sus descargas pasan al backend en .NET. Concede leer dónde se
               guarda cada comprobante y su huella, insertar comprobantes, pasar un pago a revisión y anotar en el depósito lo que
               el cliente declara.
   Rollback  : REVOKE de las mismas concesiones.
   ===================================================================== */
GRANT SELECT (StorageKey, Sha256Hash) ON dbo.PaymentProofs TO shopcart_reader;
GRANT INSERT ON dbo.PaymentProofs TO shopcart_writer;
GRANT UPDATE (IDPaymentStatus) ON dbo.Payments TO shopcart_writer;
GRANT UPDATE (ReferenceNumber, DepositDate, DepositedAmount) ON dbo.PaymentDeposits TO shopcart_writer;
GO
