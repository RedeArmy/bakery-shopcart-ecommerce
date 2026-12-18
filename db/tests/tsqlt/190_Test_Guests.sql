/* =====================================================================
   Objeto   : Test_Guests y Test_GuestOrders (clases de pruebas tSQLt)
   Version  : 1.2.0
   Cambio   : Cuentas de invitado: la vista de alta y contacto (V0036), reglas del carrito, cupones por correo y pedido
   Autor    : Equipo ShopCart   Fecha: 2026-11-06
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Guests';
GO

CREATE PROCEDURE Test_Guests.SetUp
AS
BEGIN
    EXEC Test_Shop.CreateStore;
END;
GO

-- Alta ---------------------------------------------------------------------------------------

CREATE PROCEDURE Test_Guests.[test the guest view stores a flagged customer account with an unusable password]
AS
BEGIN
    DECLARE @IDUser INT;
    EXEC Test_Shop.NewGuest @IDUser = @IDUser OUTPUT;

    DECLARE @IsGuest INT = (SELECT CAST(IsGuest AS INT) FROM dbo.Users WHERE IDUser = @IDUser);
    DECLARE @Role INT = (SELECT IDRole FROM dbo.Users WHERE IDUser = @IDUser);
    DECLARE @Invented INT = (SELECT COUNT(*) FROM dbo.Users WHERE IDUser = @IDUser AND Email LIKE N'guest-%@guest.invalid');
    DECLARE @Hash NVARCHAR(255) = (SELECT PasswordHash FROM dbo.Users WHERE IDUser = @IDUser);

    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @IsGuest;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Role;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Invented;
    EXEC tSQLt.AssertEqualsString @Expected = N'!', @Actual = @Hash;
END;
GO

CREATE PROCEDURE Test_Guests.[test a guest cannot be given a staff role]
AS
BEGIN
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%CK_Users_GuestIsCustomer%';
    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, IsGuest)
    VALUES (3, N'guest-staff@guest.invalid', N'!', N'Guest', 1);
END;
GO

-- La vista solo admite invitados: una cuenta que no es de invitado o una contraseña que sirva la rechaza la base (error 550); un rol de personal
-- lo rechaza antes la restricción de la tabla (error 547)
CREATE PROCEDURE Test_Guests.[test the guest view refuses anything that is not a guest with an unusable password]
AS
BEGIN
    DECLARE @Role INT = 0, @Flag INT = 0, @Hash INT = 0;
    BEGIN TRY INSERT INTO dbo.VW_Guest_Accounts (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (3, N'a@guest.invalid', N'!', N'X', 1); END TRY
    BEGIN CATCH SET @Role = ERROR_NUMBER(); END CATCH;
    BEGIN TRY INSERT INTO dbo.VW_Guest_Accounts (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (1, N'b@guest.invalid', N'!', N'X', 0); END TRY
    BEGIN CATCH SET @Flag = ERROR_NUMBER(); END CATCH;
    BEGIN TRY INSERT INTO dbo.VW_Guest_Accounts (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (1, N'c@guest.invalid', N'$argon2id$v=19$m=19456,t=2,p=1$x$y', N'X', 1); END TRY
    BEGIN CATCH SET @Hash = ERROR_NUMBER(); END CATCH;
    DECLARE @Rows INT = (SELECT COUNT(*) FROM dbo.Users WHERE Email IN (N'a@guest.invalid', N'b@guest.invalid', N'c@guest.invalid'));

    EXEC tSQLt.AssertEquals @Expected = 547, @Actual = @Role;
    EXEC tSQLt.AssertEquals @Expected = 550, @Actual = @Flag;
    EXEC tSQLt.AssertEquals @Expected = 550, @Actual = @Hash;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Rows;
END;
GO

-- Contacto -----------------------------------------------------------------------------------

-- Por la vista se cambia el contacto de un invitado y nunca el de una cuenta registrada: esas filas no existen para ella
CREATE PROCEDURE Test_Guests.[test the guest view changes the contact of a guest and never of a registered account]
AS
BEGIN
    DECLARE @Guest INT, @Ana INT = Test_Shop.UserId(N'ana@shopcart.test');
    EXEC Test_Shop.NewGuest @IDUser = @Guest OUTPUT;

    UPDATE dbo.VW_Guest_Accounts SET Email = N'maria@example.test', FullName = N'Mary Smith' WHERE IDUser IN (@Guest, @Ana);

    DECLARE @GuestEmail NVARCHAR(256) = (SELECT Email FROM dbo.Users WHERE IDUser = @Guest);
    DECLARE @AnaEmail NVARCHAR(256) = (SELECT Email FROM dbo.Users WHERE IDUser = @Ana);
    EXEC tSQLt.AssertEqualsString @Expected = N'maria@example.test', @Actual = @GuestEmail;
    EXEC tSQLt.AssertEqualsString @Expected = N'ana@shopcart.test', @Actual = @AnaEmail;
END;
GO

CREATE PROCEDURE Test_Guests.[test several guests can buy with the same email]
AS
BEGIN
    DECLARE @First INT, @Second INT;
    EXEC Test_Shop.NewGuest @IDUser = @First OUTPUT, @Email = N'same@example.test', @FullName = N'Same';
    EXEC Test_Shop.NewGuest @IDUser = @Second OUTPUT, @Email = N'same@example.test', @FullName = N'Same';
    DECLARE @Count INT = (SELECT COUNT(*) FROM dbo.Users WHERE Email = N'same@example.test' AND IsGuest = 1);
    EXEC tSQLt.AssertEquals @Expected = 2, @Actual = @Count;
END;
GO

-- Cuentas reales y correos de invitado --------------------------------------------------------

CREATE PROCEDURE Test_Guests.[test two real accounts still cannot share an email]
AS
BEGIN
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%UX_Users_Email_Accounts%';
    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'ANA@SHOPCART.TEST', N'not-a-real-hash', N'Duplicate');
END;
GO

-- Recuperación retirada -----------------------------------------------------------------------

CREATE PROCEDURE Test_Guests.[test the guest recovery objects no longer exist]
AS
BEGIN
    DECLARE @Procedures INT = (
        SELECT COUNT(*) FROM sys.procedures
        WHERE name IN (N'SP_Users_SetRecoveryCode', N'SP_Users_FindGuestsByEmail'));
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Procedures;
    -- Sin código no hay hash que guardar
    DECLARE @Columns INT = (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Users') AND name = N'GuestRecoveryHash');
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Columns;
END;
GO

-- Carrito: personalización y productos por encargo ------------------------------------------

CREATE PROCEDURE Test_Guests.[test a visitor cart accepts a same day product and refuses a personalisation]
AS
BEGIN
    DECLARE @Cookie INT = Test_Shop.VariantId(N'B-COOKIE'), @IDCart INT;
    EXEC dbo.SP_Cart_SetItemQuantity @GuestToken = '11111111-1111-1111-1111-111111111111', @IDVariant = @Cookie, @Quantity = 2, @IDCart = @IDCart OUTPUT;
    DECLARE @Lines INT = (SELECT COUNT(*) FROM dbo.CartItems WHERE IDCart = @IDCart);
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Lines;

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'ACCOUNT_REQUIRED%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Cart_SetItemQuantity @GuestToken = '11111111-1111-1111-1111-111111111111', @IDVariant = @Cookie, @Quantity = 2,
         @Inscription = N'Happy birthday', @IDCart = @IDCart OUTPUT;
END;
GO

CREATE PROCEDURE Test_Guests.[test a visitor cart refuses a made to order product]
AS
BEGIN
    UPDATE dbo.Products SET LeadTimeDays = 2 WHERE Name = N'Milk cake';
    DECLARE @Cake INT = Test_Shop.VariantId(N'A-CAKE'), @IDCart INT;
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'ACCOUNT_REQUIRED%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Cart_SetItemQuantity @GuestToken = '11111111-1111-1111-1111-111111111111', @IDVariant = @Cake, @Quantity = 1, @IDCart = @IDCart OUTPUT;
END;
GO

CREATE PROCEDURE Test_Guests.[test a guest account takes a same day product]
AS
BEGIN
    DECLARE @Guest INT, @IDCart INT;
    EXEC Test_Shop.NewGuest @IDUser = @Guest OUTPUT;
    DECLARE @Cookie INT = Test_Shop.VariantId(N'B-COOKIE');
    EXEC dbo.SP_Cart_SetItemQuantity @IDUser = @Guest, @IDVariant = @Cookie, @Quantity = 3, @IDCart = @IDCart OUTPUT;
    DECLARE @Quantity INT = (SELECT Quantity FROM dbo.CartItems WHERE IDCart = @IDCart AND IDVariant = @Cookie);
    EXEC tSQLt.AssertEquals @Expected = 3, @Actual = @Quantity;
END;
GO

CREATE PROCEDURE Test_Guests.[test a guest account refuses a personalisation]
AS
BEGIN
    DECLARE @Guest INT, @IDCart INT;
    EXEC Test_Shop.NewGuest @IDUser = @Guest OUTPUT;
    DECLARE @Cookie INT = Test_Shop.VariantId(N'B-COOKIE');
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'ACCOUNT_REQUIRED%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Cart_SetItemQuantity @IDUser = @Guest, @IDVariant = @Cookie, @Quantity = 3, @Inscription = N'Hi', @IDCart = @IDCart OUTPUT;
END;
GO

CREATE PROCEDURE Test_Guests.[test a guest account refuses a made to order product]
AS
BEGIN
    UPDATE dbo.Products SET LeadTimeDays = 2 WHERE Name = N'Milk cake';
    DECLARE @Guest INT, @IDCart INT;
    EXEC Test_Shop.NewGuest @IDUser = @Guest OUTPUT;
    DECLARE @Cake INT = Test_Shop.VariantId(N'A-CAKE');
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'ACCOUNT_REQUIRED%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Cart_SetItemQuantity @IDUser = @Guest, @IDVariant = @Cake, @Quantity = 1, @IDCart = @IDCart OUTPUT;
END;
GO

CREATE PROCEDURE Test_Guests.[test a registered account can still personalise and order a made to order product]
AS
BEGIN
    UPDATE dbo.Products SET LeadTimeDays = 2 WHERE Name = N'Milk cake';
    DECLARE @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @Cake INT = Test_Shop.VariantId(N'A-CAKE'), @IDCart INT;
    EXEC dbo.SP_Cart_SetItemQuantity @IDUser = @Ana, @IDVariant = @Cake, @Quantity = 1, @Inscription = N'Happy birthday', @IDCart = @IDCart OUTPUT;
    DECLARE @Saved NVARCHAR(60) = (SELECT Inscription FROM dbo.CartItems WHERE IDCart = @IDCart);
    EXEC tSQLt.AssertEqualsString @Expected = N'Happy birthday', @Actual = @Saved;
END;
GO

-- Cupones: solo cuentas registradas -----------------------------------------------------------

CREATE PROCEDURE Test_Guests.[test a guest account cannot apply a coupon]
AS
BEGIN
    INSERT INTO dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt)
    VALUES (N'GUEST10', N'Percentage', 10.00, 0.00, '2020-01-01', '2099-12-31');
    DECLARE @Guest INT, @IDCart INT, @Cookie INT = Test_Shop.VariantId(N'B-COOKIE');
    EXEC Test_Shop.NewGuest @IDUser = @Guest OUTPUT;
    EXEC dbo.SP_Cart_SetItemQuantity @IDUser = @Guest, @IDVariant = @Cookie, @Quantity = 3, @IDCart = @IDCart OUTPUT;

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'ACCOUNT_REQUIRED%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Cart_ApplyCoupon @IDUser = @Guest, @Code = N'GUEST10';
END;
GO

CREATE PROCEDURE Test_Guests.[test a registered account still applies the same coupon]
AS
BEGIN
    INSERT INTO dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt)
    VALUES (N'GUEST10', N'Percentage', 10.00, 0.00, '2020-01-01', '2099-12-31');
    DECLARE @Ana INT = Test_Shop.UserId(N'ana@shopcart.test'), @IDCart INT, @Cookie INT = Test_Shop.VariantId(N'B-COOKIE');
    EXEC dbo.SP_Cart_SetItemQuantity @IDUser = @Ana, @IDVariant = @Cookie, @Quantity = 3, @IDCart = @IDCart OUTPUT;
    EXEC dbo.SP_Cart_ApplyCoupon @IDUser = @Ana, @Code = N'GUEST10';
    DECLARE @Applied INT = (SELECT COUNT(*) FROM dbo.Carts WHERE IDCart = @IDCart AND IDCoupon IS NOT NULL);
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Applied;
END;
GO

-- Pedido y reserva ---------------------------------------------------------------------------

EXEC tSQLt.NewTestClass 'Test_GuestOrders';
GO

CREATE PROCEDURE Test_GuestOrders.SetUp
AS
BEGIN
    EXEC Test_Orders.SetUp;
END;
GO

-- Un invitado con una dirección propia y un carrito de productos del mismo día
CREATE PROCEDURE Test_GuestOrders.NewGuestWithCart @IDUser INT OUTPUT, @IDAddress INT OUTPUT
AS
BEGIN
    DECLARE @IDCart INT, @Cookie INT = Test_Shop.VariantId(N'B-COOKIE');
    EXEC Test_Shop.NewGuest @IDUser = @IDUser OUTPUT;
    EXEC dbo.SP_Cart_SetItemQuantity @IDUser = @IDUser, @IDVariant = @Cookie, @Quantity = 2, @Now = '2030-06-01T12:00:00', @IDCart = @IDCart OUTPUT;
    INSERT INTO dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department)
    VALUES (@IDUser, N'Home', N'Guest', N'55550000', N'5th Avenue 10-20', N'Guatemala', N'Guatemala');
    SET @IDAddress = SCOPE_IDENTITY();
END;
GO

CREATE PROCEDURE Test_GuestOrders.[test a guest cannot create an order without a contact email]
AS
BEGIN
    DECLARE @Guest INT, @Address INT, @IDReservation INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_GuestOrders.NewGuestWithCart @IDUser = @Guest OUTPUT, @IDAddress = @Address OUTPUT;
    DECLARE @IDCart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = @Guest);
    EXEC dbo.SP_Inventory_ReserveStock @IDUser = @Guest, @IDCart = @IDCart, @Now = '2030-06-01T12:00:00', @IDReservation = @IDReservation OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'GUEST_CONTACT_REQUIRED%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @Guest, @IDReservation = @IDReservation, @IDAddress = @Address, @RequestedDeliveryDate = '2030-06-10',
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-guest-1', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;
END;
GO

CREATE PROCEDURE Test_GuestOrders.[test a guest with a contact email creates its own order]
AS
BEGIN
    DECLARE @Guest INT, @Address INT, @IDReservation INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_GuestOrders.NewGuestWithCart @IDUser = @Guest OUTPUT, @IDAddress = @Address OUTPUT;
    UPDATE dbo.Users SET Email = N'buyer@example.test', FullName = N'Buyer', Phone = N'55551234' WHERE IDUser = @Guest;
    DECLARE @IDCart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = @Guest);
    EXEC dbo.SP_Inventory_ReserveStock @IDUser = @Guest, @IDCart = @IDCart, @Now = '2030-06-01T12:00:00', @IDReservation = @IDReservation OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');

    EXEC dbo.SP_Orders_CreateOrder @IDUser = @Guest, @IDReservation = @IDReservation, @IDAddress = @Address, @RequestedDeliveryDate = '2030-06-10',
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-guest-2', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;

    DECLARE @Owner INT = (SELECT IDUser FROM dbo.Orders WHERE IDOrder = @IDOrder);
    EXEC tSQLt.AssertEquals @Expected = @Guest, @Actual = @Owner;
END;
GO

CREATE PROCEDURE Test_GuestOrders.[test a guest cannot reserve a cart that holds a product that became made to order]
AS
BEGIN
    DECLARE @Guest INT, @Address INT, @IDReservation INT;
    EXEC Test_GuestOrders.NewGuestWithCart @IDUser = @Guest OUTPUT, @IDAddress = @Address OUTPUT;
    -- El producto pasó a pedirse con anticipación después de agregarlo al carrito
    UPDATE dbo.Products SET LeadTimeDays = 3 WHERE Name = N'Oat cookies';
    DECLARE @IDCart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = @Guest);

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'ACCOUNT_REQUIRED%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Inventory_ReserveStock @IDUser = @Guest, @IDCart = @IDCart, @Now = '2030-06-01T12:00:00', @IDReservation = @IDReservation OUTPUT;
END;
GO

CREATE PROCEDURE Test_GuestOrders.[test an order of a guest cannot carry a coupon even if the cart had one]
AS
BEGIN
    DECLARE @Guest INT, @Address INT, @IDReservation INT, @IDOrder INT, @IDPayment INT, @Number NVARCHAR(20), @Expires DATETIME2(3);
    EXEC Test_GuestOrders.NewGuestWithCart @IDUser = @Guest OUTPUT, @IDAddress = @Address OUTPUT;
    UPDATE dbo.Users SET Email = N'coupon.guest@example.test' WHERE IDUser = @Guest;
    DECLARE @IDCart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = @Guest);
    -- Un cupón que llegara al carrito por otro camino (no por SP_Cart_ApplyCoupon, que lo rechaza)
    UPDATE dbo.Carts SET IDCoupon = (SELECT IDCoupon FROM dbo.Coupons WHERE Code = N'ONCE10') WHERE IDCart = @IDCart;
    EXEC dbo.SP_Inventory_ReserveStock @IDUser = @Guest, @IDCart = @IDCart, @Now = '2030-06-01T12:00:00', @IDReservation = @IDReservation OUTPUT;
    DECLARE @Bank INT = Test_Orders.BankId(N'Test Bank');

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'ACCOUNT_REQUIRED%', @ExpectedErrorNumber = 50422;
    EXEC dbo.SP_Orders_CreateOrder @IDUser = @Guest, @IDReservation = @IDReservation, @IDAddress = @Address, @RequestedDeliveryDate = '2030-06-10',
         @IDPaymentMethod = 2, @IDBankAccount = @Bank, @IdempotencyKey = N'key-guest-3', @Now = '2030-06-01T12:05:00',
         @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT, @OrderNumber = @Number OUTPUT, @PaymentExpiresAt = @Expires OUTPUT;
END;
GO
