using System.Globalization;

namespace ShopCart.Host.Tests;

/// <summary>
/// Un catálogo pequeño con los casos que importan: categorías anidadas y una desactivada con un hijo activo, un producto con dos
/// imágenes, variantes con y sin atributos, empaques que comparten una existencia en unidades (ADR-0031), una variante sin
/// existencia libre, y productos que el público no debe ver.
/// </summary>
internal sealed class CatalogueData(ShopCartDatabaseFixture database)
{
    public async Task ResetAsync() => await database.ExecuteAsync("""
        DELETE FROM dbo.VariantAttributes;
        UPDATE dbo.Variants SET IDStockVariant = NULL;
        DELETE FROM dbo.Variants;
        DELETE FROM dbo.ProductImages;
        DELETE FROM dbo.Products;
        UPDATE dbo.Categories SET IDParentCategory = NULL;
        DELETE FROM dbo.Categories;
        DELETE FROM dbo.Attributes;
        """);

    public async Task SeedAsync()
    {
        await ResetAsync();
        // Datos de una pastelería guatemalteca, en español: no se revisan con el diccionario
        // cspell:disable
        await database.ExecuteAsync("""
            DECLARE @pasteles INT, @boda INT, @galletas INT, @temporada INT, @navidad INT, @tamano INT, @sabor INT;
            DECLARE @product INT, @variant INT, @oats INT, @oats6 INT, @oats12 INT;

            INSERT dbo.Categories (Name, Description, IsActive) VALUES (N'Pasteles', N'Para celebrar', 1); SET @pasteles = SCOPE_IDENTITY();
            INSERT dbo.Categories (IDParentCategory, Name, IsActive) VALUES (@pasteles, N'Pasteles de boda', 1); SET @boda = SCOPE_IDENTITY();
            INSERT dbo.Categories (Name, IsActive) VALUES (N'Galletas', 1); SET @galletas = SCOPE_IDENTITY();
            INSERT dbo.Categories (Name, IsActive) VALUES (N'Temporada', 0); SET @temporada = SCOPE_IDENTITY();
            INSERT dbo.Categories (IDParentCategory, Name, IsActive) VALUES (@temporada, N'Navidad', 1); SET @navidad = SCOPE_IDENTITY();
            INSERT dbo.Attributes (Name) VALUES (N'Tamaño'); SET @tamano = SCOPE_IDENTITY();
            INSERT dbo.Attributes (Name) VALUES (N'Sabor'); SET @sabor = SCOPE_IDENTITY();

            -- Pastel de chocolate: dos imágenes (la principal se inserta segunda), una variante sin existencia libre y otra desactivada
            INSERT dbo.Products (IDCategory, Name, Description, LeadTimeDays, IsActive) VALUES (@boda, N'Pastel de chocolate', N'Bizcocho húmedo con ganache', 2, 1); SET @product = SCOPE_IDENTITY();
            INSERT dbo.ProductImages (IDProduct, Url, SortOrder, IsPrimary) VALUES (@product, N'/img/choco-2.jpg', 1, 0), (@product, N'/img/choco-1.jpg', 0, 1);
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, ReservedStock, IsActive) VALUES (@product, N'PC-8', 145.00, 10, 2, 1); SET @variant = SCOPE_IDENTITY();
            INSERT dbo.VariantAttributes (IDVariant, IDAttribute, Value) VALUES (@variant, @tamano, N'8 porciones'), (@variant, @sabor, N'Chocolate');
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, ReservedStock, IsActive) VALUES (@product, N'PC-12', 195.50, 5, 5, 1); SET @variant = SCOPE_IDENTITY();
            INSERT dbo.VariantAttributes (IDVariant, IDAttribute, Value) VALUES (@variant, @tamano, N'12 porciones');
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, ReservedStock, IsActive) VALUES (@product, N'PC-OLD', 99.00, 3, 0, 0);

            -- Galleta de avena: la pieza, la bolsa de 6 y la docena toman la misma existencia en unidades
            INSERT dbo.Products (IDCategory, Name, Description, LeadTimeDays, IsActive) VALUES (@galletas, N'Galleta de avena', N'Con pasas', 0, 1); SET @product = SCOPE_IDENTITY();
            INSERT dbo.ProductImages (IDProduct, Url, SortOrder, IsPrimary) VALUES (@product, N'/img/avena.jpg', 0, 0);
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, ReservedStock, UnitsPerPack, IsActive) VALUES (@product, N'GA-1', 3.50, 54, 4, 1, 1); SET @oats = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, UnitsPerPack, IDStockVariant, IsActive) VALUES (@product, N'GA-6', 20.00, 6, @oats, 1);
            INSERT dbo.Variants (IDProduct, SKU, Price, UnitsPerPack, IDStockVariant, IsActive) VALUES (@product, N'GA-12', 36.00, 12, @oats, 1);

            -- Pan dulce: sin descripción, sin imágenes y sin existencia
            INSERT dbo.Products (IDCategory, Name, LeadTimeDays, IsActive) VALUES (@galletas, N'Pan dulce 100% casero', 0, 1); SET @product = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, IsActive) VALUES (@product, N'PD-1', 5.00, 0, 1);

            -- El público no ve un producto desactivado ni uno sin variantes activas
            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (@pasteles, N'Pastel retirado', 0); SET @product = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, IsActive) VALUES (@product, N'PR-1', 80.00, 5, 1);
            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (@pasteles, N'Pastel sin presentaciones', 1); SET @product = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, IsActive) VALUES (@product, N'PS-1', 70.00, 5, 0);

            -- Una categoría activa cuyo padre está desactivado
            INSERT dbo.Products (IDCategory, Name, Description, LeadTimeDays, IsActive) VALUES (@navidad, N'Cupcake navideño', N'Con glaseado', 1, 1); SET @product = SCOPE_IDENTITY();
            INSERT dbo.ProductImages (IDProduct, Url, SortOrder, IsPrimary) VALUES (@product, N'/img/cupcake.jpg', 0, 1);
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock, IsActive) VALUES (@product, N'CN-1', 12.00, 20, 1);
            """);
        // cspell:enable
    }

    public async Task<int> CategoryId(string name) =>
        Convert.ToInt32((await database.QueryAsync("SELECT IDCategory FROM dbo.Categories WHERE Name = @name", ("@name", name)))[0]["IDCategory"], CultureInfo.InvariantCulture);

    public async Task<int> ProductId(string name) =>
        Convert.ToInt32((await database.QueryAsync("SELECT IDProduct FROM dbo.Products WHERE Name = @name", ("@name", name)))[0]["IDProduct"], CultureInfo.InvariantCulture);
}
