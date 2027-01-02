-- cspell:words ROLEMEMBER Cuenta eliminada
/* =====================================================================
   Migración  : V0085__let_a_customer_erase_the_account
   Propósito  : Un cliente registrado puede borrar su cuenta (TD-49). La fila no se elimina, porque los pedidos la referencian: se
                sustituyen el nombre, el correo y el teléfono. La vista limita ese cambio a clientes registrados; el personal no entra.
                Una vista no puede comparar el valor anterior con el nuevo, así que un disparador de guardia exige que la cuenta de la
                aplicación solo pueda dejarlos en la forma de cuenta borrada: no sirve para cambiar el correo de nadie.
   Rollback   : DROP TRIGGER dbo.TR_Users_ContactGuard; DROP VIEW dbo.VW_Customer_Erasure
   ===================================================================== */

CREATE VIEW dbo.VW_Customer_Erasure
AS
  SELECT IDUser, Email, FullName, Phone
  FROM dbo.Users
  WHERE IDRole = 1 AND IsGuest = 0
  WITH CHECK OPTION;
GO
GRANT SELECT (IDUser) ON dbo.VW_Customer_Erasure TO shopcart_writer;
GRANT UPDATE (Email, FullName, Phone) ON dbo.VW_Customer_Erasure TO shopcart_writer;
GO
CREATE TRIGGER dbo.TR_Users_ContactGuard ON dbo.Users AFTER UPDATE AS
BEGIN
  SET NOCOUNT ON;
  -- Solo vigila a la cuenta de la aplicación; los invitados cambian su contacto por VW_Guest_Accounts
  IF IS_ROLEMEMBER(N'shopcart_writer') = 1 AND (UPDATE(Email) OR UPDATE(FullName) OR UPDATE(Phone))
     AND EXISTS (
       SELECT 1 FROM inserted AS i JOIN deleted AS d ON d.IDUser = i.IDUser
       WHERE d.IsGuest = 0
         AND (i.Email <> CONCAT(N'erased-', i.IDUser, N'@erased.invalid') OR i.FullName <> N'Cuenta eliminada' OR i.Phone IS NOT NULL))
    THROW 50422, 'The contact data of a registered account can only be erased.', 1;
END;
