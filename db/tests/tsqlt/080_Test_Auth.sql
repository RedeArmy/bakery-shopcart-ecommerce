/* =====================================================================
   Objeto   : Test_Auth (clase de pruebas tSQLt)
   Version  : 1.4.0
   Cambio   : Alta de clientes por la vista (V0033). El inicio de sesión, el bloqueo, los tokens y la activación de cuentas los sirve .NET y los prueba su suite
   Autor    : Equipo ShopCart   Fecha: 2026-10-30
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_Auth';
GO

-- Un administrador y una cliente. Los roles se insertan solo si faltan, por si la prueba corre sin semillas.
CREATE PROCEDURE Test_Auth.SetUp
AS
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 1) INSERT INTO dbo.Roles (IDRole, Name) VALUES (1, N'Customer');
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 2) INSERT INTO dbo.Roles (IDRole, Name) VALUES (2, N'Operator');
    IF NOT EXISTS (SELECT 1 FROM dbo.Roles WHERE IDRole = 3) INSERT INTO dbo.Roles (IDRole, Name) VALUES (3, N'Administrator');

    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
    VALUES (3, N'admin@shopcart.test', N'not-a-real-hash', N'Test Admin'),
           (1, N'customer@shopcart.test', N'not-a-real-hash', N'Test Customer');
END;
GO

-- Alta de clientes (V0033) -----------------------------------------------------------------

CREATE PROCEDURE Test_Auth.[test the registration view stores a customer]
AS
BEGIN
    INSERT INTO dbo.VW_Customer_Registrations (IDRole, Email, PasswordHash, FullName) VALUES (1, N'nueva@shopcart.test', N'hash', N'New customer');

    DECLARE @Role INT = (SELECT IDRole FROM dbo.Users WHERE Email = N'nueva@shopcart.test');
    EXEC tSQLt.AssertEquals @Expected = 1, @Actual = @Role;
END;
GO

CREATE PROCEDURE Test_Auth.[test the registration view refuses an account that is not a customer]
AS
BEGIN
    DECLARE @Refused INT = 0;
    BEGIN TRY INSERT INTO dbo.VW_Customer_Registrations (IDRole, Email, PasswordHash, FullName) VALUES (3, N'intruso@shopcart.test', N'hash', N'Intruder'); END TRY
    BEGIN CATCH SET @Refused = ERROR_NUMBER(); END CATCH;
    DECLARE @Rows INT = (SELECT COUNT(*) FROM dbo.Users WHERE Email = N'intruso@shopcart.test');

    EXEC tSQLt.AssertEquals @Expected = 550, @Actual = @Refused;
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Rows;
END;
GO

-- Estado de la cuenta que Express comprueba antes de aceptar un token (V0061) ---------------------

CREATE PROCEDURE Test_Auth.[test the token state gives whether the account is active and its token version]
AS
BEGIN
    UPDATE dbo.Users SET IsActive = 0, TokenVersion = 3 WHERE Email = N'customer@shopcart.test';
    DECLARE @IDUser INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'customer@shopcart.test');

    CREATE TABLE #Actual (IsActive BIT, TokenVersion INT);
    INSERT INTO #Actual EXEC dbo.SP_Users_GetTokenState @IDUser = @IDUser;

    SELECT TOP (0) IsActive, TokenVersion INTO #Expected FROM #Actual;
    INSERT INTO #Expected VALUES (0, 3);
    EXEC tSQLt.AssertEqualsTable @Expected = N'#Expected', @Actual = N'#Actual';
END;
GO

CREATE PROCEDURE Test_Auth.[test the token state of an account that does not exist has no row]
AS
BEGIN
    CREATE TABLE #Actual (IsActive BIT, TokenVersion INT);
    INSERT INTO #Actual EXEC dbo.SP_Users_GetTokenState @IDUser = -1;

    DECLARE @Rows INT = (SELECT COUNT(*) FROM #Actual);
    EXEC tSQLt.AssertEquals @Expected = 0, @Actual = @Rows;
END;
GO
