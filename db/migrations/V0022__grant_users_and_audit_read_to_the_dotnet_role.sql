/* =====================================================================
   Migración : V0022__grant_users_and_audit_read_to_the_dotnet_role
   Cambio    : La lista de cuentas y la bitácora del administrador pasan al backend en .NET, que las lee con EF Core. Concede al rol
               shopcart_reader (V0020) SELECT sobre dbo.AuditLog y dbo.Roles, y sobre dbo.Users solo por columnas: las que la lista
               de cuentas muestra. PasswordHash, FailedAttempts y EmailKey quedan fuera, de modo que ni un error del código .NET puede
               leer un hash de contraseña con la cuenta de la aplicación.
   Forward   : Solo agrega permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta procedimientos.
   ===================================================================== */

GRANT SELECT ON dbo.Roles TO shopcart_reader;
GRANT SELECT ON dbo.AuditLog TO shopcart_reader;
GRANT SELECT (IDUser, IDRole, Email, FullName, Phone, IsActive, LockedUntil, CreatedAt, IsGuest) ON dbo.Users TO shopcart_reader;
GO
