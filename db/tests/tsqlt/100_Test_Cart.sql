/* =====================================================================
   Objeto   : Test_Cart (clase de pruebas tSQLt)
   Version  : 1.0.0
   Cambio   : Funciones de totales, dinero y precio vigente. La lectura del carrito, sus líneas y la fusión son de .NET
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
-- Funciones ----------------------------------------------------------------------------------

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
