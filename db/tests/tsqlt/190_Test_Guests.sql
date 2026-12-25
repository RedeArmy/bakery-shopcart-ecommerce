/* =====================================================================
   Objeto   : Test_Guests (clase de pruebas tSQLt)
   Version  : 1.3.0
   Cambio   : Cuentas de invitado: la vista de alta y contacto (V0036), cuentas reales (el pedido de un invitado lo prueba el backend .NET)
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
