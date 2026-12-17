/* =====================================================================
   Migración : V0026__grant_category_writes_to_the_dotnet_role
   Cambio    : El alta, la edición y la baja de categorías pasan al backend en .NET, que las escribe con EF Core. Concede al rol
               shopcart_writer (V0025) insertar y actualizar dbo.Categories. Leerlas ya lo tenía concedido shopcart_reader (V0021).
               No se concede borrar: una categoría se desactiva.
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta procedimientos.
   ===================================================================== */

GRANT INSERT, UPDATE ON dbo.Categories TO shopcart_writer;
GO
