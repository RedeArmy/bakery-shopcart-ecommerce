/* =====================================================================
   Migración  : V0057__grant_the_order_creation_to_the_dotnet_role
   Propósito  : El backend .NET ofrece las formas de pago y crea el pedido pendiente de pago
   Rollback   : REVOKE de lo concedido aquí
   ===================================================================== */

-- La reserva del comprador: a quién pertenece y hasta cuándo vale; al pedir pasa a ser del pedido
GRANT SELECT (IDUser, ExpiresAt) ON dbo.Reservations TO shopcart_reader;
GRANT UPDATE (IDOrder, ExpiresAt) ON dbo.Reservations TO shopcart_writer;

GRANT INSERT ON dbo.Orders TO shopcart_writer;
GRANT UPDATE (OrderNumber) ON dbo.Orders TO shopcart_writer;
GRANT INSERT ON dbo.OrderLines TO shopcart_writer;
GRANT INSERT ON dbo.Payments TO shopcart_writer;
GRANT INSERT ON dbo.PaymentDeposits TO shopcart_writer;
GRANT INSERT ON dbo.PaymentStatusHistory TO shopcart_writer;
GRANT SELECT (IdempotencyKey, ExpiresAt) ON dbo.Payments TO shopcart_reader;

-- Contar el uso de un cupón al crear el pedido. La administración sigue creando cupones por la vista sin esta columna (V0049)
GRANT INSERT ON dbo.CouponUsages TO shopcart_writer;
GRANT UPDATE (UsageCount) ON dbo.Coupons TO shopcart_writer;
