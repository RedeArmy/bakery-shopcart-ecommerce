/* =====================================================================
   Migración : V0029__grant_bank_account_branch_and_address_writes_to_the_dotnet_role
   Cambio    : El alta y la edición de las cuentas bancarias, las escrituras de las sucursales y las direcciones del cliente pasan al
               backend en .NET. Concede a shopcart_writer: en dbo.BankAccounts leer, insertar y actualizar lo que el administrador
               edita (la moneda no); en dbo.Branches insertar y actualizar sus datos, su estado y la fecha del cambio; y en
               dbo.Addresses leer, insertar y actualizar todo menos su dueño. Nadie puede borrar en ninguna de las tres.
   Forward   : Solo concede permisos; ninguna tabla ni dato se toca. El backend Express sigue leyendo por procedimientos.
   ===================================================================== */

GRANT SELECT, INSERT ON dbo.BankAccounts TO shopcart_writer;
GRANT UPDATE (BankName, AccountType, AccountNumber, HolderName, Instructions, IsActive) ON dbo.BankAccounts TO shopcart_writer;
GRANT INSERT ON dbo.Branches TO shopcart_writer;
GRANT UPDATE (Name, Line1, Municipality, Department, Phone, OpeningHours, IsActive, UpdatedAt) ON dbo.Branches TO shopcart_writer;
GRANT SELECT, INSERT ON dbo.Addresses TO shopcart_writer;
GRANT UPDATE (Label, Recipient, Phone, Line1, Line2, Municipality, Department, Reference, IsActive) ON dbo.Addresses TO shopcart_writer;
GO
