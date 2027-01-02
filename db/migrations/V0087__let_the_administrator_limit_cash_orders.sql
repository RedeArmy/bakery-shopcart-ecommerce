/* =====================================================================
   Migración  : V0087__let_the_administrator_limit_cash_orders
   Propósito  : Un pedido en efectivo no paga nada por adelantado: el administrador ajusta cuántas unidades puede apartar una persona
                y hasta qué fecha (SEC-18). La vista de V0079 deja escribir esas dos claves más; los permisos no cambian.
   Rollback   : volver a crear dbo.VW_ShopSettings con las siete claves de V0079
   ===================================================================== */

ALTER VIEW dbo.VW_ShopSettings
AS
  SELECT SettingKey, SettingValue
  FROM dbo.Configuration
  WHERE SettingKey IN (N'ReservationMinutes', N'DepositReservationHours', N'MinDepositHours',
                       N'RejectionGraceHours', N'MaxDepositAttempts', N'MaxDeliveryDaysAhead', N'MaxOpenCashOrders',
                       N'MaxCashOrderUnits', N'MaxCashDaysAhead')
  WITH CHECK OPTION;
