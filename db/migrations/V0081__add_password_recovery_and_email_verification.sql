/* =====================================================================
   Migración  : V0081__add_password_recovery_and_email_verification
   Propósito  : Recuperar y cambiar la contraseña y verificar el correo (TD-42). Los enlaces llevan un valor de un solo uso del que
                solo se guarda el resumen. La cuenta de la aplicación puede ahora cambiar PasswordHash y EmailVerifiedAt.
   Rollback   : REVOKE UPDATE (PasswordHash, EmailVerifiedAt) ON dbo.Users FROM shopcart_writer; DROP VIEW dbo.VW_Purge_UserTokens;
                DROP TABLE dbo.UserTokens; ALTER TABLE dbo.Users DROP COLUMN EmailVerifiedAt; DROP INDEX IX_Outbox_Reference ON dbo.Outbox
   ===================================================================== */

ALTER TABLE dbo.Users ADD EmailVerifiedAt DATETIME2(3) NULL;

CREATE TABLE dbo.UserTokens (
  IDUserToken BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_UserTokens PRIMARY KEY,
  IDUser      INT          NOT NULL CONSTRAINT FK_UserTokens_Users REFERENCES dbo.Users (IDUser),
  Purpose     NVARCHAR(20) NOT NULL CONSTRAINT CK_UserTokens_Purpose CHECK (Purpose IN (N'PasswordReset', N'EmailVerification')),
  TokenHash   CHAR(64)     NOT NULL CONSTRAINT UQ_UserTokens_Hash UNIQUE,
  ExpiresAt   DATETIME2(3) NOT NULL,
  UsedAt      DATETIME2(3) NULL
);
CREATE INDEX IX_UserTokens_User ON dbo.UserTokens (IDUser, Purpose);
CREATE INDEX IX_Outbox_Reference ON dbo.Outbox (Reference, Kind, CreatedAt);
GO
CREATE VIEW dbo.VW_Purge_UserTokens
AS
  SELECT IDUserToken, ExpiresAt FROM dbo.UserTokens WHERE ExpiresAt < DATEADD(DAY, -1, SYSUTCDATETIME());
GO
GRANT SELECT, INSERT ON dbo.UserTokens TO shopcart_writer;
GRANT UPDATE (UsedAt) ON dbo.UserTokens TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_UserTokens TO shopcart_writer;
GRANT SELECT (EmailVerifiedAt) ON dbo.Users TO shopcart_writer;
GRANT SELECT (EmailVerifiedAt) ON dbo.Users TO shopcart_reader;
GRANT UPDATE (PasswordHash, EmailVerifiedAt) ON dbo.Users TO shopcart_writer;
