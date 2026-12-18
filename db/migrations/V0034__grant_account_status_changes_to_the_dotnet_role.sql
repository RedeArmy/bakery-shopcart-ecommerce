/* =====================================================================
   Migración : V0034__grant_account_status_changes_to_the_dotnet_role
   Cambio    : Activar o desactivar una cuenta pasa al backend en .NET. Concede a shopcart_writer actualizar de dbo.Users solo el
               estado, los intentos fallidos y el bloqueo (nunca el rol ni el hash), y revocar los tokens de refresco de la cuenta
               que se desactiva: actualizar la fecha de revocación y leer el dueño y esa fecha para filtrar.
   Forward   : Solo concede permisos; ninguna tabla ni dato se toca. El inicio de sesión sigue en Express por procedimientos.
   Riesgo    : UPDATE sí se limita por columna en SQL Server (INSERT no, ver V0033): sin IDRole en la lista, la cuenta de la
               aplicación no puede cambiar el rol de ninguna cuenta.
   ===================================================================== */

GRANT UPDATE (IsActive, FailedAttempts, LockedUntil) ON dbo.Users TO shopcart_writer;
GRANT SELECT (IDUser, RevokedAt), UPDATE (RevokedAt) ON dbo.RefreshTokens TO shopcart_writer;
GO
