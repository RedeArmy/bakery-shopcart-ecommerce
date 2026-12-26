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

-- Cobro en sucursal ----------------------------------------------------------------------------

-- Lista de cobros en efectivo ---------------------------------------------------------------------
