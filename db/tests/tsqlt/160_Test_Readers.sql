/* =====================================================================
   Objeto   : Test_Readers (clase de pruebas tSQLt)
   Version  : 1.1.0
   Cambio   : Consultas del pedido y del pago, cola de depósitos, cuentas bancarias, auditoría y versiones de objetos
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023).
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Readers';
GO

CREATE PROCEDURE Test_Readers.SetUp
AS
BEGIN
    EXEC Test_Lifecycle.SetUp;
END;
GO

-- Ayudas ------------------------------------------------------------------------------------

-- Cola de depósitos ---------------------------------------------------------------------------

-- Cuentas bancarias ---------------------------------------------------------------------------

-- Versiones ----------------------------------------------------------------------------------

CREATE PROCEDURE Test_Readers.[test the object versions list only the current version of each object]
AS
BEGIN
    EXEC tSQLt.FakeTable @TableName = N'dbo.ObjectVersions';
    INSERT INTO dbo.ObjectVersions (ObjectName, ObjectType, Version, Change, IsCurrent)
    VALUES (N'SP_A', 'P', N'1.0.0', N'first', 0), (N'SP_A', 'P', N'1.1.0', N'second', 1), (N'SP_B', 'P', N'1.0.0', N'only', 1);

    CREATE TABLE #Result (ObjectName SYSNAME, ObjectType CHAR(2), Version NVARCHAR(20), Change NVARCHAR(300));
    INSERT INTO #Result EXEC dbo.SP_System_ListObjectVersions;

    DECLARE @Rows INT = (SELECT COUNT(*) FROM #Result), @Version NVARCHAR(20) = (SELECT Version FROM #Result WHERE ObjectName = N'SP_A');
    EXEC tSQLt.AssertEquals @Expected = 2, @Actual = @Rows;
    EXEC tSQLt.AssertEqualsString @Expected = N'1.1.0', @Actual = @Version;
END;
GO
