/* =====================================================================
   Migración : V0045__grant_cart_reads_and_coupon_changes_to_the_dotnet_role
   Cambio    : El carrito (verlo y aplicarle o quitarle un cupón) pasa al backend en .NET. Concede al rol shopcart_reader las columnas
               que faltan para valorarlo: el token del visitante y el cupón del carrito, el identificador y la inscripción de cada línea,
               los usos de cupón que no se anularon y, por una vista, la clave normalizada del correo con la que se cuentan los usos de la persona.
               Y al rol shopcart_writer, tocar la última actividad de un carrito.
   Forward   : Solo agrega permisos de columna; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta procedimientos.
   Rollback  : DROP VIEW dbo.VW_User_EmailKeys; y REVOKE de los demás permisos.
   ===================================================================== */

GRANT SELECT (GuestToken, IDCoupon) ON dbo.Carts TO shopcart_reader;
GRANT SELECT (IDCartItem, Inscription) ON dbo.CartItems TO shopcart_reader;
GRANT SELECT (IDUser, IsVoided) ON dbo.CouponUsages TO shopcart_reader;
GRANT UPDATE (LastActivityAt) ON dbo.Carts TO shopcart_writer;
GO

-- La clave del correo es la única columna de Users que la aplicación aún no lee: concederla a la tabla la dejaría entera legible,
-- así que se lee por una vista que solo la lleva junto a la cuenta
CREATE VIEW dbo.VW_User_EmailKeys
AS
SELECT IDUser, EmailKey FROM dbo.Users;
GO

GRANT SELECT ON dbo.VW_User_EmailKeys TO shopcart_reader;
GO
