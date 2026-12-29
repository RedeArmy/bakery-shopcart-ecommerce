/* =====================================================================
   Migración  : V0076__limit_the_purges_to_expired_rows
   Propósito  : La cuenta de la aplicación ya no puede borrar cualquier fila de las tablas que se purgan: solo borra a través de
                vistas que contienen las filas vencidas. Los plazos salen de Configuration, que la cuenta no puede escribir, y el
                reloj es el de la base de datos (SEC-11).
   Rollback   : GRANT DELETE sobre las tablas a shopcart_writer y DROP VIEW de las seis vistas.
   ===================================================================== */

CREATE VIEW dbo.VW_Purge_IdempotentRequests
AS
  SELECT IDIdempotentRequest, ExpiresAt FROM dbo.IdempotentRequests WHERE ExpiresAt <= SYSUTCDATETIME();
GO
-- Una familia se va entera, y solo cuando ninguno de sus tokens está dentro del plazo
CREATE VIEW dbo.VW_Purge_RefreshTokens
AS
  SELECT t.IDRefreshToken
  FROM dbo.RefreshTokens AS t
  WHERE NOT EXISTS (
    SELECT 1 FROM dbo.RefreshTokens AS u
    WHERE u.IDFamily = t.IDFamily AND u.ExpiresAt >= DATEADD(DAY, -ISNULL(
      (SELECT CASE WHEN TRY_CAST(SettingValue AS INT) > 0 THEN TRY_CAST(SettingValue AS INT) END
       FROM dbo.Configuration WHERE SettingKey = N'RetentionRefreshTokenDays'), 30), SYSUTCDATETIME()));
GO
CREATE VIEW dbo.VW_Purge_ReceivedWebhooks
AS
  SELECT IDReceivedWebhook, ReceivedAt
  FROM dbo.ReceivedWebhooks
  WHERE ReceivedAt < DATEADD(DAY, -ISNULL(
    (SELECT CASE WHEN TRY_CAST(SettingValue AS INT) > 0 THEN TRY_CAST(SettingValue AS INT) END
     FROM dbo.Configuration WHERE SettingKey = N'RetentionWebhookDays'), 90), SYSUTCDATETIME());
GO
CREATE VIEW dbo.VW_Purge_Carts
AS
  SELECT IDCart
  FROM dbo.Carts
  WHERE IDUser IS NULL AND LastActivityAt < DATEADD(DAY, -ISNULL(
    (SELECT CASE WHEN TRY_CAST(SettingValue AS INT) > 0 THEN TRY_CAST(SettingValue AS INT) END
     FROM dbo.Configuration WHERE SettingKey = N'RetentionGuestCartDays'), 30), SYSUTCDATETIME());
GO
CREATE VIEW dbo.VW_Purge_Reservations
AS
  SELECT IDReservation
  FROM dbo.Reservations
  WHERE Status IN (N'Released', N'Expired') AND IDOrder IS NULL AND ExpiresAt < DATEADD(DAY, -ISNULL(
    (SELECT CASE WHEN TRY_CAST(SettingValue AS INT) > 0 THEN TRY_CAST(SettingValue AS INT) END
     FROM dbo.Configuration WHERE SettingKey = N'RetentionReservationDays'), 90), SYSUTCDATETIME());
GO
CREATE VIEW dbo.VW_Purge_ReservationLines
AS
  SELECT IDReservation, IDVariant
  FROM dbo.ReservationLines
  WHERE IDReservation IN (SELECT IDReservation FROM dbo.VW_Purge_Reservations);
GO
REVOKE DELETE ON dbo.IdempotentRequests FROM shopcart_writer;
REVOKE DELETE ON dbo.RefreshTokens FROM shopcart_writer;
REVOKE DELETE ON dbo.ReceivedWebhooks FROM shopcart_writer;
REVOKE DELETE ON dbo.Carts FROM shopcart_writer;
REVOKE DELETE ON dbo.Reservations FROM shopcart_writer;
REVOKE DELETE ON dbo.ReservationLines FROM shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_IdempotentRequests TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_RefreshTokens TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_ReceivedWebhooks TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_Carts TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_Reservations TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_ReservationLines TO shopcart_writer;
GO
