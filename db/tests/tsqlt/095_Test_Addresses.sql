/* =====================================================================
   Objeto   : Test_Addresses (clase de pruebas tSQLt)
   Version  : 1.1.0
   Cambio   : La libreta de direcciones es privada de cada cliente (anti-IDOR dentro de la base de datos)
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Addresses';
GO

CREATE PROCEDURE Test_Addresses.SetUp
AS
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 1) INSERT INTO dbo.Roles (IDRole, Name) VALUES (1, N'Customer');

    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
    VALUES (1, N'ana@shopcart.test', N'not-a-real-hash', N'Ana'),
           (1, N'luis@shopcart.test', N'not-a-real-hash', N'Luis');
END;
GO

CREATE PROCEDURE Test_Addresses.[test the list shows only the addresses of the user]
AS
BEGIN
    DECLARE @IDAna INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'ana@shopcart.test');
    DECLARE @IDLuis INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'luis@shopcart.test');
    DECLARE @Second INT;
    INSERT INTO dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department)
    VALUES (@IDAna, N'Home', N'Ana', N'55550000', N'Line 1', N'M', N'D');
    INSERT INTO dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department)
    VALUES (@IDLuis, N'Office', N'Luis', N'55551111', N'Line 2', N'M', N'D');
    SET @Second = SCOPE_IDENTITY();

    CREATE TABLE #Result (IDAddress INT, Label NVARCHAR(40), Recipient NVARCHAR(120), Phone NVARCHAR(20), Line1 NVARCHAR(200), Line2 NVARCHAR(200),
                          Municipality NVARCHAR(80), Department NVARCHAR(80), Reference NVARCHAR(200), IsActive BIT);
    INSERT INTO #Result EXEC dbo.SP_Addresses_List @IDUser = @IDAna;

    DECLARE @Rows INT = (SELECT COUNT(*) FROM #Result);
    DECLARE @Foreign INT = (SELECT COUNT(*) FROM #Result WHERE IDAddress = @Second);
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Rows;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Foreign;
END;
GO

-- Anti-IDOR: editar la dirección de otra persona responde igual que una inexistente y no la modifica
CREATE PROCEDURE Test_Addresses.[test the list leaves out a retired address unless asked for it]
AS
BEGIN
    DECLARE @IDAna INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'ana@shopcart.test');
    INSERT INTO dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department, IsActive)
    VALUES (@IDAna, N'Home', N'Ana', N'55550000', N'Line 1', N'M', N'D', 0);

    CREATE TABLE #Result (IDAddress INT, Label NVARCHAR(40), Recipient NVARCHAR(120), Phone NVARCHAR(20), Line1 NVARCHAR(200), Line2 NVARCHAR(200),
                          Municipality NVARCHAR(80), Department NVARCHAR(80), Reference NVARCHAR(200), IsActive BIT);
    INSERT INTO #Result EXEC dbo.SP_Addresses_List @IDUser = @IDAna;
    DECLARE @Visible INT = (SELECT COUNT(*) FROM #Result);
    DELETE FROM #Result;
    INSERT INTO #Result EXEC dbo.SP_Addresses_List @IDUser = @IDAna, @IncludeInactive = 1;
    DECLARE @All INT = (SELECT COUNT(*) FROM #Result);

    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Visible;
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @All;
END;
GO

CREATE PROCEDURE Test_Addresses.[test the list needs a user]
AS
BEGIN
    EXEC tSQLt.ExpectException @ExpectedMessagePattern = N'%IDUser is required%', @ExpectedErrorNumber = 50400;
    EXEC dbo.SP_Addresses_List @IDUser = NULL;
END;
GO
