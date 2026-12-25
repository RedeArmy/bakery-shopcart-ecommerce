/* =====================================================================
   Objeto   : Test_ProofFiles (clase de pruebas tSQLt)
   Version  : 1.0.0
   Cambio   : Las claves de archivo que ningún comprobante respalda
   Autor    : Equipo ShopCart   Fecha: 2026-12-25
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
-- cspell:disable
EXEC tSQLt.NewTestClass 'Test_ProofFiles';
GO

CREATE PROCEDURE Test_ProofFiles.[test only the keys without a proof are returned]
AS
BEGIN
    EXEC tSQLt.FakeTable 'dbo.PaymentProofs';
    INSERT INTO dbo.PaymentProofs (StorageKey) VALUES (N'used');

    CREATE TABLE #Actual (StorageKey NVARCHAR(100));
    INSERT INTO #Actual EXEC dbo.SP_Payments_ListUnreferencedProofKeys @Keys = N'["used","lost"]';

    CREATE TABLE #Expected (StorageKey NVARCHAR(100));
    INSERT INTO #Expected VALUES (N'lost');
    EXEC tSQLt.AssertEqualsTable '#Expected', '#Actual';
END;
GO

CREATE PROCEDURE Test_ProofFiles.[test anything that is not a list of keys is refused]
AS
BEGIN
    EXEC tSQLt.ExpectException @ExpectedMessage = N'Keys must be a JSON array.', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Payments_ListUnreferencedProofKeys @Keys = N'{"a":"b"}';
END;
GO
