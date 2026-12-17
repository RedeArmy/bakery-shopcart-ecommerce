/* =====================================================================
   Objeto   : Test_Catalogue (clase de pruebas tSQLt)
   Version  : 1.1.0
   Cambio   : Categorías, productos y variantes: reglas, permisos, bitácora y búsqueda
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Catalogue';
GO

-- Un administrador y un cliente; "Cakes" con la hija "Wedding cakes"; un pastel con dos variantes (5 y 0 disponibles)
-- y un pastel de bodas con una variante (2 disponibles). Se insertan filas directas, no con los procedimientos, para
-- que las pruebas de cada procedimiento no dependan de los demás.
CREATE PROCEDURE Test_Catalogue.SetUp
AS
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 1) INSERT INTO dbo.Roles (IDRole, Name) VALUES (1, N'Customer');
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 3) INSERT INTO dbo.Roles (IDRole, Name) VALUES (3, N'Administrator');

    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
    VALUES (3, N'admin@shopcart.test', N'not-a-real-hash', N'Test Admin'),
           (1, N'customer@shopcart.test', N'not-a-real-hash', N'Test Customer');

    INSERT INTO dbo.Categories (Name) VALUES (N'Cakes');
    INSERT INTO dbo.Categories (Name, IDParentCategory) SELECT N'Wedding cakes', IDCategory FROM dbo.Categories WHERE Name = N'Cakes';

    INSERT INTO dbo.Products (IDCategory, Name, Description, LeadTimeDays)
    SELECT IDCategory, N'Chocolate cake', N'Moist chocolate sponge', 1 FROM dbo.Categories WHERE Name = N'Cakes';
    INSERT INTO dbo.Products (IDCategory, Name, Description, LeadTimeDays)
    SELECT IDCategory, N'Wedding tier', N'Three tiers', 7 FROM dbo.Categories WHERE Name = N'Wedding cakes';

    INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock)
    SELECT IDProduct, N'CAKE-S', 100.00, 5 FROM dbo.Products WHERE Name = N'Chocolate cake';
    INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock)
    SELECT IDProduct, N'CAKE-L', 200.00, 0 FROM dbo.Products WHERE Name = N'Chocolate cake';
    INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock)
    SELECT IDProduct, N'WED-1', 500.00, 2 FROM dbo.Products WHERE Name = N'Wedding tier';

    INSERT INTO dbo.ProductImages (IDProduct, Url, SortOrder, IsPrimary)
    SELECT IDProduct, N'/img/cake-2.jpg', 2, 0 FROM dbo.Products WHERE Name = N'Chocolate cake';
    INSERT INTO dbo.ProductImages (IDProduct, Url, SortOrder, IsPrimary)
    SELECT IDProduct, N'/img/cake-1.jpg', 1, 1 FROM dbo.Products WHERE Name = N'Chocolate cake';
END;
GO

-- Categorías --------------------------------------------------------------------------------

CREATE PROCEDURE Test_Catalogue.[test creating a category stores it trimmed and leaves an audit entry]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDCategory INT;
    EXEC dbo.SP_Categories_Create @IDActor = @IDAdmin, @Name = N'  Cupcakes ', @IDCategory = @IDCategory OUTPUT;

    DECLARE @Name NVARCHAR(80) = (SELECT Name FROM dbo.Categories WHERE IDCategory = @IDCategory);
    DECLARE @Audit INT = (SELECT COUNT(*) FROM dbo.AuditLog WHERE Module = N'Categories' AND Action = N'Create'
                          AND EntityKey = CAST(@IDCategory AS NVARCHAR(40)) AND IDUser = @IDAdmin);
    EXEC tSQLt.AssertEqualsString @Expected = N'Cupcakes', @Actual = @Name;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Audit;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a category can be created under an active parent]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDParent INT = (SELECT IDCategory FROM dbo.Categories WHERE Name = N'Cakes');
    DECLARE @IDCategory INT;
    EXEC dbo.SP_Categories_Create @IDActor = @IDAdmin, @Name = N'Birthday cakes', @IDParentCategory = @IDParent, @IDCategory = @IDCategory OUTPUT;

    DECLARE @Linked INT = (SELECT COUNT(*) FROM dbo.Categories WHERE IDCategory = @IDCategory AND IDParentCategory = @IDParent);
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Linked;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a category name is unique whatever its case]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDCategory INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%already exists%', @ExpectedErrorNumber = 50409;
    EXEC dbo.SP_Categories_Create @IDActor = @IDAdmin, @Name = N'CAKES', @IDCategory = @IDCategory OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a customer cannot create a category]
AS
BEGIN
    DECLARE @IDCustomer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'customer@shopcart.test');
    DECLARE @IDCategory INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%administrator%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Categories_Create @IDActor = @IDCustomer, @Name = N'Pies', @IDCategory = @IDCategory OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a category under an unknown parent answers not found]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDCategory INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%Parent category not found%', @ExpectedErrorNumber = 50404;
    EXEC dbo.SP_Categories_Create @IDActor = @IDAdmin, @Name = N'Pies', @IDParentCategory = -1, @IDCategory = @IDCategory OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a category without a name is rejected]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDCategory INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%required%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Categories_Create @IDActor = @IDAdmin, @Name = N'   ', @IDCategory = @IDCategory OUTPUT;
END;
GO

-- Un árbol sin ciclos: ni la propia categoría ni una descendiente puede ser su padre
-- Productos ---------------------------------------------------------------------------------

CREATE PROCEDURE Test_Catalogue.[test creating a product stores it and leaves an audit entry]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDCategory INT = (SELECT IDCategory FROM dbo.Categories WHERE Name = N'Cakes');
    DECLARE @IDProduct INT;
    EXEC dbo.SP_Products_Create @IDActor = @IDAdmin, @IDCategory = @IDCategory, @Name = N' Fruit tart ', @LeadTimeDays = 2, @IDProduct = @IDProduct OUTPUT;

    DECLARE @Name NVARCHAR(150) = (SELECT Name FROM dbo.Products WHERE IDProduct = @IDProduct);
    DECLARE @Lead INT = (SELECT LeadTimeDays FROM dbo.Products WHERE IDProduct = @IDProduct);
    DECLARE @Audit INT = (SELECT COUNT(*) FROM dbo.AuditLog WHERE Module = N'Products' AND EntityName = N'Product' AND Action = N'Create'
                          AND EntityKey = CAST(@IDProduct AS NVARCHAR(40)));
    EXEC tSQLt.AssertEqualsString @Expected = N'Fruit tart', @Actual = @Name;
    EXEC tSQLt.AssertEquals @Expected = 2, @Actual = @Lead;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Audit;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a product cannot go into an inactive category]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDCategory INT = (SELECT IDCategory FROM dbo.Categories WHERE Name = N'Cakes');
    DECLARE @IDProduct INT;
    UPDATE dbo.Categories SET IsActive = 0 WHERE IDCategory = @IDCategory;

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%Category not found%', @ExpectedErrorNumber = 50404;
    EXEC dbo.SP_Products_Create @IDActor = @IDAdmin, @IDCategory = @IDCategory, @Name = N'Flan', @IDProduct = @IDProduct OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a customer cannot create a product]
AS
BEGIN
    DECLARE @IDCustomer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'customer@shopcart.test');
    DECLARE @IDCategory INT = (SELECT IDCategory FROM dbo.Categories WHERE Name = N'Cakes');
    DECLARE @IDProduct INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%administrator%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Products_Create @IDActor = @IDCustomer, @IDCategory = @IDCategory, @Name = N'Flan', @IDProduct = @IDProduct OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a product without a name is rejected]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDCategory INT = (SELECT IDCategory FROM dbo.Categories WHERE Name = N'Cakes');
    DECLARE @IDProduct INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%required%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Products_Create @IDActor = @IDAdmin, @IDCategory = @IDCategory, @Name = N'', @IDProduct = @IDProduct OUTPUT;
END;
GO

-- Un producto desactivado ya no puede reservarse: la reserva solo mira la variante
CREATE PROCEDURE Test_Catalogue.[test a deactivated product can no longer be reserved]
AS
BEGIN
    DECLARE @IDCustomer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'customer@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @IDVariant INT = (SELECT IDVariant FROM dbo.Variants WHERE SKU = N'CAKE-S');
    INSERT INTO dbo.Carts (IDUser, Status) VALUES (@IDCustomer, N'Active');
    DECLARE @IDCart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = @IDCustomer);
    INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity) VALUES (@IDCart, @IDVariant, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.Configuration WHERE SettingKey = N'ReservationMinutes')
        INSERT INTO dbo.Configuration (SettingKey, SettingValue) VALUES (N'ReservationMinutes', N'15');
    UPDATE dbo.Products SET IsActive = 0 WHERE IDProduct = @IDProduct;
    UPDATE dbo.Variants SET IsActive = 0 WHERE IDProduct = @IDProduct;

    DECLARE @IDReservation INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%no longer available%', @ExpectedErrorNumber = 50409;
    EXEC dbo.SP_Inventory_ReserveStock @IDUser = @IDCustomer, @IDCart = @IDCart, @IDReservation = @IDReservation OUTPUT;
END;
GO

-- Variantes ---------------------------------------------------------------------------------

CREATE PROCEDURE Test_Catalogue.[test creating a variant starts it without stock and records the audit entry]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @IDVariant INT;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = @IDProduct, @SKU = N' CAKE-XL ', @Price = 350.50,
         @Attributes = N'[{"name":"Size","value":"Extra large"}]', @IDVariant = @IDVariant OUTPUT;

    DECLARE @OnHand INT = (SELECT OnHandStock FROM dbo.Variants WHERE IDVariant = @IDVariant);
    DECLARE @SKU NVARCHAR(40) = (SELECT SKU FROM dbo.Variants WHERE IDVariant = @IDVariant);
    DECLARE @Attribute NVARCHAR(60) = (SELECT va.Value FROM dbo.VariantAttributes AS va JOIN dbo.Attributes AS a ON a.IDAttribute = va.IDAttribute
                                       WHERE va.IDVariant = @IDVariant AND a.Name = N'Size');
    DECLARE @NewValue NVARCHAR(MAX) = (SELECT NewValue FROM dbo.AuditLog WHERE Module = N'Products' AND EntityName = N'Variant' AND Action = N'Create'
                                       AND EntityKey = CAST(@IDVariant AS NVARCHAR(40)));
    DECLARE @AuditedPrice NVARCHAR(20) = JSON_VALUE(@NewValue, '$.Price');

    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @OnHand;
    EXEC tSQLt.AssertEqualsString @Expected = N'CAKE-XL', @Actual = @SKU;
    EXEC tSQLt.AssertEqualsString @Expected = N'Extra large', @Actual = @Attribute;
    EXEC tSQLt.AssertEqualsString @Expected = N'350.50', @Actual = @AuditedPrice;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a variant sku is unique whatever its case]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @IDVariant INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%SKU already exists%', @ExpectedErrorNumber = 50409;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = @IDProduct, @SKU = N'cake-s', @Price = 10.00, @IDVariant = @IDVariant OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a variant needs a price above zero]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @IDVariant INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%Price greater than zero%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = @IDProduct, @SKU = N'FREE', @Price = 0.00, @IDVariant = @IDVariant OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a variant cannot be added to an inactive product]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @IDVariant INT;
    UPDATE dbo.Products SET IsActive = 0 WHERE IDProduct = @IDProduct;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%inactive product%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = @IDProduct, @SKU = N'LATE', @Price = 10.00, @IDVariant = @IDVariant OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a variant of an unknown product answers not found]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDVariant INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%Product not found%', @ExpectedErrorNumber = 50404;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = -1, @SKU = N'GHOST', @Price = 10.00, @IDVariant = @IDVariant OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a customer cannot create a variant]
AS
BEGIN
    DECLARE @IDCustomer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'customer@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @IDVariant INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%administrator%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Variants_Create @IDActor = @IDCustomer, @IDProduct = @IDProduct, @SKU = N'HACK', @Price = 10.00, @IDVariant = @IDVariant OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test attributes that are not a JSON array are rejected]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @IDVariant INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%JSON array%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = @IDProduct, @SKU = N'BAD-1', @Price = 10.00,
         @Attributes = N'{"name":"Size","value":"Large"}', @IDVariant = @IDVariant OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test a repeated attribute name is rejected]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @IDVariant INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%cannot be repeated%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = @IDProduct, @SKU = N'BAD-2', @Price = 10.00,
         @Attributes = N'[{"name":"Size","value":"S"},{"name":"size","value":"L"}]', @IDVariant = @IDVariant OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test an attribute without a value is rejected]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @IDVariant INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%needs a name%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = @IDProduct, @SKU = N'BAD-3', @Price = 10.00,
         @Attributes = N'[{"name":"Size"}]', @IDVariant = @IDVariant OUTPUT;
END;
GO

CREATE PROCEDURE Test_Catalogue.[test attribute names are shared between variants]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDProduct INT = (SELECT IDProduct FROM dbo.Products WHERE Name = N'Chocolate cake');
    DECLARE @First INT, @Second INT;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = @IDProduct, @SKU = N'SH-1', @Price = 10.00,
         @Attributes = N'[{"name":"Flavour","value":"Vanilla"}]', @IDVariant = @First OUTPUT;
    EXEC dbo.SP_Variants_Create @IDActor = @IDAdmin, @IDProduct = @IDProduct, @SKU = N'SH-2', @Price = 10.00,
         @Attributes = N'[{"name":"FLAVOUR","value":"Mocha"}]', @IDVariant = @Second OUTPUT;

    DECLARE @Names INT = (SELECT COUNT(*) FROM dbo.Attributes WHERE Name = N'Flavour');
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Names;
END;
GO

-- NULL deja los atributos intactos, [] los borra y una lista nueva los reemplaza
-- Precio ------------------------------------------------------------------------------------

-- La función que protege todas las escrituras del catálogo
CREATE PROCEDURE Test_Catalogue.[test only an active administrator passes the administrator check]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDCustomer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'customer@shopcart.test');
    DECLARE @Admin INT = (SELECT COUNT(*) FROM dbo.FU_Users_ActiveAdministrator(@IDAdmin));
    DECLARE @Customer INT = (SELECT COUNT(*) FROM dbo.FU_Users_ActiveAdministrator(@IDCustomer));
    UPDATE dbo.Users SET IsActive = 0 WHERE IDUser = @IDAdmin;
    DECLARE @Disabled INT = (SELECT COUNT(*) FROM dbo.FU_Users_ActiveAdministrator(@IDAdmin));

    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Admin;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Customer;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Disabled;
END;
GO

-- El ayudante interno que reemplaza los atributos, probado directamente además de a través de Create y Update
CREATE PROCEDURE Test_Catalogue.[test the attribute helper replaces the attributes of a variant]
AS
BEGIN
    DECLARE @IDVariant INT = (SELECT IDVariant FROM dbo.Variants WHERE SKU = N'CAKE-S');

    EXEC dbo.SP_Variants_SetAttributes @IDVariant = @IDVariant, @Attributes = N'[{"name":"Size","value":"S"},{"name":"Flavour","value":"Mocha"}]';
    DECLARE @Two INT = (SELECT COUNT(*) FROM dbo.VariantAttributes WHERE IDVariant = @IDVariant);
    EXEC dbo.SP_Variants_SetAttributes @IDVariant = @IDVariant, @Attributes = N'[{"name":"Size","value":"M"}]';
    DECLARE @One INT = (SELECT COUNT(*) FROM dbo.VariantAttributes WHERE IDVariant = @IDVariant);
    EXEC dbo.SP_Variants_SetAttributes @IDVariant = @IDVariant, @Attributes = NULL;
    DECLARE @Untouched INT = (SELECT COUNT(*) FROM dbo.VariantAttributes WHERE IDVariant = @IDVariant);

    EXEC tSQLt.AssertEquals @Expected = 2, @Actual = @Two;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @One;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Untouched;
END;
GO
