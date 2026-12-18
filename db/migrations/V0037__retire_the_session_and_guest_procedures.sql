/* =====================================================================
   Migración : V0037__retire_the_session_and_guest_procedures
   Cambio    : El inicio de sesión, la renovación y el cierre de sesión, la activación de cuentas y las cuentas de invitado ya
               las sirve el backend en .NET con sentencias propias, y Express dejó de llamar a estos procedimientos. Se retiran
               los diez: la consulta de credenciales, el conteo de intentos fallidos, el registro del acceso correcto, el guardado,
               la rotación y la revocación de tokens, la consulta del perfil, el cambio de estado de una cuenta y las dos
               operaciones de las cuentas de invitado.
   Forward   : Solo borra procedimientos; ninguna tabla ni dato se toca. Para volver atrás basta restaurar los archivos de
               db/objects/procedures desde el historial de git y aplicar de nuevo. Los que las pruebas de .NET usan como oráculo
               de paridad pasaron a dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Users_GetByEmail;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Users_RecordFailedAttempt;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Users_RecordSuccessfulLogin;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Users_SetStatus;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Users_GetById;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Users_CreateGuest;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Users_SetGuestContact;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Tokens_Save;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Tokens_Rotate;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Tokens_RevokeFamily;
GO

-- El runner lleva el registro de los objetos programables vigentes: al retirarlos dejan de estar vigentes, si no `db:verify` los daría
-- por faltantes. El historial de sus versiones se conserva.
UPDATE dbo.ObjectVersions
SET IsCurrent = 0
WHERE ObjectName IN (N'dbo.SP_Users_GetByEmail', N'dbo.SP_Users_RecordFailedAttempt', N'dbo.SP_Users_RecordSuccessfulLogin',
                     N'dbo.SP_Users_SetStatus', N'dbo.SP_Users_GetById', N'dbo.SP_Users_CreateGuest',
                     N'dbo.SP_Users_SetGuestContact', N'dbo.SP_Tokens_Save', N'dbo.SP_Tokens_Rotate', N'dbo.SP_Tokens_RevokeFamily')
  AND IsCurrent = 1;
GO
