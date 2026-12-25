/* =====================================================================
   Migración: V0059 (permisos para que .NET libere las reservas)
   Version  : 1.0.0
   Cambio   : El rol de la aplicación puede cambiar el estado de una reserva: la liberación de la reserva de un carrito pasa de
              SP_Inventory_ReleaseCartReservation a .NET
   Autor    : Equipo ShopCart   Fecha: 2026-12-24
   ===================================================================== */
GRANT UPDATE (Status) ON dbo.Reservations TO shopcart_writer;
GO
