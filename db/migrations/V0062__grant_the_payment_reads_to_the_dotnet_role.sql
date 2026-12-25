/* =====================================================================
   Migracion : V0062
   Cambio    : Las lecturas de los pagos pasan al backend en .NET: los intentos de un pedido, las cuentas donde depositar, la cola de
               depósitos, los cobros en efectivo y los reembolsos. Concede al rol shopcart_reader las columnas que esas lecturas usan y
               aún no tenía. La clave con que se guarda cada comprobante queda fuera: la descarga sigue en Express.
   Rollback  : REVOKE de las mismas concesiones.
   ===================================================================== */
GRANT SELECT (CreatedAt, ResolvedAt) ON dbo.Payments TO shopcart_reader;
GRANT SELECT (Code) ON dbo.PaymentMethods TO shopcart_reader;
GRANT SELECT (IDPayment, IDBankAccount, ReferenceNumber, DepositDate, DepositedAmount, IsCurrent, RejectionReason, ReviewedAt)
  ON dbo.PaymentDeposits TO shopcart_reader;
GRANT SELECT (IDPaymentProof, IDPayment, OriginalFileName, MimeType, SizeBytes, UploadedAt) ON dbo.PaymentProofs TO shopcart_reader;
GRANT SELECT ON dbo.BankAccounts TO shopcart_reader;
GRANT SELECT ON dbo.Refunds TO shopcart_reader;
GO
