/* =====================================================================
   Migración : V0023__grant_dashboard_read_to_the_dotnet_role
   Cambio    : Los reportes del panel del administrador pasan al backend en .NET, que los calcula con EF Core. Concede al rol
               shopcart_reader (V0020) SELECT sobre lo que esos reportes leen y que aún no tenía: las líneas de pedido, las devoluciones
               y sus líneas, los carritos y sus productos, el método y el estado de los pagos, el tipo de los métodos de pago y la
               configuración. Todo por columnas, solo las que un reporte usa: quedan fuera el texto libre del cliente (la inscripción
               de una línea y de un carrito), el token del carrito de invitado, la referencia, la dirección de pago y la clave de
               idempotencia de un pago. Orders, Variants, Products, Categories y Users ya estaban concedidas (V0020, V0021, V0022).
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta procedimientos.
   ===================================================================== */

GRANT SELECT (IDOrderLine, IDOrder, IDVariant, IDCategory, Quantity, ReturnedQuantity, LineTotal) ON dbo.OrderLines TO shopcart_reader;
GRANT SELECT (IDReturn, IDOrder, RefundAmount) ON dbo.Returns TO shopcart_reader;
GRANT SELECT (IDReturn, IDOrderLine, RefundAmount) ON dbo.ReturnLines TO shopcart_reader;
GRANT SELECT (IDCart, IDUser, Status, LastActivityAt) ON dbo.Carts TO shopcart_reader;
GRANT SELECT (IDCart, IDVariant, Quantity) ON dbo.CartItems TO shopcart_reader;
GRANT SELECT (IDPayment, IDPaymentMethod, IDPaymentStatus) ON dbo.Payments TO shopcart_reader;
GRANT SELECT (IDPaymentMethod, Kind) ON dbo.PaymentMethods TO shopcart_reader;
GRANT SELECT (SettingKey, SettingValue) ON dbo.Configuration TO shopcart_reader;
GO
