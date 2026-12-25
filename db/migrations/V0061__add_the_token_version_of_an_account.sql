/* =====================================================================
   Migración : V0061__add_the_token_version_of_an_account
   Cambio    : Cada cuenta lleva la versión de sus tokens de acceso. El token la trae (claim «ver») y las peticiones del personal y las
               escrituras comprueban que sigue siendo la de la cuenta: subirla deja sin efecto los tokens que ya salieron.
   Forward   : Columna nueva con valor por defecto 0, que es también lo que vale un token sin «ver», y dos permisos de columna.
   Rollback  : REVOKE de los permisos, DROP CONSTRAINT DF_Users_TokenVersion y DROP COLUMN TokenVersion.
   ===================================================================== */
ALTER TABLE dbo.Users ADD TokenVersion INT NOT NULL CONSTRAINT DF_Users_TokenVersion DEFAULT 0;
GO

GRANT SELECT (TokenVersion) ON dbo.Users TO shopcart_reader;
GRANT UPDATE (TokenVersion) ON dbo.Users TO shopcart_writer;
