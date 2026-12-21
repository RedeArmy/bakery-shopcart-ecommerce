/* =====================================================================
   Migración : V0044__create_coupons_through_a_view
   Cambio    : SQL Server no concede INSERT por columnas (V0042 lo dio sobre toda la tabla), así que la cuenta de la aplicación podía
               crear un cupón con cualquier valor de usos. Los usos los mueve solo la creación del pedido. El alta de cupones entra
               ahora por una vista que no tiene la columna UsageCount: el INSERT no puede escribirla y la base le pone su valor por
               defecto, cero. Es una restricción de la base, no lógica en un procedimiento.
   Forward   : Crea la vista, concede INSERT sobre ella y SELECT (IDCoupon), que EF Core necesita para leer el identificador del cupón
               creado, y retira el INSERT directo sobre dbo.Coupons. Ninguna tabla ni dato se toca. La vista es de una sola tabla y
               del mismo propietario, así que el INSERT a través de ella no necesita permiso sobre la tabla.
   Rollback  : GRANT INSERT ON dbo.Coupons TO shopcart_writer; DROP VIEW dbo.VW_Coupon_Creations;
   ===================================================================== */

CREATE VIEW dbo.VW_Coupon_Creations
AS
SELECT IDCoupon, Code, Type, Value, MinimumAmount, StartsAt, EndsAt, TotalUsageLimit, PerCustomerUsageLimit, IDCategory, IsActive
FROM dbo.Coupons;
GO

GRANT INSERT ON dbo.VW_Coupon_Creations TO shopcart_writer;
GRANT SELECT (IDCoupon) ON dbo.VW_Coupon_Creations TO shopcart_writer;
REVOKE INSERT ON dbo.Coupons FROM shopcart_writer;
GO
