/* =====================================================================
   Objeto   : Test_Ledger (clase de pruebas tSQLt)
   Version  : 1.0.0
   Cambio   : El control del personal sobre las existencias y las vistas de disponibilidad y conciliación
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023). La carrera entre entradas simultáneas la cubre
              npm run sql:concurrency.
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Ledger';
GO

-- Las entradas, los ajustes y la consulta del libro los sirve el backend .NET, con sus pruebas: aquí quedan el control del personal y
-- las vistas.
-- Un administrador, un operador, un cliente y dos variantes sin existencias. Los valores de referencia se insertan solo si faltan,
-- por si la prueba corre sin semillas.
CREATE PROCEDURE Test_Ledger.SetUp
AS
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 1) INSERT INTO dbo.Roles (IDRole, Name) VALUES (1, N'Customer');
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 2) INSERT INTO dbo.Roles (IDRole, Name) VALUES (2, N'Operator');
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 3) INSERT INTO dbo.Roles (IDRole, Name) VALUES (3, N'Administrator');
    IF NOT EXISTS (SELECT 1 FROM dbo.InventoryMovementTypes WHERE IDInventoryMovementType = 1) INSERT INTO dbo.InventoryMovementTypes VALUES (1, N'Entry');
    IF NOT EXISTS (SELECT 1 FROM dbo.InventoryMovementTypes WHERE IDInventoryMovementType = 3) INSERT INTO dbo.InventoryMovementTypes VALUES (3, N'Adjustment');

    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
    VALUES (3, N'admin@shopcart.test', N'not-a-real-hash', N'Test Admin'),
           (2, N'operator@shopcart.test', N'not-a-real-hash', N'Test Operator'),
           (1, N'customer@shopcart.test', N'not-a-real-hash', N'Test Customer');

    INSERT INTO dbo.Categories (Name) VALUES (N'Ledger category');
    INSERT INTO dbo.Products (IDCategory, Name) SELECT IDCategory, N'Ledger product' FROM dbo.Categories WHERE Name = N'Ledger category';
    INSERT INTO dbo.Variants (IDProduct, SKU, Price) SELECT IDProduct, N'LEDGER-1', 10.00 FROM dbo.Products WHERE Name = N'Ledger product';
    INSERT INTO dbo.Variants (IDProduct, SKU, Price) SELECT IDProduct, N'LEDGER-2', 12.00 FROM dbo.Products WHERE Name = N'Ledger product';
END;
GO

-- Personal --------------------------------------------------------------------------------

CREATE PROCEDURE Test_Ledger.[test only an active operator or administrator passes the staff check]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDOperator INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'operator@shopcart.test');
    DECLARE @IDCustomer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'customer@shopcart.test');
    DECLARE @Admin INT = (SELECT COUNT(*) FROM dbo.FU_Users_ActiveStaff(@IDAdmin));
    DECLARE @Operator INT = (SELECT COUNT(*) FROM dbo.FU_Users_ActiveStaff(@IDOperator));
    DECLARE @Customer INT = (SELECT COUNT(*) FROM dbo.FU_Users_ActiveStaff(@IDCustomer));
    UPDATE dbo.Users SET IsActive = 0 WHERE IDUser = @IDOperator;
    DECLARE @Disabled INT = (SELECT COUNT(*) FROM dbo.FU_Users_ActiveStaff(@IDOperator));

    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Admin;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Operator;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Customer;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Disabled;
END;
GO

-- Vistas ------------------------------------------------------------------------------------

CREATE PROCEDURE Test_Ledger.[test the availability view subtracts the reserved units]
AS
BEGIN
    UPDATE dbo.Variants SET OnHandStock = 10, ReservedStock = 4 WHERE SKU = N'LEDGER-1';

    DECLARE @Available INT = (SELECT AvailableStock FROM dbo.VW_Inventory_Availability WHERE SKU = N'LEDGER-1');
    DECLARE @OnHand INT = (SELECT OnHandStock FROM dbo.VW_Inventory_Availability WHERE SKU = N'LEDGER-1');
    EXEC tSQLt.AssertEquals @Expected = 6, @Actual = @Available;
    EXEC tSQLt.AssertEquals @Expected = 10, @Actual = @OnHand;
END;
GO

-- El contrato del diseño: la conciliación devuelve cero filas cuando todo se hizo por los procedimientos
CREATE PROCEDURE Test_Ledger.[test the reconciliation is empty after entries adjustments and a reservation]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDCustomer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'customer@shopcart.test');
    DECLARE @IDVariant INT = (SELECT IDVariant FROM dbo.Variants WHERE SKU = N'LEDGER-1');
    DECLARE @IDReservation INT;
    IF NOT EXISTS (SELECT 1 FROM dbo.Configuration WHERE SettingKey = N'ReservationMinutes')
        INSERT INTO dbo.Configuration (SettingKey, SettingValue) VALUES (N'ReservationMinutes', N'15');

    UPDATE dbo.Variants SET OnHandStock = OnHandStock + (10) WHERE IDVariant = @IDVariant;
    INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser)
    SELECT @IDVariant, 1, 10, OnHandStock, N'Test', @IDAdmin FROM dbo.Variants WHERE IDVariant = @IDVariant;
    UPDATE dbo.Variants SET OnHandStock = OnHandStock + (-1) WHERE IDVariant = @IDVariant;
    INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser)
    SELECT @IDVariant, 3, -1, OnHandStock, N'Test', @IDAdmin FROM dbo.Variants WHERE IDVariant = @IDVariant;
    INSERT INTO dbo.Carts (IDUser, Status) VALUES (@IDCustomer, N'Active');
    DECLARE @IDCart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = @IDCustomer);
    INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity) VALUES (@IDCart, @IDVariant, 4);
    EXEC dbo.SP_Inventory_ReserveStock @IDUser = @IDCustomer, @IDCart = @IDCart, @IDReservation = @IDReservation OUTPUT;

    DECLARE @Differences INT = (SELECT COUNT(*) FROM dbo.VW_Inventory_Reconciliation WHERE SKU IN (N'LEDGER-1', N'LEDGER-2'));
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Differences;
END;
GO

-- Cambiar la existencia sin pasar por el libro es justo lo que la vista debe delatar
CREATE PROCEDURE Test_Ledger.[test the reconciliation reports stock changed without a movement]
AS
BEGIN
    UPDATE dbo.Variants SET OnHandStock = 3 WHERE SKU = N'LEDGER-2';

    DECLARE @Issue NVARCHAR(30) = (SELECT Issue FROM dbo.VW_Inventory_Reconciliation WHERE SKU = N'LEDGER-2');
    DECLARE @Expected BIGINT = (SELECT Expected FROM dbo.VW_Inventory_Reconciliation WHERE SKU = N'LEDGER-2');
    DECLARE @Actual BIGINT = (SELECT Actual FROM dbo.VW_Inventory_Reconciliation WHERE SKU = N'LEDGER-2');
    EXEC tSQLt.AssertEqualsString @Expected = N'OnHandVsLedger', @Actual = @Issue;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Expected;
    EXEC tSQLt.AssertEquals @Expected = 3, @Actual = @Actual;
END;
GO

CREATE PROCEDURE Test_Ledger.[test the reconciliation reports reserved units without an active reservation]
AS
BEGIN
    DECLARE @IDAdmin INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'admin@shopcart.test');
    DECLARE @IDVariant INT = (SELECT IDVariant FROM dbo.Variants WHERE SKU = N'LEDGER-1');
    UPDATE dbo.Variants SET OnHandStock = OnHandStock + (5) WHERE IDVariant = @IDVariant;
    INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser)
    SELECT @IDVariant, 1, 5, OnHandStock, N'Test', @IDAdmin FROM dbo.Variants WHERE IDVariant = @IDVariant;
    UPDATE dbo.Variants SET ReservedStock = 2 WHERE IDVariant = @IDVariant;

    DECLARE @Issue NVARCHAR(30) = (SELECT Issue FROM dbo.VW_Inventory_Reconciliation WHERE SKU = N'LEDGER-1');
    DECLARE @Rows INT = (SELECT COUNT(*) FROM dbo.VW_Inventory_Reconciliation WHERE SKU = N'LEDGER-1');
    EXEC tSQLt.AssertEqualsString @Expected = N'ReservedVsReservations', @Actual = @Issue;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Rows;
END;
GO
