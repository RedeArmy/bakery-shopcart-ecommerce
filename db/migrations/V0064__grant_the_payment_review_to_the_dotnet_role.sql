/* =====================================================================
   Migracion : V0064
   Cambio    : La revisión de los depósitos y la confirmación del efectivo pasan al backend en .NET. Concede resolver un pago, anotar
               quién revisó el depósito, marcar el pedido como pagado y anexar el cobro al libro de dinero, que sigue sin poder
               cambiarse ni borrarse.
   Rollback  : REVOKE de las mismas concesiones.
   ===================================================================== */
GRANT UPDATE (ResolvedAt) ON dbo.Payments TO shopcart_writer;
GRANT UPDATE (IsCurrent, RejectionReason, IDReviewerUser, ReviewedAt) ON dbo.PaymentDeposits TO shopcart_writer;
GRANT UPDATE (PaidAt) ON dbo.Orders TO shopcart_writer;
GRANT INSERT ON dbo.FinancialMovements TO shopcart_writer;
DENY UPDATE, DELETE ON dbo.FinancialMovements TO shopcart_writer;
GO
