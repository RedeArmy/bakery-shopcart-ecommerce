/* =====================================================================
   Migración : V0049__grant_order_reads_to_the_dotnet_role
   Cambio    : Las lecturas de pedidos (mis pedidos, detalle, rastreo y listado del personal) pasan al backend en .NET. Concede al rol
               shopcart_reader las columnas de las líneas que faltaban, los historiales, los catálogos de estados y de qué pedido es
               cada pago.
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado.
   Rollback  : REVOKE de estos permisos.
   ===================================================================== */

GRANT SELECT (SKU, ProductName, Attributes, UnitPrice, LineDiscount, Inscription) ON dbo.OrderLines TO shopcart_reader;
GRANT SELECT ON dbo.OrderStatuses TO shopcart_reader;
GRANT SELECT ON dbo.OrderStatusHistory TO shopcart_reader;
GRANT SELECT (IDOrder) ON dbo.Payments TO shopcart_reader;
GRANT SELECT ON dbo.PaymentStatuses TO shopcart_reader;
GRANT SELECT (IDPaymentStatusHistory, IDPayment, IDNewStatus, CreatedAt) ON dbo.PaymentStatusHistory TO shopcart_reader;
GO
