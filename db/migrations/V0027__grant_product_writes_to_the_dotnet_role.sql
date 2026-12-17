/* =====================================================================
   Migración : V0027__grant_product_writes_to_the_dotnet_role
   Cambio    : El alta, la edición y la baja de productos pasan al backend en .NET, que los escribe con EF Core. Concede al rol
               shopcart_writer (V0025) insertar y actualizar dbo.Products, y de dbo.Variants solo actualizar IsActive: retirar un
               producto retira sus variantes. El precio y las existencias quedan fuera. Leer ya lo tenía concedido shopcart_reader
               (V0021). No se concede borrar.
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta procedimientos.
   ===================================================================== */

GRANT INSERT, UPDATE ON dbo.Products TO shopcart_writer;
GRANT UPDATE (IsActive) ON dbo.Variants TO shopcart_writer;
GO
