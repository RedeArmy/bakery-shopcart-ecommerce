/* =====================================================================
   Migración  : V0085__let_a_customer_erase_the_account
   Propósito  : Un cliente registrado puede borrar su cuenta (TD-49). La fila no se elimina, porque los pedidos la referencian: se
                sustituyen el nombre, el correo y el teléfono. La vista limita ese cambio a clientes registrados; el personal no entra.
   Rollback   : DROP VIEW dbo.VW_Customer_Erasure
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
