/* =====================================================================
   Objeto   : Test_Catalogue (clase de pruebas tSQLt)
   Version  : 1.2.0
   Cambio   : Lo que la base de datos sigue decidiendo del catálogo: la reserva y la comprobación de administrador
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Catalogue';
GO

-- Un administrador y un cliente; "Cakes" con la hija "Wedding cakes"; un pastel con dos variantes (5 y 0 disponibles)
-- y un pastel de bodas con una variante (2 disponibles). Se insertan filas directas porque el catálogo lo escribe el backend.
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

-- Un árbol sin ciclos: ni la propia categoría ni una descendiente puede ser su padre
-- Productos ---------------------------------------------------------------------------------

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
