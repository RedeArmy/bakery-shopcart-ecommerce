/* =====================================================================
   Migración : V0033__restrict_account_registration_to_customers
   Cambio    : El alta de cuentas del backend en .NET entra por una vista que solo admite clientes, en lugar de la tabla. V0030
               le dio a shopcart_writer INSERT sobre dbo.Users y SQL Server no limita un INSERT por valores: con ese permiso la
               cuenta de la aplicación podía crear un administrador. WITH CHECK OPTION hace que la base rechace cualquier fila
               que no sea de un cliente (rol 1, no invitado), sin lógica propia: es una restricción, no un procedimiento.
   Forward   : Crea la vista, retira el INSERT sobre la tabla y lo concede sobre la vista. SELECT (IDUser) en la vista es lo que
               necesita EF Core para leer el identificador de la cuenta recién creada. Ninguna tabla ni dato se toca. El
               ejecutor, las pruebas y la semilla de demostración usan el login de migración, que no pasa por esto.
   Rollback  : GRANT INSERT ON dbo.Users TO shopcart_writer; y borrar la vista.
   ===================================================================== */

CREATE VIEW dbo.VW_Customer_Registrations
AS
SELECT IDUser, IDRole, Email, PasswordHash, FullName, Phone
FROM dbo.Users
WHERE IDRole = 1 AND IsGuest = 0
WITH CHECK OPTION;
GO

REVOKE INSERT ON dbo.Users FROM shopcart_writer;
GO

GRANT INSERT ON dbo.VW_Customer_Registrations TO shopcart_writer;
GRANT SELECT (IDUser) ON dbo.VW_Customer_Registrations TO shopcart_writer;
GO
