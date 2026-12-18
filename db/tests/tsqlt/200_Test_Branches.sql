/* =====================================================================
   Objeto   : Test_Branches y Test_PickupOrders (clases de pruebas tSQLt)
   Version  : 1.2.0
   Cambio   : Mantenimiento de sucursales, recogida en sucursal en el pedido y fecha de entrega definida por el sistema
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

-- La fecha que define el sistema -------------------------------------------------------------

CREATE PROCEDURE Test_Branches.[test the estimated date is the first one that leaves time to pay by deposit]
AS
BEGIN
    -- 06:00 en Guatemala: hoy ya no hay tiempo, mañana sí
    DECLARE @Morning DATE = (SELECT EstimatedDate FROM dbo.FU_Checkout_EstimatedDeliveryDate(0, '2030-06-01T12:00:00'));
    -- 23:00 en Guatemala: a las 00:00 de mañana solo queda una hora, así que pasa al día siguiente
    DECLARE @Night DATE = (SELECT EstimatedDate FROM dbo.FU_Checkout_EstimatedDeliveryDate(0, '2030-06-02T05:00:00'));
    -- Un producto que pide dos días de anticipación empuja la fecha otros dos días
    DECLARE @WithLead DATE = (SELECT EstimatedDate FROM dbo.FU_Checkout_EstimatedDeliveryDate(2, '2030-06-01T12:00:00'));

    EXEC tSQLt.AssertEqualsString @Expected = N'2030-06-02', @Actual = @Morning;
    EXEC tSQLt.AssertEqualsString @Expected = N'2030-06-03', @Actual = @Night;
    EXEC tSQLt.AssertEqualsString @Expected = N'2030-06-04', @Actual = @WithLead;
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
    EXEC dbo.SP_Cart_SetItemQuantity @IDUser = @IDUser, @IDVariant = @Cookie, @Quantity = 2, @Now = '2030-06-01T12:00:00', @IDCart = @IDCart OUTPUT;
    EXEC dbo.SP_Inventory_ReserveStock @IDUser = @IDUser, @IDCart = @IDCart, @Now = '2030-06-01T12:00:00', @IDReservation = @IDReservation OUTPUT;
    INSERT INTO dbo.Branches (Name, Line1, Municipality, Department) VALUES (N'Centro', N'6a avenida 10-20', N'Guatemala', N'Guatemala');
    SET @IDBranch = SCOPE_IDENTITY();
END;
GO

CREATE PROCEDURE Test_PickupOrders.[test a pickup order keeps the branch and has no delivery address]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');

    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-pickup-1', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    DECLARE @Type NVARCHAR(10) = (SELECT FulfilmentType FROM dbo.Orders WHERE IDOrder = @IDOrder);
    DECLARE @Name NVARCHAR(80) = (SELECT PickupBranchName FROM dbo.Orders WHERE IDOrder = @IDOrder);
    DECLARE @Address NVARCHAR(300) = (SELECT PickupBranchAddress FROM dbo.Orders WHERE IDOrder = @IDOrder);
    DECLARE @NoDelivery INT = (SELECT COUNT(*) FROM dbo.Orders WHERE IDOrder = @IDOrder AND DeliveryLine1 IS NULL AND DeliveryRecipient IS NULL);
    EXEC tSQLt.AssertEqualsString @Expected = N'Pickup', @Actual = @Type;
    EXEC tSQLt.AssertEqualsString @Expected = N'Centro', @Actual = @Name;
    EXEC tSQLt.AssertEqualsString @Expected = N'6a avenida 10-20, Guatemala, Guatemala', @Actual = @Address;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @NoDelivery;
END;
GO

CREATE PROCEDURE Test_PickupOrders.[test the system sets the date when the customer sends none]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');

    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-pickup-2', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    DECLARE @Date NVARCHAR(10) = (SELECT CONVERT(NVARCHAR(10), RequestedDeliveryDate, 23) FROM dbo.Orders WHERE IDOrder = @IDOrder);
    EXEC tSQLt.AssertEqualsString @Expected = N'2030-06-02', @Actual = @Date;
END;
GO

CREATE PROCEDURE Test_PickupOrders.[test editing the branch later does not change the order]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-pickup-3', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    UPDATE dbo.Branches SET Name = N'Centro renovado', Line1 = N'Otra calle', Municipality = N'Mixco' WHERE IDBranch = @Branch;

    DECLARE @Name NVARCHAR(80) = (SELECT PickupBranchName FROM dbo.Orders WHERE IDOrder = @IDOrder);
    EXEC tSQLt.AssertEqualsString @Expected = N'Centro', @Actual = @Name;
END;
GO

CREATE PROCEDURE Test_PickupOrders.[test a pickup needs a branch and no address]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank'), @Address INT = Test_Orders.AddressId(N'ana@shopcart.test');

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%needs a branch and no address%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch, @IDAddress = @Address,
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-pickup-5', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;
END;
GO

CREATE PROCEDURE Test_PickupOrders.[test a delivery still needs an address and no branch]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%needs an address and no branch%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @IDBranch = @Branch,
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-pickup-6', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;
END;
GO

CREATE PROCEDURE Test_PickupOrders.[test a deactivated branch cannot be chosen]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');
    UPDATE dbo.Branches SET IsActive = 0 WHERE IDBranch = @Branch;

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'Branch not found%', @ExpectedErrorNumber = 50404;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-pickup-7', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;
END;
GO

CREATE PROCEDURE Test_PickupOrders.[test the order table refuses a mix of delivery and pickup data]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-pickup-8', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%CK_Orders_Fulfilment%';
    UPDATE dbo.Orders SET DeliveryLine1 = N'Una calle' WHERE IDOrder = @IDOrder;
END;
GO

-- Notas de entrega ---------------------------------------------------------------------------

CREATE PROCEDURE Test_PickupOrders.[test a delivery keeps the trimmed notes and an empty note is stored as null]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3), @IDAddress INT;
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');
    EXEC Test_Shop.NewAddress @IDUser = @User, @IDAddress = @IDAddress OUTPUT;

    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @IDAddress = @IDAddress, @DeliveryNotes = N'  Ring twice  ',
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-notes-1', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    DECLARE @Notes NVARCHAR(300) = (SELECT DeliveryNotes FROM dbo.Orders WHERE IDOrder = @IDOrder);
    EXEC tSQLt.AssertEqualsString @Expected = N'Ring twice', @Actual = @Notes;
END;
GO

CREATE PROCEDURE Test_PickupOrders.[test a pickup order refuses delivery notes]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');

    EXEC tSQLt.ExpectException @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @DeliveryNotes = N'Ring twice', @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-notes-2',
         @Now = '2030-06-01T12:05:00', @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT,
         @PaymentExpiresAt = @Expires OUTPUT;
END;
GO
