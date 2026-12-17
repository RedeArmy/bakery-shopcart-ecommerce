/* =====================================================================
   Migración : V0025__add_write_role_for_the_dotnet_backend
   Cambio    : El backend en .NET empieza a escribir con EF Core (ADR-0032): los métodos de pago del administrador. Crea el rol
               shopcart_writer y le concede lo que esas escrituras hacen: leer, insertar y actualizar dbo.PaymentMethods; insertar
               en dbo.AuditLog (con el DENY de UPDATE y DELETE: la bitácora solo crece); y llevar las llaves de dbo.IdempotentRequests.
               Nadie puede borrar en ninguna de las tres. El ejecutor añade la cuenta de la aplicación al rol en cada arranque y
               retira el DENY de escritura de esquema, que vencía a estos GRANT (db/runner, provisionAppLogin). Sin un GRANT, la
               cuenta sigue sin poder escribir en ninguna otra tabla.
   Forward   : Solo crea un rol y concede permisos; ninguna tabla ni dato se toca. El backend Express no se ve afectado: ejecuta
               procedimientos.
   ===================================================================== */

IF DATABASE_PRINCIPAL_ID(N'shopcart_writer') IS NULL
  CREATE ROLE shopcart_writer AUTHORIZATION dbo;
GO

GRANT SELECT, INSERT, UPDATE ON dbo.PaymentMethods TO shopcart_writer;
GRANT INSERT ON dbo.AuditLog TO shopcart_writer;
DENY UPDATE, DELETE ON dbo.AuditLog TO shopcart_writer;
GRANT SELECT, INSERT, UPDATE ON dbo.IdempotentRequests TO shopcart_writer;
GO
