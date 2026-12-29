/* =====================================================================
   Objeto   : Test_Jobs (clase de pruebas tSQLt)
   Version  : 1.0.0
   Cambio   : El listado de discrepancias de la conciliación
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023). El trabajo corre en .NET y se prueba allí.
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Jobs';
GO

CREATE PROCEDURE Test_Jobs.SetUp
AS
BEGIN
    EXEC Test_Lifecycle.SetUp;
END;
GO

-- Conciliación -------------------------------------------------------------------------------

CREATE PROCEDURE Test_Jobs.[test the reconciliation list shows both sources and honours its limit]
AS
BEGIN
    DECLARE @IDOrder INT, @IDPayment INT;
    EXEC Test_Lifecycle.Make @Email = N'ana@shopcart.test', @SKU = N'A-CAKE', @Quantity = 1, @Key = N'key-1', @To = 2, @IDOrder = @IDOrder OUTPUT, @IDPayment = @IDPayment OUTPUT;
    INSERT INTO dbo.Refunds (IDPayment, Amount, Reason, Status) VALUES (@IDPayment, 999.00, N'Tampered', N'Pending');

    CREATE TABLE #All (Source NVARCHAR(10), [Check] NVARCHAR(30), EntityKey NVARCHAR(40), Expected VARCHAR(25), Actual VARCHAR(25));
    SELECT * INTO #Few FROM #All;
    INSERT INTO #All EXEC dbo.SP_Reconciliation_List;
    INSERT INTO #Few EXEC dbo.SP_Reconciliation_List @Limit = 2;

    DECLARE @Sources INT = (SELECT COUNT(DISTINCT Source) FROM #All), @FewRows INT = (SELECT COUNT(*) FROM #Few);
    DECLARE @FirstSource NVARCHAR(10) = (SELECT TOP (1) Source FROM #All ORDER BY Source, [Check], EntityKey);
    EXEC tSQLt.AssertEquals @Expected = 2, @Actual = @Sources;
    EXEC tSQLt.AssertEquals @Expected = 2, @Actual = @FewRows;
    EXEC tSQLt.AssertEqualsString @Expected = N'Amounts', @Actual = @FirstSource;
END;
GO

CREATE PROCEDURE Test_Jobs.[test the reconciliation list refuses a limit outside the range]
AS
BEGIN
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%Limit must be between%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Reconciliation_List @Limit = 501;
END;
GO
