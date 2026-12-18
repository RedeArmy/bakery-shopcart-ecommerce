/* =====================================================================
   Migración : V0036__restrict_guest_accounts_to_a_view
   Cambio    : Las cuentas de invitado pasan al backend en .NET: crear la cuenta de quien compra sin registrarse y guardar sus datos
               de contacto. Como en V0033, SQL Server no limita un INSERT ni un UPDATE por valores sobre una tabla, así que el acceso
               entra por una vista con WITH CHECK OPTION que solo admite invitados: rol de cliente, IsGuest = 1 y la contraseña
               inutilizable '!' (ningún hash la produce, así que esa cuenta nunca inicia sesión). Una fila que no cumpla esto la rechaza
               la base, sin lógica propia: es una restricción, no un procedimiento.
   Forward   : Crea la vista y concede INSERT y UPDATE (Email, FullName, Phone) sobre ella. SELECT (IDUser) es lo que necesita EF Core
               para leer el identificador de la cuenta creada y lo que necesita el UPDATE para localizar la fila. A través de la vista
               la cuenta de la aplicación solo puede tocar cuentas de invitado: no puede cambiar el correo de un cliente ni de un
               administrador. Ninguna tabla ni dato se toca.
   Rollback  : DROP VIEW dbo.VW_Guest_Accounts;
   ===================================================================== */

CREATE VIEW dbo.VW_Guest_Accounts
AS
SELECT IDUser, IDRole, Email, PasswordHash, FullName, Phone, IsGuest
FROM dbo.Users
WHERE IDRole = 1 AND IsGuest = 1 AND PasswordHash = N'!'
WITH CHECK OPTION;
GO

GRANT INSERT ON dbo.VW_Guest_Accounts TO shopcart_writer;
GRANT SELECT (IDUser) ON dbo.VW_Guest_Accounts TO shopcart_writer;
GRANT UPDATE (Email, FullName, Phone) ON dbo.VW_Guest_Accounts TO shopcart_writer;
GO
