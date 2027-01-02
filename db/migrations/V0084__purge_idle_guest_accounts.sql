/* =====================================================================
   Migración  : V0084__purge_idle_guest_accounts
   Propósito  : Borrar las cuentas de invitado que nunca compraron (TD-49, pregunta abierta 14). Como en V0076, la cuenta de la
                aplicación no puede borrar de las tablas: solo a través de vistas que dicen qué filas ya sobran.
   Rollback   : DROP VIEW dbo.VW_Purge_GuestTokens, dbo.VW_Purge_GuestAddresses, dbo.VW_Purge_GuestCarts, dbo.VW_Purge_GuestReservationLines, dbo.VW_Purge_GuestReservations,
                dbo.VW_Purge_GuestAccounts
   ===================================================================== */

-- Un invitado sobra cuando es antiguo, no tiene pedidos ni reservas recientes o en pie, no puede volver (sin token vigente) y no ha tocado su carrito
CREATE VIEW dbo.VW_Purge_GuestAccounts
AS
  SELECT u.IDUser
  FROM dbo.Users AS u
  CROSS APPLY (SELECT DATEADD(DAY, -ISNULL(
    (SELECT CASE WHEN TRY_CAST(SettingValue AS INT) > 0 THEN TRY_CAST(SettingValue AS INT) END
     FROM dbo.Configuration WHERE SettingKey = N'RetentionGuestAccountDays'), 30), SYSUTCDATETIME()) AS Moment) AS limit
  WHERE u.IsGuest = 1 AND u.IDRole = 1 AND u.CreatedAt < limit.Moment
    AND NOT EXISTS (SELECT 1 FROM dbo.Orders AS o WHERE o.IDUser = u.IDUser)
    AND NOT EXISTS (SELECT 1 FROM dbo.Reservations AS r WHERE r.IDUser = u.IDUser
      AND (r.IDOrder IS NOT NULL OR r.Status NOT IN (N'Released', N'Expired') OR r.ExpiresAt >= limit.Moment))
    AND NOT EXISTS (SELECT 1 FROM dbo.RefreshTokens AS t WHERE t.IDUser = u.IDUser AND t.ExpiresAt > SYSUTCDATETIME())
    AND NOT EXISTS (SELECT 1 FROM dbo.Carts AS c WHERE c.IDUser = u.IDUser AND c.LastActivityAt >= limit.Moment);
GO
CREATE VIEW dbo.VW_Purge_GuestTokens
AS
  SELECT IDRefreshToken, IDUser FROM dbo.RefreshTokens WHERE IDUser IN (SELECT IDUser FROM dbo.VW_Purge_GuestAccounts);
GO
CREATE VIEW dbo.VW_Purge_GuestAddresses
AS
  SELECT IDAddress, IDUser FROM dbo.Addresses WHERE IDUser IN (SELECT IDUser FROM dbo.VW_Purge_GuestAccounts);
GO
CREATE VIEW dbo.VW_Purge_GuestCarts
AS
  SELECT IDCart, IDUser FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM dbo.VW_Purge_GuestAccounts);
GO
CREATE VIEW dbo.VW_Purge_GuestReservations
AS
  SELECT IDReservation, IDUser FROM dbo.Reservations WHERE IDUser IN (SELECT IDUser FROM dbo.VW_Purge_GuestAccounts);
GO
CREATE VIEW dbo.VW_Purge_GuestReservationLines
AS
  SELECT IDReservation, IDVariant FROM dbo.ReservationLines
  WHERE IDReservation IN (SELECT IDReservation FROM dbo.VW_Purge_GuestReservations);
GO
GRANT SELECT, DELETE ON dbo.VW_Purge_GuestReservations TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_GuestReservationLines TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_GuestAccounts TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_GuestTokens TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_GuestAddresses TO shopcart_writer;
GRANT SELECT, DELETE ON dbo.VW_Purge_GuestCarts TO shopcart_writer;
