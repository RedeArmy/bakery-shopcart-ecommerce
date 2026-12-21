/* =====================================================================
   Migración : V0042__grant_coupon_administration_to_the_dotnet_role
   Cambio    : La administración de cupones (listar, crear, editar, desactivar, reactivar y borrar) pasa al backend en .NET.
               Concede al rol shopcart_reader leer dbo.Coupons y, solo por la columna que se consulta, los carritos y los usos
               de cupón; y al rol shopcart_writer crear y editar cupones, borrarlos y quitarlos de los carritos que los tenían.
               Ni el código ni los usos se pueden cambiar una vez creado: el código identifica al cupón y los usos los mueve la
               creación del pedido, en su procedimiento. (SQL Server no concede INSERT por columnas: el alta del cupón no menciona
               los usos y la base los deja en cero.)
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta procedimientos.
   ===================================================================== */

GRANT SELECT ON dbo.Coupons TO shopcart_reader;
GRANT SELECT (IDCoupon) ON dbo.CouponUsages TO shopcart_reader;
GRANT SELECT (IDCoupon) ON dbo.Carts TO shopcart_reader;
GRANT INSERT ON dbo.Coupons TO shopcart_writer;
GRANT UPDATE (Type, Value, MinimumAmount, StartsAt, EndsAt, TotalUsageLimit, PerCustomerUsageLimit, IDCategory, IsActive)
  ON dbo.Coupons TO shopcart_writer;
GRANT DELETE ON dbo.Coupons TO shopcart_writer;
GRANT UPDATE (IDCoupon) ON dbo.Carts TO shopcart_writer;
GO
