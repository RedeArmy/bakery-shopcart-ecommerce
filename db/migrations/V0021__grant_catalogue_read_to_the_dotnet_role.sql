/* =====================================================================
   Migración : V0021__grant_catalogue_read_to_the_dotnet_role
   Cambio    : El catálogo público pasa al backend en .NET, que lo lee con EF Core. Concede al rol shopcart_reader (V0020) SELECT sobre
               las seis tablas que esa lectura toca: Categories, Products, ProductImages, Variants, Attributes y VariantAttributes.
               No concede nada de escritura: las escrituras del catálogo siguen en procedimientos hasta que migren.
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado.
   ===================================================================== */

GRANT SELECT ON dbo.Categories TO shopcart_reader;
GRANT SELECT ON dbo.Products TO shopcart_reader;
GRANT SELECT ON dbo.ProductImages TO shopcart_reader;
GRANT SELECT ON dbo.Variants TO shopcart_reader;
GRANT SELECT ON dbo.Attributes TO shopcart_reader;
GRANT SELECT ON dbo.VariantAttributes TO shopcart_reader;
GO
