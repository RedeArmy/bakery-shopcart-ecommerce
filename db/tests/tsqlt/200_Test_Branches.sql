/* =====================================================================
   Objeto   : Test_Branches y Test_PickupOrders (clases de pruebas tSQLt)
   Version  : 1.3.0
   Cambio   : Mantenimiento de sucursales y restricciones de un pedido de recogida; el pedido y su fecha los prueba el backend .NET
   Autor    : Equipo ShopCart   Fecha: 2026-11-07
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
-- cspell:disable
EXEC tSQLt.NewTestClass 'Test_Branches';
GO

CREATE PROCEDURE Test_Branches.SetUp
AS
BEGIN
    EXEC Test_Shop.CreateStore;
END;
GO

-- Mantenimiento ------------------------------------------------------------------------------

CREATE PROCEDURE Test_Branches.[test two active branches cannot share a name]
AS
BEGIN
    INSERT INTO dbo.Branches (Name, Line1, Municipality, Department) VALUES (N'Centro', N'Calle 1', N'Guatemala', N'Guatemala');

    EXEC tSQLt.ExpectException @ExpectedErrorNumber = 2601;
    INSERT INTO dbo.Branches (Name, Line1, Municipality, Department) VALUES (N'Centro', N'Calle 2', N'Mixco', N'Guatemala');
END;
GO

CREATE PROCEDURE Test_Branches.[test a deactivated branch frees its name for a new one]
AS
BEGIN
    INSERT INTO dbo.Branches (Name, Line1, Municipality, Department) VALUES (N'Centro', N'Calle 1', N'Guatemala', N'Guatemala');
    UPDATE dbo.Branches SET IsActive = 0 WHERE Name = N'Centro';
    INSERT INTO dbo.Branches (Name, Line1, Municipality, Department) VALUES (N'Centro', N'Calle 2', N'Mixco', N'Guatemala');

    DECLARE @Active INT = (SELECT COUNT(*) FROM dbo.Branches WHERE Name = N'Centro' AND IsActive = 1);
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Active;
END;
GO

-- Pedidos de recogida ------------------------------------------------------------------------
EXEC tSQLt.NewTestClass 'Test_PickupOrders';
GO

CREATE PROCEDURE Test_PickupOrders.SetUp
AS
BEGIN
    EXEC Test_Orders.SetUp;
END;
GO

-- Un cliente con un carrito reservado y una sucursal activa
CREATE PROCEDURE Test_PickupOrders.NewReservation @IDUser INT OUTPUT, @IDReservation INT OUTPUT, @IDBranch INT OUTPUT
AS
BEGIN
    DECLARE @IDCart INT, @Cookie INT = Test_Shop.VariantId(N'B-COOKIE');
    SET @IDUser = Test_Shop.UserId(N'ana@shopcart.test');
    EXEC Test_Shop.PutLine @IDUser = @IDUser, @IDVariant = @Cookie, @Quantity = 2, @Now = '2030-06-01T12:00:00', @IDCart = @IDCart OUTPUT;
    EXEC Test_Shop.HoldCart @IDUser = @IDUser, @IDCart = @IDCart, @Now = '2030-06-01T12:00:00', @IDReservation = @IDReservation OUTPUT;
    INSERT INTO dbo.Branches (Name, Line1, Municipality, Department) VALUES (N'Centro', N'6a avenida 10-20', N'Guatemala', N'Guatemala');
    SET @IDBranch = SCOPE_IDENTITY();
END;
GO

CREATE PROCEDURE Test_PickupOrders.[test the order table refuses a mix of delivery and pickup data]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT;
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');
    EXEC Test_Shop.SeedOrder @IDUser = @User, @IDReservation = @IDReservation, @IDPaymentMethod = 2, @Key = N'key-pickup-8', @IDBranch = @Branch, @IDBankAccount = @Bank,
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%CK_Orders_Fulfilment%';
    UPDATE dbo.Orders SET DeliveryLine1 = N'Una calle' WHERE IDOrder = @IDOrder;
END;
GO
