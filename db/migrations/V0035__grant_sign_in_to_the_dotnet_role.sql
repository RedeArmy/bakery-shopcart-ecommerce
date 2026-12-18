/* =====================================================================
   Migración : V0035__grant_sign_in_to_the_dotnet_role
   Cambio    : El inicio de sesión pasa al backend en .NET: comprobar la contraseña, llevar la cuenta de intentos fallidos y
               emitir, rotar y revocar los tokens de refresco. Concede a shopcart_writer leer el hash de la contraseña y los
               intentos fallidos de dbo.Users (necesarios para verificar y para contar), y trabajar con dbo.RefreshTokens: leer,
               insertar y marcar la sustitución de un token. La fecha de revocación ya la podía actualizar (V0034).
   Forward   : Solo concede permisos; ninguna tabla ni dato se toca. El cierre de sesión y el alta de invitados siguen en Express.
   Riesgo    : La cuenta de la aplicación ahora puede leer los hashes de las contraseñas: es inherente a verificar en el código
               y la contrapartida de no tener lógica en la base. No puede cambiar el hash ni el rol de ninguna cuenta (UPDATE
               sigue limitado por columna) ni borrar tokens.
   Rollback  : REVOKE de lo concedido aquí.
   ===================================================================== */

GRANT SELECT (PasswordHash, FailedAttempts) ON dbo.Users TO shopcart_writer;
GRANT SELECT, INSERT ON dbo.RefreshTokens TO shopcart_writer;
GRANT UPDATE (IDReplacedBy) ON dbo.RefreshTokens TO shopcart_writer;
GO
