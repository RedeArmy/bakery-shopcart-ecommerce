/* =====================================================================
   Migración  : V0082__let_the_application_keep_product_photos
   Propósito  : Las fotos de producto se suben desde el panel (TD-43). La cuenta de la aplicación puede ahora escribir y borrar en
                ProductImages; los archivos viven en el volumen o el bucket y aquí solo queda su clave.
   Rollback   : REVOKE INSERT, DELETE ON dbo.ProductImages FROM shopcart_writer; REVOKE UPDATE ON dbo.ProductImages FROM
                shopcart_writer; ALTER TABLE dbo.ProductImages DROP COLUMN AltText, StorageKey
   ===================================================================== */

ALTER TABLE dbo.ProductImages ADD AltText NVARCHAR(200) NULL, StorageKey CHAR(36) NULL;
GO
GRANT INSERT, DELETE ON dbo.ProductImages TO shopcart_writer;
GRANT UPDATE (AltText, IsPrimary, SortOrder) ON dbo.ProductImages TO shopcart_writer;
