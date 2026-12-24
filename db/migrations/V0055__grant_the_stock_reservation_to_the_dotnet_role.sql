/* =====================================================================
   Migración  : V0055__grant_the_stock_reservation_to_the_dotnet_role
   Propósito  : El backend .NET aparta las unidades del carrito al empezar el cobro
   Rollback   : REVOKE de lo concedido aquí
   ===================================================================== */

-- Una reserva ya ligada a un pedido la conserva el pedido
GRANT SELECT (IDOrder) ON dbo.Reservations TO shopcart_reader;

GRANT UPDATE (ReservedStock) ON dbo.Variants TO shopcart_writer;
GRANT INSERT ON dbo.Reservations TO shopcart_writer;
GRANT INSERT ON dbo.ReservationLines TO shopcart_writer;
