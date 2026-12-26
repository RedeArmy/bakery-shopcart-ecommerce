/* =====================================================================
   Objeto   : Test_Lifecycle (clase de pruebas tSQLt)
   Version  : 1.0.0
   Cambio   : Ciclo de vida del pedido: conciliación de importes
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
    EXEC Test_Orders.SetUp;

    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 2) INSERT INTO dbo.Roles (IDRole, Name) VALUES (2, N'Operator');
    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (2, N'operator@shopcart.test', N'not-a-real-hash', N'Test Operator');

    DECLARE @Index TINYINT = 1;
    WHILE @Index <= 8
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.OrderStatuses WHERE IDOrderStatus = @Index) INSERT INTO dbo.OrderStatuses VALUES (@Index, CONCAT(N'OrderStatus', @Index));
        IF NOT EXISTS (SELECT 1 FROM dbo.PaymentStatuses WHERE IDPaymentStatus = @Index) INSERT INTO dbo.PaymentStatuses VALUES (@Index, CONCAT(N'PaymentStatus', @Index));
        SET @Index += 1;
    END;
    IF NOT EXISTS (SELECT 1 FROM dbo.InventoryMovementTypes WHERE IDInventoryMovementType = 2) INSERT INTO dbo.InventoryMovementTypes VALUES (2, N'Exit');

    -- Las transiciones válidas son datos que cargan las semillas; aquí se aseguran las que usa el flujo
    INSERT INTO dbo.OrderStatusTransitions (IDFromStatus, IDToStatus)
    SELECT t.F, t.T FROM (VALUES (1, 2), (1, 6)) AS t (F, T)
    WHERE NOT EXISTS (SELECT 1 FROM dbo.OrderStatusTransitions x WHERE x.IDFromStatus = t.F AND x.IDToStatus = t.T);
    INSERT INTO dbo.PaymentStatusTransitions (IDFromStatus, IDToStatus)
    SELECT t.F, t.T FROM (VALUES (1, 2), (1, 3), (1, 5), (1, 6), (1, 8), (2, 3), (2, 4), (2, 8)) AS t (F, T)
    WHERE NOT EXISTS (SELECT 1 FROM dbo.PaymentStatusTransitions x WHERE x.IDFromStatus = t.F AND x.IDToStatus = t.T);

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
    DECLARE @IDUser INT = Test_Shop.UserId(@Email);
    DECLARE @Bank INT = CASE WHEN @Method = 2 THEN Test_Orders.BankId(N'Test Bank') END;
    DECLARE @IDReservation INT;
    EXEC Test_Orders.AddLine @Email = @Email, @SKU = @SKU, @Quantity = @Quantity;
    EXEC Test_Orders.Reserve @Email = @Email, @IDReservation = @IDReservation OUTPUT;
    EXEC Test_Shop.SeedOrder @IDUser = @IDUser, @IDReservation = @IDReservation, @IDPaymentMethod = @Method, @Key = @Key, @IDBankAccount = @Bank,
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
END;
GO

-- Pedido que el backend .NET cobró: el pago aprobado, el pedido pagado y el cobro en el libro
CREATE PROCEDURE Test_Lifecycle.Pay @IDPayment INT
AS
BEGIN
    UPDATE dbo.Payments SET IDPaymentStatus = 3 WHERE IDPayment = @IDPayment;
    UPDATE o SET IDOrderStatus = 2, PaidAt = '2030-06-01T13:00:00' FROM dbo.Orders AS o JOIN dbo.Payments AS p ON p.IDOrder = o.IDOrder WHERE p.IDPayment = @IDPayment;
    INSERT INTO dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount)
    SELECT IDOrder, IDPayment, N'Charge', Amount FROM dbo.Payments WHERE IDPayment = @IDPayment;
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

-- Conciliación -------------------------------------------------------------------------------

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
