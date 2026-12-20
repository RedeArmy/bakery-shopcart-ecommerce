/* =====================================================================
   Migración : V0040__grant_stock_movements_to_the_dotnet_role
   Cambio    : El inventario del panel (libro, entradas y ajustes) pasa al backend en .NET. Concede al rol shopcart_reader leer el
               libro y sus tipos, y al rol shopcart_writer (V0025) insertar movimientos y cambiar las existencias físicas de
               dbo.Variants. Las apartadas (ReservedStock) siguen sin poder tocarse: las mueven las reservas, en sus procedimientos.
               El libro solo crece.
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta procedimientos.
   ===================================================================== */

GRANT SELECT ON dbo.InventoryMovements TO shopcart_reader;
GRANT SELECT ON dbo.InventoryMovementTypes TO shopcart_reader;
GRANT INSERT ON dbo.InventoryMovements TO shopcart_writer;
DENY UPDATE, DELETE ON dbo.InventoryMovements TO shopcart_writer;
GRANT UPDATE (OnHandStock) ON dbo.Variants TO shopcart_writer;
GO
