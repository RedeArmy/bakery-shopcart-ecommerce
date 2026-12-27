/* =====================================================================
   Migracion : V0071
   Cambio    : El comprobante dice en qué cuenta se depositó. Concede anotar esa cuenta en el depósito del intento.
   Rollback  : REVOKE de la misma concesión.
   ===================================================================== */
GRANT UPDATE (IDBankAccount) ON dbo.PaymentDeposits TO shopcart_writer;
GO
