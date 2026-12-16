/* =====================================================================
   Migración : V0020__add_read_role_for_the_dotnet_backend
   Cambio    : El backend en .NET lee tablas con EF Core en lugar de ejecutar procedimientos (ADR-0032), y la cuenta de la aplicación
               no puede leer ninguna (ADR-0002). Esta migración crea el rol shopcart_reader y le concede SELECT solo sobre las tablas
               que el .NET ya lee: Branches y Orders (pedidos abiertos por sucursal). Cada módulo que migre agrega aquí su GRANT
               mínimo en una migración propia. El rol existe en cualquier base, aunque la cuenta de la aplicación no exista (CI):
               el ejecutor añade la cuenta al rol en cada arranque, junto con su EXECUTE (db/runner, provisionAppLogin).
   Forward   : Solo crea un rol y concede permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta
               procedimientos y la cadena de propiedad le da acceso a las tablas dentro de ellos, como antes.
   ===================================================================== */

IF DATABASE_PRINCIPAL_ID(N'shopcart_reader') IS NULL
  CREATE ROLE shopcart_reader AUTHORIZATION dbo;
GO

GRANT SELECT ON dbo.Branches TO shopcart_reader;
GRANT SELECT ON dbo.Orders TO shopcart_reader;
GO
