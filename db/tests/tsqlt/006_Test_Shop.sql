/* =====================================================================
   Objeto   : Test_Shop (clase de ayuda de tSQLt, sin pruebas propias)
   Version  : 1.2.0
   Cambio   : Tienda de ejemplo y consultas cortas que comparten las pruebas del carrito y de los cupones
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Shop';
GO

-- Atajos para que las pruebas no repitan subconsultas. Son funciones escalares porque solo existen en la base de pruebas.
CREATE FUNCTION Test_Shop.UserId (@Email NVARCHAR(256)) RETURNS INT
AS
BEGIN
    RETURN (SELECT IDUser FROM dbo.Users WHERE Email = @Email);
END;
GO

CREATE FUNCTION Test_Shop.VariantId (@SKU NVARCHAR(40)) RETURNS INT
AS
BEGIN
    RETURN (SELECT IDVariant FROM dbo.Variants WHERE SKU = @SKU);
END;
GO

CREATE FUNCTION Test_Shop.CategoryId (@Name NVARCHAR(80)) RETURNS INT
AS
BEGIN
    RETURN (SELECT IDCategory FROM dbo.Categories WHERE Name = @Name);
END;
GO

-- Deja un carrito como lo deja la reserva del backend .NET, sin ninguna de sus reglas: la reserva se prueba allí y estas pruebas solo
-- necesitan que el estado exista para probar lo que viene después
CREATE PROCEDURE Test_Shop.HoldCart @IDUser INT, @IDCart INT, @Now DATETIME2(3) = NULL, @IDReservation INT = NULL OUTPUT
AS
BEGIN
    SET @Now = ISNULL(@Now, SYSUTCDATETIME());
    DECLARE @Minutes INT = ISNULL((SELECT CAST(SettingValue AS INT) FROM dbo.Configuration WHERE SettingKey = N'ReservationMinutes'), 15);

    -- Una reserva anterior del carrito se libera antes: solo puede haber una activa
    UPDATE v SET ReservedStock = v.ReservedStock - u.Units
    FROM dbo.Variants AS v
    JOIN (SELECT sv.IDStockHolder, Units = SUM(rl.Quantity * sv.UnitsPerPack)
          FROM dbo.Reservations AS r
          JOIN dbo.ReservationLines AS rl ON rl.IDReservation = r.IDReservation
          JOIN dbo.Variants AS sv ON sv.IDVariant = rl.IDVariant
          WHERE r.IDCart = @IDCart AND r.IDOrder IS NULL AND r.Status = N'Active'
          GROUP BY sv.IDStockHolder) AS u ON u.IDStockHolder = v.IDVariant;
    UPDATE dbo.Reservations SET Status = N'Released' WHERE IDCart = @IDCart AND IDOrder IS NULL AND Status = N'Active';

    UPDATE v SET ReservedStock = v.ReservedStock + u.Units
    FROM dbo.Variants AS v
    JOIN (SELECT sv.IDStockHolder, Units = SUM(ci.Quantity * sv.UnitsPerPack)
          FROM dbo.CartItems AS ci JOIN dbo.Variants AS sv ON sv.IDVariant = ci.IDVariant
          WHERE ci.IDCart = @IDCart GROUP BY sv.IDStockHolder) AS u ON u.IDStockHolder = v.IDVariant;

    INSERT INTO dbo.Reservations (IDCart, IDUser, Status, CreatedAt, ExpiresAt)
    VALUES (@IDCart, @IDUser, N'Active', @Now, DATEADD(MINUTE, @Minutes, @Now));
    SET @IDReservation = SCOPE_IDENTITY();

    INSERT INTO dbo.ReservationLines (IDReservation, IDVariant, Quantity)
    SELECT @IDReservation, IDVariant, Quantity FROM dbo.CartItems WHERE IDCart = @IDCart;
END;
GO

-- Deja un pedido como lo deja el backend .NET, sin ninguna de sus reglas: la creación se prueba allí y estas pruebas solo necesitan que
-- el pedido exista para probar lo que viene después (comprobantes, cobros, expiración y reembolsos). Con @IDBranch es una recogida; sin
-- ella, una entrega a la dirección de la cuenta. El descuento de un cupón lo dice quien llama.
CREATE PROCEDURE Test_Shop.SeedOrder
  @IDUser INT, @IDReservation INT, @IDPaymentMethod TINYINT, @Key NVARCHAR(64), @IDBranch INT = NULL, @IDBankAccount INT = NULL,
  @Discount DECIMAL(18,2) = 0, @Now DATETIME2(3) = '2030-06-01T12:05:00', @IDOrder INT = NULL OUTPUT, @IDPayment INT = NULL OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @IDCart INT = (SELECT IDCart FROM dbo.Reservations WHERE IDReservation = @IDReservation);
    DECLARE @IDCoupon INT = (SELECT IDCoupon FROM dbo.Carts WHERE IDCart = @IDCart);
    DECLARE @Kind NVARCHAR(10) = (SELECT Kind FROM dbo.PaymentMethods WHERE IDPaymentMethod = @IDPaymentMethod);
    DECLARE @Subtotal DECIMAL(18,2) = (SELECT SUM(ci.Quantity * v.Price) FROM dbo.CartItems AS ci
                                       JOIN dbo.Variants AS v ON v.IDVariant = ci.IDVariant WHERE ci.IDCart = @IDCart);
    DECLARE @Total DECIMAL(18,2) = @Subtotal - @Discount;
    DECLARE @Base DECIMAL(18,2) = ROUND(@Total / 1.12, 2);
    DECLARE @Date DATE = '2030-06-20';
    DECLARE @Expires DATETIME2(3) = CASE @Kind WHEN N'Card' THEN DATEADD(MINUTE, 15, @Now) WHEN N'Cash' THEN '2030-06-21T06:00:00'
                                               ELSE DATEADD(HOUR, 24, @Now) END;

    INSERT INTO dbo.Orders
      (OrderNumber, IDUser, IDOrderStatus, IDCoupon, CouponCode, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality,
       DeliveryDepartment, FulfilmentType, IDBranch, PickupBranchName, PickupBranchAddress, RequestedDeliveryDate, Subtotal, Discount,
       Shipping, Total, TaxableBase, Vat, CreatedAt)
    SELECT CONCAT(N'TMP-', @IDReservation), @IDUser, 1, @IDCoupon, (SELECT Code FROM dbo.Coupons WHERE IDCoupon = @IDCoupon),
           a.Recipient, a.Phone, a.Line1, a.Municipality, a.Department, IIF(@IDBranch IS NULL, N'Delivery', N'Pickup'), @IDBranch,
           b.Name, IIF(b.IDBranch IS NULL, NULL, CONCAT(b.Line1, N', ', b.Municipality, N', ', b.Department)), @Date, @Subtotal, @Discount, 0, @Total, @Base,
           @Total - @Base, @Now
    FROM (VALUES (1)) AS one (x)
    LEFT JOIN dbo.Addresses AS a ON @IDBranch IS NULL AND a.IDUser = @IDUser AND a.IsActive = 1
    LEFT JOIN dbo.Branches AS b ON b.IDBranch = @IDBranch;
    SET @IDOrder = SCOPE_IDENTITY();
    UPDATE dbo.Orders SET OrderNumber = CONCAT(N'PED-2030-', RIGHT(CONCAT(N'000000', @IDOrder), 6)) WHERE IDOrder = @IDOrder;

    -- El descuento entero va a la línea más cara: aquí importa que las líneas sumen el total, no el reparto
    INSERT INTO dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal)
    SELECT @IDOrder, v.IDVariant, p.IDCategory, v.SKU, p.Name, N'', ci.Quantity, v.Price, x.Discount, ci.Quantity * v.Price - x.Discount
    FROM dbo.CartItems AS ci
    JOIN dbo.Variants AS v ON v.IDVariant = ci.IDVariant
    JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
    CROSS APPLY (SELECT Discount = IIF(ci.IDCartItem = (SELECT TOP (1) c.IDCartItem FROM dbo.CartItems AS c
                                                        JOIN dbo.Variants AS w ON w.IDVariant = c.IDVariant
                                                        WHERE c.IDCart = @IDCart ORDER BY c.Quantity * w.Price DESC, c.IDCartItem),
                                       @Discount, 0)) AS x
    WHERE ci.IDCart = @IDCart;

    IF @IDCoupon IS NOT NULL
    BEGIN
        UPDATE dbo.Coupons SET UsageCount = UsageCount + 1 WHERE IDCoupon = @IDCoupon;
        INSERT INTO dbo.CouponUsages (IDCoupon, IDUser, IDOrder, DiscountAmount, CreatedAt) VALUES (@IDCoupon, @IDUser, @IDOrder, @Discount, @Now);
    END;

    INSERT INTO dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt, CreatedAt)
    VALUES (@IDOrder, @IDPaymentMethod, 1, @Total, @Key, @Expires, @Now);
    SET @IDPayment = SCOPE_IDENTITY();
    IF @Kind = N'Deposit'
        INSERT INTO dbo.PaymentDeposits (IDPayment, IDBankAccount) VALUES (@IDPayment, @IDBankAccount);
    INSERT INTO dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, IDUser, Source, CreatedAt)
    VALUES (@IDPayment, NULL, 1, @IDUser, N'Customer', @Now);
    INSERT INTO dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus, IDUser, CreatedAt) VALUES (@IDOrder, NULL, 1, @IDUser, @Now);

    UPDATE dbo.Reservations SET IDOrder = @IDOrder, ExpiresAt = @Expires WHERE IDReservation = @IDReservation;
    UPDATE dbo.Carts SET Status = N'Converted', LastActivityAt = @Now WHERE IDCart = @IDCart;
END;
GO

-- Pone una línea en el carrito de una cuenta o de un visitante, sin ninguna de las reglas del backend (existencia, personalización): el
-- carrito lo escribe .NET y estas pruebas solo necesitan que el estado exista para probar lo que lee el cobro
CREATE PROCEDURE Test_Shop.PutLine
  @IDUser INT = NULL, @GuestToken UNIQUEIDENTIFIER = NULL, @IDVariant INT, @Quantity INT, @Inscription NVARCHAR(60) = NULL,
  @Now DATETIME2(3) = NULL, @IDCart INT = NULL OUTPUT
AS
BEGIN
    SET @Now = ISNULL(@Now, SYSUTCDATETIME());
    SET @IDCart = (SELECT TOP (1) IDCart FROM dbo.Carts
                   WHERE Status = N'Active' AND ((@IDUser IS NOT NULL AND IDUser = @IDUser) OR (@IDUser IS NULL AND GuestToken = @GuestToken)));
    IF @IDCart IS NULL
    BEGIN
        INSERT INTO dbo.Carts (IDUser, GuestToken, Status, CreatedAt, LastActivityAt) VALUES (@IDUser, @GuestToken, N'Active', @Now, @Now);
        SET @IDCart = SCOPE_IDENTITY();
    END;
    UPDATE dbo.CartItems SET Quantity = @Quantity, Inscription = @Inscription WHERE IDCart = @IDCart AND IDVariant = @IDVariant;
    IF @@ROWCOUNT = 0
        INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity, Inscription) VALUES (@IDCart, @IDVariant, @Quantity, @Inscription);
    UPDATE dbo.Carts SET LastActivityAt = @Now WHERE IDCart = @IDCart;
END;
GO

CREATE FUNCTION Test_Shop.CartIdOf (@Email NVARCHAR(256)) RETURNS INT
AS
BEGIN
    RETURN (SELECT c.IDCart FROM dbo.Carts AS c JOIN dbo.Users AS u ON u.IDUser = c.IDUser WHERE u.Email = @Email AND c.Status = N'Active');
END;
GO

-- Una administradora y dos clientes; las categorías Cakes (con la hija Wedding cakes), Cookies y Cupcakes; y las variantes del
-- ejemplo numérico del diseño: A Q145.00, B Q45.00 y C Q55.45, más una de bodas de Q500.00 y tres de Q100.00 para repartos exactos.
-- Todas con 10 unidades, ingresadas directamente porque estas pruebas no ejercitan el libro de inventario.
CREATE PROCEDURE Test_Shop.CreateStore
AS
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 1) INSERT INTO dbo.Roles (IDRole, Name) VALUES (1, N'Customer');
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 3) INSERT INTO dbo.Roles (IDRole, Name) VALUES (3, N'Administrator');

    -- La configuración viene de la semilla; se asegura por si la prueba corre sin semillas
    IF NOT EXISTS (SELECT 1 FROM dbo.Configuration WHERE SettingKey = N'VatRate') INSERT INTO dbo.Configuration VALUES (N'VatRate', N'12');
    IF NOT EXISTS (SELECT 1 FROM dbo.Configuration WHERE SettingKey = N'ReservationMinutes') INSERT INTO dbo.Configuration VALUES (N'ReservationMinutes', N'15');

    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
    VALUES (3, N'admin@shopcart.test', N'not-a-real-hash', N'Test Admin'),
           (1, N'ana@shopcart.test', N'not-a-real-hash', N'Ana'),
           (1, N'luis@shopcart.test', N'not-a-real-hash', N'Luis');

    INSERT INTO dbo.Categories (Name) VALUES (N'Cakes'), (N'Cookies'), (N'Cupcakes');
    INSERT INTO dbo.Categories (Name, IDParentCategory) SELECT N'Wedding cakes', IDCategory FROM dbo.Categories WHERE Name = N'Cakes';

    INSERT INTO dbo.Products (IDCategory, Name)
    SELECT c.IDCategory, p.Name
    FROM (VALUES (N'Cakes', N'Milk cake'), (N'Cookies', N'Oat cookies'), (N'Cupcakes', N'Velvet cupcakes'),
                 (N'Wedding cakes', N'Wedding tier'), (N'Cakes', N'Equal share')) AS p (Category, Name)
    JOIN dbo.Categories AS c ON c.Name = p.Category;

    INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock)
    SELECT pr.IDProduct, v.SKU, v.Price, 10
    FROM (VALUES (N'Milk cake', N'A-CAKE', 145.00), (N'Oat cookies', N'B-COOKIE', 45.00), (N'Velvet cupcakes', N'C-CUPCAKE', 55.45),
                 (N'Wedding tier', N'W-WEDDING', 500.00),
                 (N'Equal share', N'EQ-1', 100.00), (N'Equal share', N'EQ-2', 100.00), (N'Equal share', N'EQ-3', 100.00)) AS v (Product, SKU, Price)
    JOIN dbo.Products AS pr ON pr.Name = v.Product;
END;
GO

-- Una cuenta de invitado, por la vista que usa el backend (V0036). Sin correo recibe uno inventado de un dominio reservado, como hace el backend.
CREATE PROCEDURE Test_Shop.NewGuest @IDUser INT OUTPUT, @Email NVARCHAR(256) = NULL, @FullName NVARCHAR(120) = N'Guest', @Phone NVARCHAR(20) = NULL
AS
BEGIN
    SET @Email = COALESCE(@Email, CONCAT(N'guest-', LOWER(REPLACE(CONVERT(CHAR(36), NEWID()), N'-', N'')), N'@guest.invalid'));
    INSERT INTO dbo.VW_Guest_Accounts (IDRole, Email, PasswordHash, FullName, Phone, IsGuest) VALUES (1, @Email, N'!', @FullName, @Phone, 1);
    SET @IDUser = SCOPE_IDENTITY();
END;
GO

-- Datos que las pruebas necesitan y que la aplicación crea desde el backend .NET
CREATE PROCEDURE Test_Shop.NewAddress @IDUser INT, @IDAddress INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department)
    VALUES (@IDUser, N'Home', N'Ana', N'55550000', N'5th Avenue 10-20', N'Guatemala', N'Guatemala');
    SET @IDAddress = SCOPE_IDENTITY();
END;
GO

-- El efectivo solo vale para recoger, como lo exige la restricción de la tabla
CREATE PROCEDURE Test_Shop.NewPaymentMethod @Kind NVARCHAR(10), @Title NVARCHAR(80), @IDPaymentMethod TINYINT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET @IDPaymentMethod = (SELECT ISNULL(MAX(IDPaymentMethod), 0) + 1 FROM dbo.PaymentMethods);
    INSERT INTO dbo.PaymentMethods (IDPaymentMethod, Code, Name, Kind, Title, AppliesToDelivery, AppliesToPickup)
    VALUES (@IDPaymentMethod, CONCAT(UPPER(@Kind), N'_', @IDPaymentMethod), @Title, @Kind, @Title,
            CASE WHEN @Kind = N'Cash' THEN 0 ELSE 1 END, 1);
END;
GO
