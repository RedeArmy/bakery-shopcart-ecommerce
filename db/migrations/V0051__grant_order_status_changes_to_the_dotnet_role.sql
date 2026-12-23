/* =====================================================================
   Migración  : V0051__grant_order_status_changes_to_the_dotnet_role
   Propósito  : El backend .NET avanza y cancela pedidos
   Rollback   : REVOKE de lo concedido aquí
   ===================================================================== */

-- El importe del pago aprobado es lo que se reembolsa
GRANT SELECT (Amount) ON dbo.Payments TO shopcart_reader;

GRANT UPDATE (IDOrderStatus) ON dbo.Orders TO shopcart_writer;
GRANT INSERT ON dbo.OrderStatusHistory TO shopcart_writer;
DENY UPDATE, DELETE ON dbo.OrderStatusHistory TO shopcart_writer;
GRANT INSERT ON dbo.Refunds TO shopcart_writer;
