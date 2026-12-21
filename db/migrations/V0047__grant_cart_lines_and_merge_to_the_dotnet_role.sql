/* =====================================================================
   Migración : V0047__grant_cart_lines_and_merge_to_the_dotnet_role
   Cambio    : Las líneas del carrito y la fusión del carrito del visitante pasan al backend en .NET. Concede al rol shopcart_reader
               las reservas (para saber cuánto de la existencia es del propio carrito) y al rol shopcart_writer crear carritos, pasarlos
               de un visitante a una cuenta o descartarlos, y agregar, cambiar y quitar líneas.
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. La existencia apartada (ReservedStock) sigue sin poder escribirse:
               la devuelve SP_Inventory_ReleaseCartReservation, que .NET ejecuta. El backend Express no se ve afectado.
   Rollback  : REVOKE de estos permisos.
   ===================================================================== */

GRANT SELECT (IDReservation, IDCart, Status) ON dbo.Reservations TO shopcart_reader;
GRANT SELECT (IDReservation, IDVariant, Quantity) ON dbo.ReservationLines TO shopcart_reader;
GRANT INSERT ON dbo.Carts TO shopcart_writer;
GRANT UPDATE (IDUser, GuestToken, Status) ON dbo.Carts TO shopcart_writer;
GRANT INSERT, DELETE ON dbo.CartItems TO shopcart_writer;
GRANT UPDATE (Quantity, Inscription) ON dbo.CartItems TO shopcart_writer;
GO
