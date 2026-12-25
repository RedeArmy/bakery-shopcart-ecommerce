/* =====================================================================
   Objeto   : Test_Orders (clase de pruebas tSQLt)
   Version  : 2.0.0
   Cambio   : Ayudas que comparten las pruebas de pagos y lo que un pedido significa para la tarea de expiración
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023). La creación del pedido la sirve el backend .NET y se prueba
              allí.
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Orders';
GO

CREATE FUNCTION Test_Orders.AddressId (@Email NVARCHAR(256)) RETURNS INT
AS
BEGIN
    RETURN (SELECT a.IDAddress FROM dbo.Addresses AS a JOIN dbo.Users AS u ON u.IDUser = a.IDUser WHERE u.Email = @Email AND a.IsActive = 1);
END;
GO

CREATE FUNCTION Test_Orders.BankId (@Bank NVARCHAR(80)) RETURNS INT
AS
BEGIN
    RETURN (SELECT IDBankAccount FROM dbo.BankAccounts WHERE BankName = @Bank);
END;
GO

-- Tienda de ejemplo (A 145.00, B 45.00, C 55.45), direcciones, cuentas bancarias, cupones y los valores de referencia que los
-- pedidos necesitan. Los valores de referencia se insertan solo si faltan, por si la prueba corre sin semillas.
CREATE PROCEDURE Test_Orders.SetUp
AS
BEGIN
    EXEC Test_Shop.CreateStore;

    IF NOT EXISTS (SELECT 1 FROM dbo.OrderStatuses WHERE IDOrderStatus = 1) INSERT INTO dbo.OrderStatuses VALUES (1, N'PendingPayment');
    IF NOT EXISTS (SELECT 1 FROM dbo.PaymentStatuses WHERE IDPaymentStatus = 1) INSERT INTO dbo.PaymentStatuses VALUES (1, N'Pending');
    IF NOT EXISTS (SELECT 1 FROM dbo.PaymentMethods WHERE IDPaymentMethod = 1) INSERT INTO dbo.PaymentMethods (IDPaymentMethod, Code, Name, Kind) VALUES (1, N'CARD', N'Card', N'Card');
    IF NOT EXISTS (SELECT 1 FROM dbo.PaymentMethods WHERE IDPaymentMethod = 2) INSERT INTO dbo.PaymentMethods (IDPaymentMethod, Code, Name) VALUES (2, N'BANK_DEPOSIT', N'BankDeposit');
    IF NOT EXISTS (SELECT 1 FROM dbo.Configuration WHERE SettingKey = N'DepositReservationHours') INSERT INTO dbo.Configuration VALUES (N'DepositReservationHours', N'24');
    IF NOT EXISTS (SELECT 1 FROM dbo.Configuration WHERE SettingKey = N'MinDepositHours') INSERT INTO dbo.Configuration VALUES (N'MinDepositHours', N'2');

    INSERT INTO dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department)
    SELECT IDUser, N'Home', FullName, N'55550000', N'5th Avenue 10-20', N'Guatemala', N'Guatemala' FROM dbo.Users WHERE Email IN (N'ana@shopcart.test', N'luis@shopcart.test');

    INSERT INTO dbo.BankAccounts (BankName, AccountType, AccountNumber, HolderName, IsActive)
    VALUES (N'Test Bank', N'Checking', N'1112223334', N'Pastelería', 1), (N'Old Bank', N'Savings', N'9998887776', N'Pastelería', 0);

    INSERT INTO dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt, PerCustomerUsageLimit)
    VALUES (N'WELCOME10', N'Percentage', 10.00, 100.00, '2020-01-01', '2099-12-31', 1);
    INSERT INTO dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt, TotalUsageLimit)
    VALUES (N'ONCE10', N'FixedAmount', 10.00, 0.00, '2020-01-01', '2099-12-31', 1);
END;
GO

-- Ayudas ------------------------------------------------------------------------------------

CREATE PROCEDURE Test_Orders.AddLine @Email NVARCHAR(256), @SKU NVARCHAR(40), @Quantity INT
AS
BEGIN
    DECLARE @IDUser INT = Test_Shop.UserId(@Email), @IDVariant INT = Test_Shop.VariantId(@SKU), @IDCart INT;
    EXEC Test_Shop.PutLine @IDUser = @IDUser, @IDVariant = @IDVariant, @Quantity = @Quantity, @Now = '2030-06-01T12:00:00', @IDCart = @IDCart OUTPUT;
END;
GO

-- El carrito del ejemplo del diseño: A + B + C, una unidad de cada una
CREATE PROCEDURE Test_Orders.AddExampleLines @Email NVARCHAR(256)
AS
BEGIN
    EXEC Test_Orders.AddLine @Email = @Email, @SKU = N'A-CAKE', @Quantity = 1;
    EXEC Test_Orders.AddLine @Email = @Email, @SKU = N'B-COOKIE', @Quantity = 1;
    EXEC Test_Orders.AddLine @Email = @Email, @SKU = N'C-CUPCAKE', @Quantity = 1;
END;
GO

CREATE PROCEDURE Test_Orders.Reserve @Email NVARCHAR(256), @IDReservation INT OUTPUT
AS
BEGIN
    DECLARE @IDUser INT = Test_Shop.UserId(@Email), @IDCart INT = Test_Shop.CartIdOf(@Email);
    EXEC Test_Shop.HoldCart @IDUser = @IDUser, @IDCart = @IDCart, @Now = '2030-06-01T12:00:00', @IDReservation = @IDReservation OUTPUT;
END;
GO

-- Expiración -------------------------------------------------------------------------------------

-- La reserva ligada a un pedido ya no la libera el job de expiración: la gobierna el vencimiento del pago
CREATE PROCEDURE Test_Orders.[test the expiry job leaves the reservation of an order alone]
AS
BEGIN
    DECLARE @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @IDReservation INT, @IDOrder INT, @IDPayment INT;
    EXEC Test_Orders.AddLine @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 2;
    EXEC Test_Orders.Reserve @Email = N'ana@shopcart.test', @IDReservation = @IDReservation OUTPUT;
    EXEC Test_Shop.SeedOrder @IDUser = @Ana, @IDReservation = @IDReservation, @IDPaymentMethod = 1, @Key = N'key-1',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;

    CREATE TABLE #Result (ReleasedReservations INT);
    INSERT INTO #Result EXEC dbo.SP_Inventory_ReleaseExpiredReservations @Now = '2031-01-01T00:00:00';

    DECLARE @Released INT = (SELECT ReleasedReservations FROM #Result);
    DECLARE @Reserved INT = (SELECT ReservedStock FROM dbo.Variants WHERE SKU = N'A-CAKE');
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Released;
    EXEC tSQLt.AssertEquals @Expected = 2, @Actual = @Reserved;
END;
GO
