/* =====================================================================
   Migración : V0028__grant_variant_writes_to_the_dotnet_role
   Cambio    : El alta, la edición y el cambio de precio de las variantes pasan al backend en .NET. Concede al rol shopcart_writer
               (V0025) insertar dbo.Variants y actualizar su SKU y su precio (IsActive ya lo tenía, V0027), insertar dbo.Attributes
               e insertar y borrar dbo.VariantAttributes: editar una variante reemplaza sus atributos. Las existencias no se pueden
               actualizar: solo se mueven por el libro de inventario. SQL Server no limita las columnas de un INSERT.
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta procedimientos.
   ===================================================================== */

GRANT INSERT ON dbo.Variants TO shopcart_writer;
GRANT UPDATE (SKU, Price) ON dbo.Variants TO shopcart_writer;
GRANT INSERT ON dbo.Attributes TO shopcart_writer;
GRANT INSERT, DELETE ON dbo.VariantAttributes TO shopcart_writer;
GO
