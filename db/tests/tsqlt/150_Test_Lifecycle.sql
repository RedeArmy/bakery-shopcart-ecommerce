/* =====================================================================
   Objeto   : Test_Lifecycle (clase de pruebas tSQLt)
   Version  : 1.0.0
   Cambio   : Ciclo de vida del pedido: reembolsos y conciliación de importes
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023). Los pasos del pedido, la cancelación y las devoluciones los
              sirve el backend .NET y se prueban allí.
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Lifecycle';
GO

-- Todo lo del pago más las transiciones que usa el ciclo de vida y el tipo de movimiento de devolución
CREATE PROCEDURE Test_Lifecycle.SetUp
AS
BEGIN
    EXEC Test_Payments.SetUp;

    IF NOT EXISTS (SELECT 1 FROM dbo.InventoryMovementTypes WHERE IDInventoryMovementType = 4) INSERT INTO dbo.InventoryMovementTypes VALUES (4, N'Return');

    INSERT INTO dbo.OrderStatusTransitions (IDFromStatus, IDToStatus)
    SELECT t.F, t.T FROM (VALUES (2, 3), (2, 6), (3, 4), (3, 5), (3, 6), (4, 5), (5, 7), (5, 8), (7, 7), (7, 8)) AS t (F, T)
    WHERE NOT EXISTS (SELECT 1 FROM dbo.OrderStatusTransitions x WHERE x.IDFromStatus = t.F AND x.IDToStatus = t.T);
    INSERT INTO dbo.PaymentStatusTransitions (IDFromStatus, IDToStatus)
    SELECT t.F, t.T FROM (VALUES (3, 7)) AS t (F, T)
    WHERE NOT EXISTS (SELECT 1 FROM dbo.PaymentStatusTransitions x WHERE x.IDFromStatus = t.F AND x.IDToStatus = t.T);
END;
GO

-- Ayudas ------------------------------------------------------------------------------------

-- Crea un pedido de una sola variante con depósito (2) o tarjeta (1)
CREATE PROCEDURE Test_Lifecycle.Place
    @Email NVARCHAR(256), @SKU NVARCHAR(40), @Quantity INT, @Key NVARCHAR(64), @Method TINYINT, @IDOrder INT OUTPUT, @IDPayment INT OUTPUT
AS
BEGIN
    DECLARE @IDUser INT = Test_Shop.UserId(@Email), @Address INT = Test_Orders.AddressId(@Email);
    DECLARE @Bank INT = CASE WHEN @Method = 2 THEN Test_Orders.BankId(N'Test Bank') END;
    DECLARE @IDReservation INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_Orders.AddLine @Email = @Email, @SKU = @SKU, @Quantity = @Quantity;
    EXEC Test_Orders.Reserve @Email = @Email, @IDReservation = @IDReservation OUTPUT;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @IDUser, @IDReservation = @IDReservation, @IDAddress = @Address, @RequestedDeliveryDate = '2030-06-20',
         @IDPaymentMethod = @Method, @IdempotencyKey = @Key, @IDBankAccount = @Bank, @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;
END;
GO

-- Aprueba el pago por su monto exacto
CREATE PROCEDURE Test_Lifecycle.Pay @IDPayment INT
AS
BEGIN
    DECLARE @Operator INT = Test_Shop.UserId(N'operator@shopcart.test'), @Amount DECIMAL(18,2), @Outcome VARCHAR(20);
    SET @Amount = (SELECT Amount FROM dbo.Payments WHERE IDPayment = @IDPayment);
    EXEC dbo.SP_Payments_ConfirmPayment @IDPayment = @IDPayment, @ReceivedAmount = @Amount, @Source = N'Operator', @IDUser = @Operator,
         @Now = '2030-06-01T13:00:00', @Outcome = @Outcome OUTPUT;
END;
GO

-- Avanza el pedido pagado hasta el estado pedido (3 preparación, 4 despachado, 5 entregado). Lo hace el backend .NET: aquí solo
-- se deja el pedido donde la prueba lo necesita
CREATE PROCEDURE Test_Lifecycle.Advance @IDOrder INT, @To TINYINT
AS
BEGIN
    DECLARE @Operator INT = Test_Shop.UserId(N'operator@shopcart.test'), @Step TINYINT = 3;
    WHILE @Step <= @To
    BEGIN
        INSERT INTO dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus, IDUser, CreatedAt)
        SELECT IDOrder, IDOrderStatus, @Step, @Operator, '2030-06-02T09:00:00' FROM dbo.Orders WHERE IDOrder = @IDOrder;
        UPDATE dbo.Orders SET IDOrderStatus = @Step WHERE IDOrder = @IDOrder;
        SET @Step += 1;
    END;
END;
GO

-- Pedido pagado que el backend .NET canceló: queda el reembolso pendiente por todo lo cobrado
CREATE PROCEDURE Test_Lifecycle.CancelPaid @IDOrder INT
AS
BEGIN
    UPDATE dbo.Orders SET IDOrderStatus = 6 WHERE IDOrder = @IDOrder;
    INSERT INTO dbo.Refunds (IDPayment, Amount, Reason, Status)
    SELECT IDPayment, Amount, N'Order cancelled', N'Pending' FROM dbo.Payments WHERE IDOrder = @IDOrder AND IDPaymentStatus = 3;
END;
GO

-- Pedido pagado y avanzado hasta @To
CREATE PROCEDURE Test_Lifecycle.Make
    @Email NVARCHAR(256), @SKU NVARCHAR(40), @Quantity INT, @Key NVARCHAR(64), @To TINYINT, @IDOrder INT OUTPUT, @IDPayment INT OUTPUT
AS
BEGIN
    EXEC Test_Lifecycle.Place @Email = @Email, @SKU = @SKU, @Quantity = @Quantity, @Key = @Key, @Method = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC Test_Lifecycle.Pay @IDPayment = @IDPayment;
    IF @To >= 3 EXEC Test_Lifecycle.Advance @IDOrder = @IDOrder, @To = @To;
END;
GO

CREATE FUNCTION Test_Lifecycle.LineOf (@IDOrder INT, @SKU NVARCHAR(40)) RETURNS INT
AS
BEGIN
    RETURN (SELECT IDOrderLine FROM dbo.OrderLines WHERE IDOrder = @IDOrder AND SKU = @SKU);
END;
GO

-- Unidades de una línea que el backend .NET dio por devueltas: la devolución, el estado del pedido y el reembolso pendiente
CREATE PROCEDURE Test_Lifecycle.ReturnUnits @IDOrder INT, @SKU NVARCHAR(40), @Quantity INT, @IDRefund INT = NULL OUTPUT
AS
BEGIN
    DECLARE @IDLine INT = Test_Lifecycle.LineOf(@IDOrder, @SKU), @IDReturn INT, @Amount DECIMAL(18,2);
    SET @Amount = (SELECT CAST(LineTotal * @Quantity / Quantity AS DECIMAL(18,2)) FROM dbo.OrderLines WHERE IDOrderLine = @IDLine);
    UPDATE dbo.OrderLines SET ReturnedQuantity = ReturnedQuantity + @Quantity WHERE IDOrderLine = @IDLine;
    DECLARE @Whole BIT = CASE WHEN EXISTS (SELECT 1 FROM dbo.OrderLines WHERE IDOrder = @IDOrder AND ReturnedQuantity < Quantity) THEN 0 ELSE 1 END;
    INSERT INTO dbo.Returns (IDOrder, Type, Reason, RefundAmount, IDUser)
    VALUES (@IDOrder, IIF(@Whole = 1, N'Full', N'Partial'), N'Returned', @Amount, Test_Shop.UserId(N'operator@shopcart.test'));
    SET @IDReturn = SCOPE_IDENTITY();
    INSERT INTO dbo.ReturnLines (IDReturn, IDOrderLine, Quantity, RefundAmount) VALUES (@IDReturn, @IDLine, @Quantity, @Amount);
    UPDATE dbo.Orders SET IDOrderStatus = IIF(@Whole = 1, 8, 7) WHERE IDOrder = @IDOrder;
    INSERT INTO dbo.Refunds (IDPayment, IDReturn, Amount, Reason, Status)
    SELECT IDPayment, @IDReturn, @Amount, N'Return', N'Pending' FROM dbo.Payments WHERE IDOrder = @IDOrder AND IDPaymentStatus = 3;
    SET @IDRefund = SCOPE_IDENTITY();
END;
GO

-- Reembolsos ---------------------------------------------------------------------------------

CREATE PROCEDURE Test_Lifecycle.[test marking a partial refund as processed writes the ledger and keeps the payment approved]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT, @Operator INT = Test_Shop.UserId(N'operator@shopcart.test'), @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    DECLARE @IDRefund INT;
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'C-CUPCAKE', @Quantity = 3, @Key = N'key-1', @To = 5, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC Test_Lifecycle.ReturnUnits @IDOrder = @IDOrder, @SKU = N'C-CUPCAKE', @Quantity = 1, @IDRefund = @IDRefund OUTPUT;

    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Processed', @ExternalReference = N'TRF-100';

    DECLARE @Status NVARCHAR(12) = (SELECT Status FROM dbo.Refunds WHERE IDRefund = @IDRefund);
    DECLARE @Reference NVARCHAR(80) = (SELECT ExternalReference FROM dbo.Refunds WHERE IDRefund = @IDRefund);
    DECLARE @Ledger DECIMAL(18,2) = (SELECT Amount FROM dbo.FinancialMovements WHERE IDRefund = @IDRefund AND Type = N'Refund');
    DECLARE @PaymentStatus INT = (SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = @IDPayment);

    EXEC tSQLt.AssertEqualsString @Expected = N'Processed', @Actual = @Status;
    EXEC tSQLt.AssertEqualsString @Expected = N'TRF-100', @Actual = @Reference;
    DECLARE @Shown8 VARCHAR(25) = CAST(@Ledger AS VARCHAR(25));
    EXEC tSQLt.AssertEqualsString @Expected = N'-55.45', @Actual = @Shown8;
    EXEC tSQLt.AssertEquals @Expected = 3, @Actual = @PaymentStatus;
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test refunding everything that was charged marks the payment as refunded]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT, @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @To = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC Test_Lifecycle.CancelPaid @IDOrder = @IDOrder;
    DECLARE @IDRefund INT = (SELECT IDRefund FROM dbo.Refunds WHERE IDPayment = @IDPayment);

    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Processed', @ExternalReference = N'TRF-200';

    DECLARE @PaymentStatus INT = (SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = @IDPayment);
    DECLARE @History INT = (SELECT COUNT(*) FROM dbo.PaymentStatusHistory WHERE IDPayment = @IDPayment AND IDPreviousStatus = 3 AND IDNewStatus = 7);
    DECLARE @Net DECIMAL(18,2) = (SELECT SUM(Amount) FROM dbo.FinancialMovements WHERE IDOrder = @IDOrder);
    EXEC tSQLt.AssertEquals @Expected = 7, @Actual = @PaymentStatus;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @History;
    -- El libro de dinero del pedido cuadra a cero: se cobró y se devolvió lo mismo
    DECLARE @Shown9 VARCHAR(25) = CAST(@Net AS VARCHAR(25));
    EXEC tSQLt.AssertEqualsString @Expected = N'0.00', @Actual = @Shown9;
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test marking the same refund twice writes the ledger once]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT, @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @To = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC Test_Lifecycle.CancelPaid @IDOrder = @IDOrder;
    DECLARE @IDRefund INT = (SELECT IDRefund FROM dbo.Refunds WHERE IDPayment = @IDPayment);

    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Processed', @ExternalReference = N'TRF-200';
    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Processed', @ExternalReference = N'TRF-200';

    DECLARE @Entries INT = (SELECT COUNT(*) FROM dbo.FinancialMovements WHERE IDRefund = @IDRefund);
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Entries;
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test a processed refund cannot be marked as failed]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT, @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @To = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC Test_Lifecycle.CancelPaid @IDOrder = @IDOrder;
    DECLARE @IDRefund INT = (SELECT IDRefund FROM dbo.Refunds WHERE IDPayment = @IDPayment);
    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Processed', @ExternalReference = N'TRF-200';

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%cannot change%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Failed';
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test a failed refund can be processed later]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT, @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @To = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC Test_Lifecycle.CancelPaid @IDOrder = @IDOrder;
    DECLARE @IDRefund INT = (SELECT IDRefund FROM dbo.Refunds WHERE IDPayment = @IDPayment);

    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Failed';
    DECLARE @LedgerAfterFailure INT = (SELECT COUNT(*) FROM dbo.FinancialMovements WHERE IDRefund = @IDRefund);
    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Processed', @ExternalReference = N'TRF-300';

    DECLARE @Status NVARCHAR(12) = (SELECT Status FROM dbo.Refunds WHERE IDRefund = @IDRefund);
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @LedgerAfterFailure;
    EXEC tSQLt.AssertEqualsString @Expected = N'Processed', @Actual = @Status;
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test processing a refund needs the reference of the transfer]
AS
BEGIN
    DECLARE @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%ExternalReference%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = 1, @Status = N'Processed', @ExternalReference = N' ';
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test an operator cannot mark a refund]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT, @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @Operator INT = Test_Shop.UserId(N'operator@shopcart.test');
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @To = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC Test_Lifecycle.CancelPaid @IDOrder = @IDOrder;
    DECLARE @IDRefund INT = (SELECT IDRefund FROM dbo.Refunds WHERE IDPayment = @IDPayment);

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%administrator can mark%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Refunds_Mark @IDActor = @Operator, @IDRefund = @IDRefund, @Status = N'Processed', @ExternalReference = N'TRF-1';
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test marking an unknown refund answers not found]
AS
BEGIN
    DECLARE @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%Refund not found%', @ExpectedErrorNumber = 50404;
    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = -1, @Status = N'Failed';
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test a late payment that is refunded gets its charge and its refund in the ledger]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT, @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    DECLARE @Outcome VARCHAR(20);
    EXEC Test_Lifecycle.Place @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @Method = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC dbo.SP_Orders_CancelPending @IDOrder = @IDOrder, @OpenPaymentStatus = 8, @Reason = N'Changed my mind', @Source = N'Customer', @IDUser = @Ana;
    -- El cliente ya había transferido: el pago llega con el pedido cancelado
    EXEC dbo.SP_Payments_ConfirmPayment @IDPayment = @IDPayment, @ReceivedAmount = 145.00, @Source = N'Webhook', @Outcome = @Outcome OUTPUT;
    DECLARE @IDRefund INT = (SELECT IDRefund FROM dbo.Refunds WHERE IDPayment = @IDPayment);

    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Processed', @ExternalReference = N'TRF-400';

    DECLARE @Charge DECIMAL(18,2) = (SELECT SUM(Amount) FROM dbo.FinancialMovements WHERE IDPayment = @IDPayment AND Type = N'Charge');
    DECLARE @Refund DECIMAL(18,2) = (SELECT SUM(Amount) FROM dbo.FinancialMovements WHERE IDPayment = @IDPayment AND Type = N'Refund');
    EXEC tSQLt.AssertEqualsString @Expected = N'Orphan', @Actual = @Outcome;
    DECLARE @Shown10 VARCHAR(25) = CAST(@Charge AS VARCHAR(25));
    EXEC tSQLt.AssertEqualsString @Expected = N'145.00', @Actual = @Shown10;
    DECLARE @Shown11 VARCHAR(25) = CAST(@Refund AS VARCHAR(25));
    EXEC tSQLt.AssertEqualsString @Expected = N'-145.00', @Actual = @Shown11;
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test the refund list filters by status and shows the amount as text]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT, @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @To = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    EXEC Test_Lifecycle.CancelPaid @IDOrder = @IDOrder;

    CREATE TABLE #Pending (IDRefund INT, IDPayment INT, IDOrder INT, OrderNumber NVARCHAR(20), IDReturn INT, Amount DECIMAL(18,2), AmountText VARCHAR(25),
                           Reason NVARCHAR(250), Status NVARCHAR(12), ExternalReference NVARCHAR(80), CreatedAt DATETIME2(3), ProcessedAt DATETIME2(3));
    INSERT INTO #Pending EXEC dbo.SP_Refunds_List @Status = N'Pending';
    CREATE TABLE #Processed (IDRefund INT, IDPayment INT, IDOrder INT, OrderNumber NVARCHAR(20), IDReturn INT, Amount DECIMAL(18,2), AmountText VARCHAR(25),
                             Reason NVARCHAR(250), Status NVARCHAR(12), ExternalReference NVARCHAR(80), CreatedAt DATETIME2(3), ProcessedAt DATETIME2(3));
    INSERT INTO #Processed EXEC dbo.SP_Refunds_List @Status = N'Processed';

    DECLARE @PendingRows INT = (SELECT COUNT(*) FROM #Pending), @ProcessedRows INT = (SELECT COUNT(*) FROM #Processed);
    DECLARE @Text VARCHAR(25) = (SELECT AmountText FROM #Pending);
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @PendingRows;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @ProcessedRows;
    EXEC tSQLt.AssertEqualsString @Expected = N'145.00', @Actual = @Text;
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test the refund list refuses an unknown status]
AS
BEGIN
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%Status must be%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Refunds_List @Status = N'Waiting';
END;
GO

-- Conciliación -------------------------------------------------------------------------------

CREATE PROCEDURE Test_Lifecycle.[test the reconciliation is empty after paying, returning, cancelling and refunding]
AS
BEGIN
    DECLARE @First INT, @FirstPayment INT, @Second INT, @SecondPayment INT;
    DECLARE @IDRefund INT;
    DECLARE @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @Operator INT = Test_Shop.UserId(N'operator@shopcart.test'), @Admin INT = Test_Shop.UserId(N'admin@shopcart.test');
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'C-CUPCAKE', @Quantity = 3, @Key = N'key-1', @To = 5, @IDOrder = @First OUTPUT, @IDPayment = @FirstPayment OUTPUT;
    EXEC Test_Lifecycle.Make @Email = N'luis@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-2', @To = 2, @IDOrder = @Second OUTPUT, @IDPayment = @SecondPayment OUTPUT;

    EXEC Test_Lifecycle.ReturnUnits @IDOrder = @First, @SKU = N'C-CUPCAKE', @Quantity = 2, @IDRefund = @IDRefund OUTPUT;
    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @IDRefund, @Status = N'Processed', @ExternalReference = N'TRF-1';
    EXEC Test_Lifecycle.CancelPaid @IDOrder = @Second;
    DECLARE @Cancelled INT = (SELECT IDRefund FROM dbo.Refunds WHERE IDPayment = @SecondPayment);
    EXEC dbo.SP_Refunds_Mark @IDActor = @Admin, @IDRefund = @Cancelled, @Status = N'Processed', @ExternalReference = N'TRF-2';

    DECLARE @Rows INT = (SELECT COUNT(*) FROM dbo.VW_Reconciliation_Amounts);
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Rows;
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test the reconciliation detects a refund above what was charged]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT;
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @To = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    INSERT INTO dbo.Refunds (IDPayment, Amount, Reason, Status) VALUES (@IDPayment, 145.01, N'Tampered', N'Pending');

    DECLARE @Found INT = (SELECT COUNT(*) FROM dbo.VW_Reconciliation_Amounts WHERE [Check] = N'RefundsExceedPayment' AND EntityKey = CAST(@IDPayment AS NVARCHAR(40)));
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Found;
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test the reconciliation detects units marked as returned without a return]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT;
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'C-CUPCAKE', @Quantity = 3, @Key = N'key-1', @To = 5, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    UPDATE dbo.OrderLines SET ReturnedQuantity = 1 WHERE IDOrder = @IDOrder;

    DECLARE @Found INT = (SELECT COUNT(*) FROM dbo.VW_Reconciliation_Amounts WHERE [Check] = N'ReturnedQuantity');
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Found;
END;
GO

CREATE PROCEDURE Test_Lifecycle.[test the reconciliation detects an approved payment with no charge in the ledger]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT;
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @To = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    -- El libro no se puede borrar: se ve el mismo descuadre con un pago aprobado a mano que nunca cobró
    EXEC tSQLt.FakeTable @TableName = N'dbo.FinancialMovements';

    DECLARE @Found INT = (SELECT COUNT(*) FROM dbo.VW_Reconciliation_Amounts WHERE [Check] = N'ChargeVsPayment' AND EntityKey = CAST(@IDPayment AS NVARCHAR(40)));
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Found;
END;
GO
