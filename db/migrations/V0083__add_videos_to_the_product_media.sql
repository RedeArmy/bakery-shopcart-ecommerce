/* =====================================================================
   Migración  : V0083__add_videos_to_the_product_media
   Propósito  : La ficha de un producto muestra también videos (ADR-0053). ProductImages guarda ambos y dice cuál es cuál; la imagen
                principal, la de las tarjetas, sigue siendo siempre una foto. No hay permisos nuevos: los de V0082 cubren la columna.
   Rollback   : ALTER TABLE dbo.ProductImages DROP CONSTRAINT CK_ProductImages_PrimaryIsImage, CK_ProductImages_Kind,
                DF_ProductImages_Kind, COLUMN Kind
   ===================================================================== */

ALTER TABLE dbo.ProductImages ADD Kind NVARCHAR(5) NOT NULL CONSTRAINT DF_ProductImages_Kind DEFAULT N'Image';
GO
ALTER TABLE dbo.ProductImages ADD
  CONSTRAINT CK_ProductImages_Kind CHECK (Kind IN (N'Image', N'Video')),
  CONSTRAINT CK_ProductImages_PrimaryIsImage CHECK (IsPrimary = 0 OR Kind = N'Image');
