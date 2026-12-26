/* =====================================================================
   Objeto   : Test_Inventory (clase de pruebas tSQLt)
   Version  : 1.0.0
   Cambio   : Reservas de stock: límites de los datos, liberación y vencimiento. Apartar es del backend .NET
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023). La carrera real entre conexiones no se puede
              probar dentro de una transacción de tSQLt: la cubre npm run sql:concurrency (db/tests/scripts/run-concurrency.ts).
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Inventory';
GO

-- Cliente del fixture con un carrito activo de 2 unidades de FIXTURE-SKU, que tiene 5 en existencia
CREATE PROCEDURE Test_Inventory.SetUp
AS
BEGIN
    EXEC Test_Fixtures.CreateBaseData;

    -- La ventana viene de la semilla de configuración; se asegura por si la prueba corre sin semillas
    IF NOT EXISTS (SELECT 1 FROM dbo.Configuration WHERE SettingKey = N'ReservationMinutes')
        INSERT INTO dbo.Configuration (SettingKey, SettingValue) VALUES (N'ReservationMinutes', N'15');

    INSERT INTO dbo.Carts (IDUser, Status)
    SELECT IDUser, N'Active' FROM dbo.Users WHERE Email = N'fixture.customer@shopcart.test';

    INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity)
    SELECT c.IDCart, v.IDVariant, 2
    FROM dbo.Carts AS c
    JOIN dbo.Users AS u ON u.IDUser = c.IDUser AND u.Email = N'fixture.customer@shopcart.test'
    CROSS JOIN dbo.Variants AS v
    WHERE v.SKU = N'FIXTURE-SKU';
END;
GO
-- Datos ------------------------------------------------------------------------------------

-- Segunda línea de defensa: aunque un procedimiento defectuoso lo intentara, los datos lo rechazan
CREATE PROCEDURE Test_Inventory.[test the data refuse a second active reservation for the same cart]
AS
BEGIN
    DECLARE @IDUser INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'fixture.customer@shopcart.test');
    DECLARE @IDCart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = @IDUser);
    INSERT INTO dbo.Reservations (IDCart, IDUser, Status, ExpiresAt) VALUES (@IDCart, @IDUser, N'Active', '2030-01-01');

    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%UX_Reservations_OneActivePerCart%', @ExpectedErrorNumber = 2601;
    INSERT INTO dbo.Reservations (IDCart, IDUser, Status, ExpiresAt) VALUES (@IDCart, @IDUser, N'Active', '2030-01-02');
END;
GO

-- Expirar ------------------------------------------------------------------------------------
