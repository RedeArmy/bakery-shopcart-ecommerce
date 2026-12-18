/* =====================================================================
   Objeto   : Test_PaymentMethods (clase de pruebas tSQLt)
   Version  : 1.1.0
   Cambio   : Mantenimiento de métodos de pago, efectivo solo en recogida y confirmación del cobro en sucursal
   Autor    : Equipo ShopCart   Fecha: 2026-11-07
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
-- cspell:disable
EXEC tSQLt.NewTestClass 'Test_PaymentMethods';
GO

CREATE PROCEDURE Test_PaymentMethods.SetUp
AS
BEGIN
    EXEC Test_Orders.SetUp;
END;
GO

-- Mantenimiento ------------------------------------------------------------------------------

CREATE PROCEDURE Test_PaymentMethods.[test the constraint refuses a cash method that applies to deliveries]
AS
BEGIN
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%CK_PaymentMethods_CashPickupOnly%';
    UPDATE dbo.PaymentMethods SET AppliesToDelivery = 1 WHERE Kind = N'Cash';
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test the customer list hides a deactivated method]
AS
BEGIN
    DECLARE @IDMethod TINYINT;
    EXEC Test_Shop.NewPaymentMethod @Kind = N'Deposit', @Title = N'Temporal', @IDPaymentMethod = @IDMethod OUTPUT;
    UPDATE dbo.PaymentMethods SET IsActive = 0 WHERE IDPaymentMethod = @IDMethod;

    CREATE TABLE #Listed (IDPaymentMethod TINYINT, Code NVARCHAR(30), Kind NVARCHAR(10), Title NVARCHAR(80), Description NVARCHAR(300), AppliesToDelivery BIT, AppliesToPickup BIT, IsActive BIT);
    INSERT INTO #Listed EXEC dbo.SP_PaymentMethods_List;
    DECLARE @Visible INT = (SELECT COUNT(*) FROM #Listed WHERE IDPaymentMethod = @IDMethod);
    DELETE FROM #Listed;
    INSERT INTO #Listed EXEC dbo.SP_PaymentMethods_List @IncludeInactive = 1;
    DECLARE @Managed INT = (SELECT COUNT(*) FROM #Listed WHERE IDPaymentMethod = @IDMethod AND IsActive = 0);

    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Visible;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Managed;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test the list for a delivery leaves out the cash methods]
AS
BEGIN
    DECLARE @Cash TINYINT, @Deposit TINYINT;
    EXEC Test_Shop.NewPaymentMethod @Kind = N'Cash', @Title = N'Efectivo', @IDPaymentMethod = @Cash OUTPUT;
    EXEC Test_Shop.NewPaymentMethod @Kind = N'Deposit', @Title = N'Depósito', @IDPaymentMethod = @Deposit OUTPUT;

    CREATE TABLE #Listed (IDPaymentMethod TINYINT, Code NVARCHAR(30), Kind NVARCHAR(10), Title NVARCHAR(80), Description NVARCHAR(300), AppliesToDelivery BIT, AppliesToPickup BIT, IsActive BIT);
    INSERT INTO #Listed EXEC dbo.SP_PaymentMethods_List @Fulfilment = N'Delivery';
    DECLARE @CashForDelivery INT = (SELECT COUNT(*) FROM #Listed WHERE IDPaymentMethod = @Cash);
    DECLARE @DepositForDelivery INT = (SELECT COUNT(*) FROM #Listed WHERE IDPaymentMethod = @Deposit);
    DELETE FROM #Listed;
    INSERT INTO #Listed EXEC dbo.SP_PaymentMethods_List @Fulfilment = N'Pickup';
    DECLARE @CashForPickup INT = (SELECT COUNT(*) FROM #Listed WHERE IDPaymentMethod = @Cash);

    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @CashForDelivery;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @DepositForDelivery;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @CashForPickup;
END;
GO

-- Pedidos --------------------------------------------------------------------------------------

CREATE PROCEDURE Test_PaymentMethods.[test a delivery cannot be paid with cash]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3), @IDAddress INT;
    DECLARE @Cash TINYINT;
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    EXEC Test_Shop.NewPaymentMethod @Kind = N'Cash', @Title = N'Efectivo', @IDPaymentMethod = @Cash OUTPUT;
    EXEC Test_Shop.NewAddress @IDUser = @User, @IDAddress = @IDAddress OUTPUT;

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%PAYMENT_METHOD_UNAVAILABLE%';
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @IDAddress = @IDAddress, @IDPaymentMethod = @Cash,
         @IdempotencyKey = N'key-cash-1', @Now = '2030-06-01T12:05:00', @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT,
         @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test a deactivated method cannot be used for an order]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    DECLARE @Cash TINYINT;
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    EXEC Test_Shop.NewPaymentMethod @Kind = N'Cash', @Title = N'Efectivo', @IDPaymentMethod = @Cash OUTPUT;
    UPDATE dbo.PaymentMethods SET IsActive = 0 WHERE IDPaymentMethod = @Cash;

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%PAYMENT_METHOD_UNAVAILABLE%';
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = @Cash, @IdempotencyKey = N'key-cash-2', @Now = '2030-06-01T12:05:00', @IDOrder = @IDOrder OUTPUT,
         @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test a pickup paid in cash has a pending payment with no deposit that lasts until the end of the estimated day]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    DECLARE @Cash TINYINT;
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    EXEC Test_Shop.NewPaymentMethod @Kind = N'Cash', @Title = N'Efectivo', @IDPaymentMethod = @Cash OUTPUT;

    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = @Cash, @IdempotencyKey = N'key-cash-3', @Now = '2030-06-01T12:05:00', @IDOrder = @IDOrder OUTPUT,
         @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    DECLARE @Pending INT = (SELECT COUNT(*) FROM dbo.Payments WHERE IDPayment = @IDPayment AND IDPaymentStatus = 1 AND IDPaymentMethod = @Cash);
    DECLARE @Deposits INT = (SELECT COUNT(*) FROM dbo.PaymentDeposits WHERE IDPayment = @IDPayment);
    -- El día estimado es el 2 de junio: vence cuando termina en Guatemala (UTC-6), es decir el 3 de junio a las 06:00 UTC
    DECLARE @Ends NVARCHAR(30) = CONVERT(NVARCHAR(30), @Expires, 126);

    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Pending;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Deposits;
    EXEC tSQLt.AssertEqualsString @Expected = N'2030-06-03T06:00:00', @Actual = @Ends;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test a deposit needs no bank account any more]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;

    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = 2, @IdempotencyKey = N'key-dep-1', @Now = '2030-06-01T12:05:00', @IDOrder = @IDOrder OUTPUT,
         @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    DECLARE @NoAccount INT = (SELECT COUNT(*) FROM dbo.PaymentDeposits WHERE IDPayment = @IDPayment AND IDBankAccount IS NULL);
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @NoAccount;
END;
GO

-- Cobro en sucursal ----------------------------------------------------------------------------

CREATE PROCEDURE Test_PaymentMethods.NewCashOrder @IDUser INT OUTPUT, @IDOrder INT OUTPUT, @IDPayment INT OUTPUT
AS
BEGIN
    DECLARE @IDReservation INT, @Branch INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    DECLARE @Cash TINYINT;
    EXEC Test_PickupOrders.NewReservation @IDUser = @IDUser OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    EXEC Test_Shop.NewPaymentMethod @Kind = N'Cash', @Title = N'Efectivo', @IDPaymentMethod = @Cash OUTPUT;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @IDUser, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = @Cash, @IdempotencyKey = N'key-cash-9', @Now = '2030-06-01T12:05:00', @IDOrder = @IDOrder OUTPUT,
         @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test an operator confirms the cash and the order is paid, and confirming again changes nothing]
AS
BEGIN
    DECLARE @User INT, @IDOrder INT, @IDPayment INT, @Outcome VARCHAR(30), @Again VARCHAR(30);
    DECLARE @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC Test_PaymentMethods.NewCashOrder @IDUser = @User OUTPUT, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;

    EXEC dbo.SP_Payments_ConfirmCash @IDActor = @Admin, @IDPayment = @IDPayment, @Now = '2030-06-02T15:00:00', @Outcome = @Outcome OUTPUT;
    EXEC dbo.SP_Payments_ConfirmCash @IDActor = @Admin, @IDPayment = @IDPayment, @Now = '2030-06-02T15:01:00', @Outcome = @Again OUTPUT;

    DECLARE @PaymentApproved INT = (SELECT COUNT(*) FROM dbo.Payments WHERE IDPayment = @IDPayment AND IDPaymentStatus = 3);
    DECLARE @OrderPaid INT = (SELECT COUNT(*) FROM dbo.Orders WHERE IDOrder = @IDOrder AND IDOrderStatus = 2);

    EXEC tSQLt.AssertEqualsString @Expected = 'Approved', @Actual = @Outcome;
    EXEC tSQLt.AssertEqualsString @Expected = 'AlreadyApproved', @Actual = @Again;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @PaymentApproved;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @OrderPaid;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test a customer cannot confirm a cash payment]
AS
BEGIN
    DECLARE @User INT, @IDOrder INT, @IDPayment INT, @Outcome VARCHAR(30);
    EXEC Test_PaymentMethods.NewCashOrder @IDUser = @User OUTPUT, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;

    EXEC tSQLt.ExpectException @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Payments_ConfirmCash @IDActor = @User, @IDPayment = @IDPayment, @Outcome = @Outcome OUTPUT;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test a deposit payment is not a cash payment]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3), @Outcome VARCHAR(30);
    DECLARE @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = 2, @IdempotencyKey = N'key-dep-2', @Now = '2030-06-01T12:05:00', @IDOrder = @IDOrder OUTPUT,
         @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    EXEC tSQLt.ExpectException @ExpectedErrorNumber = 50404;
    EXEC dbo.SP_Payments_ConfirmCash @IDActor = @Admin, @IDPayment = @IDPayment, @Outcome = @Outcome OUTPUT;
END;
GO

-- Lista de cobros en efectivo ---------------------------------------------------------------------

CREATE PROCEDURE Test_PaymentMethods.[test the pending cash payment is listed with its order number, branch and amount]
AS
BEGIN
    DECLARE @User INT, @IDOrder INT, @IDPayment INT;
    EXEC Test_PaymentMethods.NewCashOrder @IDUser = @User OUTPUT, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;

    CREATE TABLE #Cash (IDPayment INT, IDOrder INT, OrderNumber NVARCHAR(20), CustomerName NVARCHAR(120), CustomerEmail NVARCHAR(256), Amount VARCHAR(25),
                       IDPaymentStatus TINYINT, StatusName NVARCHAR(30), PickupBranchName NVARCHAR(80), RequestedDeliveryDate DATE,
                       ExpiresAt DATETIME2(3), CreatedAt DATETIME2(3), TotalCount INT);
    INSERT INTO #Cash EXEC dbo.SP_Payments_ListCash;

    DECLARE @Rows INT = (SELECT COUNT(*) FROM #Cash), @Listed INT = (SELECT IDPayment FROM #Cash), @Total INT = (SELECT TotalCount FROM #Cash);
    DECLARE @Number NVARCHAR(20) = (SELECT OrderNumber FROM dbo.Orders WHERE IDOrder = @IDOrder);
    DECLARE @Shown NVARCHAR(20) = (SELECT OrderNumber FROM #Cash);
    DECLARE @Amount VARCHAR(25) = CAST((SELECT Amount FROM dbo.Payments WHERE IDPayment = @IDPayment) AS VARCHAR(25));
    DECLARE @ShownAmount VARCHAR(25) = (SELECT Amount FROM #Cash);
    DECLARE @HasBranch INT = (SELECT COUNT(*) FROM #Cash WHERE PickupBranchName IS NOT NULL);

    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Rows;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Total;
    EXEC tSQLt.AssertEquals @Expected = @IDPayment, @Actual = @Listed;
    EXEC tSQLt.AssertEqualsString @Expected = @Number, @Actual = @Shown;
    EXEC tSQLt.AssertEqualsString @Expected = @Amount, @Actual = @ShownAmount;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @HasBranch;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test a deposit is not listed as a cash payment]
AS
BEGIN
    DECLARE @User INT, @IDReservation INT, @Branch INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_PickupOrders.NewReservation @IDUser = @User OUTPUT, @IDReservation = @IDReservation OUTPUT, @IDBranch = @Branch OUTPUT;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @User, @IDReservation = @IDReservation, @FulfilmentType = N'Pickup', @IDBranch = @Branch,
         @IDPaymentMethod = 2, @IdempotencyKey = N'key-dep-3', @Now = '2030-06-01T12:05:00', @IDOrder = @IDOrder OUTPUT,
         @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    CREATE TABLE #Cash (IDPayment INT, IDOrder INT, OrderNumber NVARCHAR(20), CustomerName NVARCHAR(120), CustomerEmail NVARCHAR(256), Amount VARCHAR(25),
                       IDPaymentStatus TINYINT, StatusName NVARCHAR(30), PickupBranchName NVARCHAR(80), RequestedDeliveryDate DATE,
                       ExpiresAt DATETIME2(3), CreatedAt DATETIME2(3), TotalCount INT);
    INSERT INTO #Cash EXEC dbo.SP_Payments_ListCash;

    DECLARE @Rows INT = (SELECT COUNT(*) FROM #Cash);
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Rows;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test the search finds a cash payment by order number and by email and leaves out the rest]
AS
BEGIN
    DECLARE @User INT, @IDOrder INT, @IDPayment INT;
    EXEC Test_PaymentMethods.NewCashOrder @IDUser = @User OUTPUT, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    DECLARE @Number NVARCHAR(20) = (SELECT OrderNumber FROM dbo.Orders WHERE IDOrder = @IDOrder);
    DECLARE @Email NVARCHAR(256) = (SELECT Email FROM dbo.Users WHERE IDUser = @User);

    CREATE TABLE #Cash (IDPayment INT, IDOrder INT, OrderNumber NVARCHAR(20), CustomerName NVARCHAR(120), CustomerEmail NVARCHAR(256), Amount VARCHAR(25),
                       IDPaymentStatus TINYINT, StatusName NVARCHAR(30), PickupBranchName NVARCHAR(80), RequestedDeliveryDate DATE,
                       ExpiresAt DATETIME2(3), CreatedAt DATETIME2(3), TotalCount INT);
    INSERT INTO #Cash EXEC dbo.SP_Payments_ListCash @Search = @Number;
    DECLARE @ByNumber INT = (SELECT COUNT(*) FROM #Cash);
    DELETE FROM #Cash;
    INSERT INTO #Cash EXEC dbo.SP_Payments_ListCash @Search = @Email;
    DECLARE @ByEmail INT = (SELECT COUNT(*) FROM #Cash);
    DELETE FROM #Cash;
    -- El texto es literal: un comodín no coincide con todo
    INSERT INTO #Cash EXEC dbo.SP_Payments_ListCash @Search = N'%';
    DECLARE @Wildcard INT = (SELECT COUNT(*) FROM #Cash);
    DELETE FROM #Cash;
    INSERT INTO #Cash EXEC dbo.SP_Payments_ListCash @Search = N'nobody-has-this-text';
    DECLARE @Unknown INT = (SELECT COUNT(*) FROM #Cash);

    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @ByNumber;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @ByEmail;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Wildcard;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Unknown;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test a confirmed cash payment leaves the pending list and shows in the collected history]
AS
BEGIN
    DECLARE @User INT, @IDOrder INT, @IDPayment INT, @Outcome VARCHAR(30);
    DECLARE @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC Test_PaymentMethods.NewCashOrder @IDUser = @User OUTPUT, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC dbo.SP_Payments_ConfirmCash @IDActor = @Admin, @IDPayment = @IDPayment, @Now = '2030-06-02T15:00:00', @Outcome = @Outcome OUTPUT;

    CREATE TABLE #Cash (IDPayment INT, IDOrder INT, OrderNumber NVARCHAR(20), CustomerName NVARCHAR(120), CustomerEmail NVARCHAR(256), Amount VARCHAR(25),
                       IDPaymentStatus TINYINT, StatusName NVARCHAR(30), PickupBranchName NVARCHAR(80), RequestedDeliveryDate DATE,
                       ExpiresAt DATETIME2(3), CreatedAt DATETIME2(3), TotalCount INT);
    INSERT INTO #Cash EXEC dbo.SP_Payments_ListCash;
    DECLARE @Pending INT = (SELECT COUNT(*) FROM #Cash);
    DELETE FROM #Cash;
    INSERT INTO #Cash EXEC dbo.SP_Payments_ListCash @IDPaymentStatus = 3;
    DECLARE @Collected INT = (SELECT COUNT(*) FROM #Cash WHERE IDPayment = @IDPayment);

    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Pending;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Collected;
END;
GO

CREATE PROCEDURE Test_PaymentMethods.[test the cash list refuses an invalid page size]
AS
BEGIN
    EXEC tSQLt.ExpectException @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Payments_ListCash @PageSize = 0;
END;
GO
