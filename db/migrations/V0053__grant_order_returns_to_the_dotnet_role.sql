/* =====================================================================
   Migración  : V0053__grant_order_returns_to_the_dotnet_role
   Propósito  : El backend .NET registra las devoluciones
   Rollback   : REVOKE de lo concedido aquí
   ===================================================================== */

GRANT INSERT ON dbo.Returns TO shopcart_writer;
DENY UPDATE, DELETE ON dbo.Returns TO shopcart_writer;
GRANT INSERT ON dbo.ReturnLines TO shopcart_writer;
DENY UPDATE, DELETE ON dbo.ReturnLines TO shopcart_writer;
GRANT UPDATE (ReturnedQuantity) ON dbo.OrderLines TO shopcart_writer;
