/* =====================================================================
   Objeto   : Test_EmailKey (clase de pruebas tSQLt)
   Version  : 1.0.0
   Cambio   : Clave normalizada del correo (V0014) y el límite de cupones por cliente que se apoya en ella
   Autor    : Equipo ShopCart   Fecha: 2026-11-06
   Compat   : Solo CI; nunca se instala en la base entregada (ADR-0023)
   ===================================================================== */
EXEC tSQLt.NewTestClass 'Test_EmailKey';
GO

CREATE PROCEDURE Test_EmailKey.SetUp
AS
BEGIN
    EXEC Test_Orders.SetUp;
END;
GO

-- Un correo y la clave que se espera de él; se inserta como cuenta real
CREATE PROCEDURE Test_EmailKey.AssertKey @Email NVARCHAR(256), @Expected NVARCHAR(256)
AS
BEGIN
    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, @Email, N'not-a-real-hash', N'Key test');
    DECLARE @Actual NVARCHAR(256) = (SELECT EmailKey FROM dbo.Users WHERE Email = @Email);
    EXEC tSQLt.AssertEqualsString @Expected = @Expected, @Actual = @Actual;
END;
GO

-- Normalización --------------------------------------------------------------------------------

CREATE PROCEDURE Test_EmailKey.[test the key is lower case]
AS
BEGIN
    EXEC Test_EmailKey.AssertKey @Email = N'Maria.LOPEZ@Example.COM', @Expected = N'maria.lopez@example.com';
END;
GO

CREATE PROCEDURE Test_EmailKey.[test the plus tag is removed from the local part]
AS
BEGIN
    EXEC Test_EmailKey.AssertKey @Email = N'john.doe+promo@example.com', @Expected = N'john.doe@example.com';
    EXEC Test_EmailKey.AssertKey @Email = N'a+b+c@example.com', @Expected = N'a@example.com';
END;
GO

CREATE PROCEDURE Test_EmailKey.[test gmail ignores dots and googlemail is the same domain]
AS
BEGIN
    EXEC Test_EmailKey.AssertKey @Email = N'Ana.Lopez+offer@Gmail.com', @Expected = N'analopez@gmail.com';
    EXEC Test_EmailKey.AssertKey @Email = N'a.n.a.l.o.p.e.z@googlemail.com', @Expected = N'analopez@gmail.com';
END;
GO

CREATE PROCEDURE Test_EmailKey.[test the dots count in other domains because they can be different people]
AS
BEGIN
    EXEC Test_EmailKey.AssertKey @Email = N'john.doe@example.com', @Expected = N'john.doe@example.com';
    EXEC Test_EmailKey.AssertKey @Email = N'johndoe@example.com', @Expected = N'johndoe@example.com';
END;
GO

CREATE PROCEDURE Test_EmailKey.[test a leading plus is not a tag]
AS
BEGIN
    EXEC Test_EmailKey.AssertKey @Email = N'+tag@example.com', @Expected = N'+tag@example.com';
END;
GO

CREATE PROCEDURE Test_EmailKey.[test an invented guest email has its own key]
AS
BEGIN
    DECLARE @First INT, @Second INT;
    EXEC Test_Shop.NewGuest @IDUser = @First OUTPUT;
    EXEC Test_Shop.NewGuest @IDUser = @Second OUTPUT;
    DECLARE @Distinct INT = (SELECT COUNT(DISTINCT EmailKey) FROM dbo.Users WHERE IDUser IN (@First, @Second));
    EXEC tSQLt.AssertEquals @Expected = 2, @Actual = @Distinct;
END;
GO

CREATE PROCEDURE Test_EmailKey.[test an alias is still a different account because the email stays unique]
AS
BEGIN
    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'alias.owner+one@example.com', N'not-a-real-hash', N'One');
    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'alias.owner+two@example.com', N'not-a-real-hash', N'Two');
    DECLARE @Accounts INT = (SELECT COUNT(*) FROM dbo.Users WHERE EmailKey = N'alias.owner@example.com');
    EXEC tSQLt.AssertEquals @Expected = 2, @Actual = @Accounts;
END;
GO
