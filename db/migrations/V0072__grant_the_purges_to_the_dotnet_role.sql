/* =====================================================================
   Migración : V0072__grant_the_purges_to_the_dotnet_role
   Cambio    : La purga de datos pasa de Express (SP_Jobs_PurgeExpired) al backend .NET (ADR-0032), que borra con la cuenta de la
               aplicación. Concede DELETE sobre las tablas que la purga limpia y SELECT sobre la fecha de los webhooks. El historial de
               DDL no se concede: la aplicación no puede borrar la evidencia de los cambios de esquema.
   Forward   : Solo concede permisos; ninguna tabla ni dato se toca.
   ===================================================================== */

GRANT DELETE ON dbo.IdempotentRequests TO shopcart_writer;
GRANT DELETE ON dbo.RefreshTokens TO shopcart_writer;
GRANT SELECT (ReceivedAt) ON dbo.ReceivedWebhooks TO shopcart_writer;
GRANT DELETE ON dbo.ReceivedWebhooks TO shopcart_writer;
GRANT DELETE ON dbo.Carts TO shopcart_writer;
GRANT DELETE ON dbo.Reservations TO shopcart_writer;
GRANT DELETE ON dbo.ReservationLines TO shopcart_writer;
GO
