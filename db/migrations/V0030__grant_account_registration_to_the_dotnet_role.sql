/* =====================================================================
   Migración : V0030__grant_account_registration_to_the_dotnet_role
   Cambio    : El alta de cuentas de cliente pasa al backend en .NET. Concede a shopcart_writer insertar en dbo.Users. Sigue
               sin poder leer el hash de la contraseña, actualizar ni borrar una cuenta.
   Forward   : Solo concede el permiso; ninguna tabla ni dato se toca. El inicio de sesión sigue en Express.
   Riesgo    : SQL Server no limita un INSERT por columnas ni por valores: el rol de una cuenta nueva lo fija el código, que
               solo crea clientes. SP_Users_Register lo garantizaba dentro de la base.
   ===================================================================== */

GRANT INSERT ON dbo.Users TO shopcart_writer;
GO
