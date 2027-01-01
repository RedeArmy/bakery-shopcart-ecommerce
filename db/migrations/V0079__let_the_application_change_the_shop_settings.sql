/* =====================================================================
   Migración  : V0079__let_the_application_change_the_shop_settings
   Propósito  : El administrador cambia desde el panel el envío y los plazos de pago (TD-47). La cuenta de la aplicación solo puede
                escribir esas nueve claves, a través de una vista: el IVA y los plazos de retención siguen fuera de su alcance (SEC-11).
   Rollback   : DROP VIEW dbo.VW_ShopSettings
   ===================================================================== */

CREATE VIEW dbo.VW_ShopSettings
AS
  SELECT SettingKey, SettingValue
  FROM dbo.Configuration
  WHERE SettingKey IN (N'ShippingCost', N'FreeShippingFrom', N'ReservationMinutes', N'DepositReservationHours', N'MinDepositHours',
                       N'RejectionGraceHours', N'MaxDepositAttempts', N'MaxDeliveryDaysAhead', N'MaxOpenCashOrders')
  WITH CHECK OPTION;
GO
GRANT SELECT ON dbo.VW_ShopSettings TO shopcart_writer;
GRANT UPDATE (SettingValue) ON dbo.VW_ShopSettings TO shopcart_writer;
