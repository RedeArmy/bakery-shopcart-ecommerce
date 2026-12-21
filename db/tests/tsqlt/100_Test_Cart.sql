/* =====================================================================
   Objeto   : Test_Cart (clase de pruebas tSQLt)
   Version  : 1.0.0
   Cambio   : Lectura del carrito (SP_Cart_Get, que sigue en la base para el cobro), totales y precio vigente. Las líneas y la fusión son de .NET
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Cart';
GO

CREATE PROCEDURE Test_Cart.SetUp
AS
BEGIN
    EXEC Test_Shop.CreateStore;
END;
GO

-- Lectura ------------------------------------------------------------------------------------

CREATE PROCEDURE Test_Cart.[test a customer without a cart gets an empty cart and nothing is created]
AS
BEGIN
    DECLARE @Ana INT = Test_Shop.UserId(N'ana@shopcart.test');
    CREATE TABLE #Cart (IDCart INT, CouponCode NVARCHAR(30), CouponReason VARCHAR(20), Subtotal NVARCHAR(25), Discount NVARCHAR(25),
                        Total NVARCHAR(25), Vat NVARCHAR(25), TaxableBase NVARCHAR(25), ItemCount INT, HasUnavailableLines BIT, Lines NVARCHAR(MAX));
    INSERT INTO #Cart EXEC dbo.SP_Cart_Get @IDUser = @Ana;

    DECLARE @Rows INT = (SELECT COUNT(*) FROM #Cart);
    DECLARE @IDCart INT = (SELECT IDCart FROM #Cart);
    DECLARE @Total NVARCHAR(25) = (SELECT Total FROM #Cart);
    DECLARE @Lines NVARCHAR(MAX) = (SELECT Lines FROM #Cart);
    DECLARE @Carts INT = (SELECT COUNT(*) FROM dbo.Carts);

    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Rows;
    EXEC tSQLt.AssertEquals @Expected = NULL, @Actual = @IDCart;
    EXEC tSQLt.AssertEqualsString @Expected = N'0.00', @Actual = @Total;
    EXEC tSQLt.AssertEqualsString @Expected = N'[]', @Actual = @Lines;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Carts;
END;
GO

CREATE PROCEDURE Test_Cart.[test the cart needs exactly one of the user and the guest token]
AS
BEGIN
    DECLARE @Ana INT = Test_Shop.UserId(N'ana@shopcart.test');
    DECLARE @NoneError INT = 0, @BothError INT = 0;
    BEGIN TRY EXEC dbo.SP_Cart_Get; END TRY BEGIN CATCH SET @NoneError = ERROR_NUMBER(); END CATCH;
    BEGIN TRY EXEC dbo.SP_Cart_Get @IDUser = @Ana, @GuestToken = '11111111-1111-1111-1111-111111111111'; END TRY BEGIN CATCH SET @BothError = ERROR_NUMBER(); END CATCH;

    EXEC tSQLt.AssertEquals @Expected = 50400, @Actual = @NoneError;
    EXEC tSQLt.AssertEquals @Expected = 50400, @Actual = @BothError;
END;
GO

-- Escritura ----------------------------------------------------------------------------------


-- ADR-0013: repetir la solicitud no cambia el resultado y la cantidad se fija, no se suma

-- RF-04: no se puede agregar más cantidad que la existencia disponible (10 unidades por variante en el fixture)

-- Lo que otro cliente tiene reservado ya no está disponible para este

-- Las unidades que reservó el propio carrito no cuentan contra él: repetir la cantidad reservada sigue siendo válido

-- Si la existencia bajó por debajo de lo que había en el carrito, bajar la cantidad sigue permitido

-- Anti-IDOR: quitar la línea de otra persona no la toca, porque el carrito se busca por el usuario del token

-- Totales ------------------------------------------------------------------------------------

-- El ejemplo numérico del diseño: A 145.00 + B 45.00 + C 55.45 = 245.45. No hay envío: el total es el subtotal
CREATE PROCEDURE Test_Cart.[test the cart totals of the design example without a coupon]
AS
BEGIN
    DECLARE @Ana INT = Test_Shop.UserId(N'ana@shopcart.test');
    DECLARE @IDCart INT;
    DECLARE @A INT = Test_Shop.VariantId(N'A-CAKE'), @B INT = Test_Shop.VariantId(N'B-COOKIE'), @C INT = Test_Shop.VariantId(N'C-CUPCAKE');
    EXEC Test_Shop.PutLine @IDUser = @Ana, @IDVariant = @A, @Quantity = 1, @IDCart = @IDCart OUTPUT;
    EXEC Test_Shop.PutLine @IDUser = @Ana, @IDVariant = @B, @Quantity = 1, @IDCart = @IDCart OUTPUT;
    EXEC Test_Shop.PutLine @IDUser = @Ana, @IDVariant = @C, @Quantity = 1, @IDCart = @IDCart OUTPUT;

    CREATE TABLE #Cart (IDCart INT, CouponCode NVARCHAR(30), CouponReason VARCHAR(20), Subtotal NVARCHAR(25), Discount NVARCHAR(25),
                        Total NVARCHAR(25), Vat NVARCHAR(25), TaxableBase NVARCHAR(25), ItemCount INT, HasUnavailableLines BIT, Lines NVARCHAR(MAX));
    INSERT INTO #Cart EXEC dbo.SP_Cart_Get @IDUser = @Ana;

    DECLARE @Subtotal NVARCHAR(25) = (SELECT Subtotal FROM #Cart);
    DECLARE @Discount NVARCHAR(25) = (SELECT Discount FROM #Cart);
    DECLARE @Total NVARCHAR(25) = (SELECT Total FROM #Cart);
    DECLARE @Items INT = (SELECT ItemCount FROM #Cart);
    EXEC tSQLt.AssertEqualsString @Expected = N'245.45', @Actual = @Subtotal;
    EXEC tSQLt.AssertEqualsString @Expected = N'0.00', @Actual = @Discount;
    EXEC tSQLt.AssertEqualsString @Expected = N'245.45', @Actual = @Total;
    EXEC tSQLt.AssertEquals @Expected = 3, @Actual = @Items;
END;
GO

CREATE PROCEDURE Test_Cart.[test no shipping is added whatever the subtotal]
AS
BEGIN
    DECLARE @Ana INT = Test_Shop.UserId(N'ana@shopcart.test');
    DECLARE @IDCart INT;
    DECLARE @Cookie INT = Test_Shop.VariantId(N'B-COOKIE'), @Wedding INT = Test_Shop.VariantId(N'W-WEDDING');
    EXEC Test_Shop.PutLine @IDUser = @Ana, @IDVariant = @Cookie, @Quantity = 1, @IDCart = @IDCart OUTPUT;
    CREATE TABLE #Cart (IDCart INT, CouponCode NVARCHAR(30), CouponReason VARCHAR(20), Subtotal NVARCHAR(25), Discount NVARCHAR(25),
                        Total NVARCHAR(25), Vat NVARCHAR(25), TaxableBase NVARCHAR(25), ItemCount INT, HasUnavailableLines BIT, Lines NVARCHAR(MAX));

    INSERT INTO #Cart EXEC dbo.SP_Cart_Get @IDUser = @Ana;
    DECLARE @SmallTotal NVARCHAR(25) = (SELECT Total FROM #Cart);
    DELETE FROM #Cart;
    EXEC Test_Shop.PutLine @IDUser = @Ana, @IDVariant = @Wedding, @Quantity = 1, @IDCart = @IDCart OUTPUT;
    INSERT INTO #Cart EXEC dbo.SP_Cart_Get @IDUser = @Ana;
    DECLARE @LargeTotal NVARCHAR(25) = (SELECT Total FROM #Cart);

    EXEC tSQLt.AssertEqualsString @Expected = N'45.00', @Actual = @SmallTotal;
    EXEC tSQLt.AssertEqualsString @Expected = N'545.00', @Actual = @LargeTotal;
END;
GO

CREATE PROCEDURE Test_Cart.[test the cart lines carry prices as text availability and the unavailable flag]
AS
BEGIN
    DECLARE @Ana INT = Test_Shop.UserId(N'ana@shopcart.test');
    DECLARE @IDCart INT;
    DECLARE @A INT = Test_Shop.VariantId(N'A-CAKE');
    EXEC Test_Shop.PutLine @IDUser = @Ana, @IDVariant = @A, @Quantity = 2, @IDCart = @IDCart OUTPUT;
    CREATE TABLE #Cart (IDCart INT, CouponCode NVARCHAR(30), CouponReason VARCHAR(20), Subtotal NVARCHAR(25), Discount NVARCHAR(25),
                        Total NVARCHAR(25), Vat NVARCHAR(25), TaxableBase NVARCHAR(25), ItemCount INT, HasUnavailableLines BIT, Lines NVARCHAR(MAX));

    INSERT INTO #Cart EXEC dbo.SP_Cart_Get @IDUser = @Ana;
    DECLARE @Lines NVARCHAR(MAX) = (SELECT Lines FROM #Cart);
    DECLARE @UnitPrice NVARCHAR(25) = JSON_VALUE(@Lines, '$[0].UnitPrice');
    DECLARE @LineTotal NVARCHAR(25) = JSON_VALUE(@Lines, '$[0].LineTotal');
    DECLARE @Available INT = CAST(JSON_VALUE(@Lines, '$[0].Available') AS INT);
    DECLARE @Flag1 INT = (SELECT CAST(HasUnavailableLines AS INT) FROM #Cart);
    DELETE FROM #Cart;

    UPDATE dbo.Variants SET OnHandStock = 1 WHERE IDVariant = @A;
    INSERT INTO #Cart EXEC dbo.SP_Cart_Get @IDUser = @Ana;
    DECLARE @Flag2 INT = (SELECT CAST(HasUnavailableLines AS INT) FROM #Cart);

    EXEC tSQLt.AssertEqualsString @Expected = N'145.00', @Actual = @UnitPrice;
    EXEC tSQLt.AssertEqualsString @Expected = N'290.00', @Actual = @LineTotal;
    EXEC tSQLt.AssertEquals @Expected = 10, @Actual = @Available;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Flag1;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Flag2;
END;
GO

CREATE PROCEDURE Test_Cart.[test the cart totals function returns nothing for a cart that does not exist]
AS
BEGIN
    DECLARE @Rows INT = (SELECT COUNT(*) FROM dbo.FU_Cart_Totals(-1, SYSUTCDATETIME()));
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Rows;
END;
GO

CREATE PROCEDURE Test_Cart.[test cents are written as text with two decimals]
AS
BEGIN
    DECLARE @Zero NVARCHAR(25) = (SELECT Text FROM dbo.FU_Money_CentsToText(0));
    DECLARE @Small NVARCHAR(25) = (SELECT Text FROM dbo.FU_Money_CentsToText(5));
    DECLARE @Normal NVARCHAR(25) = (SELECT Text FROM dbo.FU_Money_CentsToText(24591));
    DECLARE @Large NVARCHAR(25) = (SELECT Text FROM dbo.FU_Money_CentsToText(999999999999999));
    EXEC tSQLt.AssertEqualsString @Expected = N'0.00', @Actual = @Zero;
    EXEC tSQLt.AssertEqualsString @Expected = N'0.05', @Actual = @Small;
    EXEC tSQLt.AssertEqualsString @Expected = N'245.91', @Actual = @Normal;
    EXEC tSQLt.AssertEqualsString @Expected = N'9999999999999.99', @Actual = @Large;
END;
GO

CREATE PROCEDURE Test_Cart.[test the current price function gives cents and whether the variant can be bought]
AS
BEGIN
    DECLARE @C INT = Test_Shop.VariantId(N'C-CUPCAKE');
    DECLARE @Cents BIGINT = (SELECT PriceCents FROM dbo.FU_Catalogue_CurrentPrice(@C));
    DECLARE @Before INT = (SELECT CAST(IsAvailable AS INT) FROM dbo.FU_Catalogue_CurrentPrice(@C));
    UPDATE dbo.Products SET IsActive = 0 WHERE Name = N'Velvet cupcakes';
    DECLARE @After INT = (SELECT CAST(IsAvailable AS INT) FROM dbo.FU_Catalogue_CurrentPrice(@C));
    EXEC tSQLt.AssertEquals @Expected = 5545, @Actual = @Cents;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Before;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @After;
END;
GO

-- Reserva ------------------------------------------------------------------------------------

-- La reserva describe el carrito tal como estaba: si el cliente lo cambia, deja de valer y sus unidades se devuelven

-- Fusión -------------------------------------------------------------------------------------

