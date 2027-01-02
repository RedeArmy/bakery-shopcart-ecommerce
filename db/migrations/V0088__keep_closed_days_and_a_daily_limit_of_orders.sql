/* =====================================================================
   Migración  : V0088__keep_closed_days_and_a_daily_limit_of_orders
   Propósito  : No se toman pedidos para los días cerrados ni para los que ya llenaron su cupo (TD-46). El administrador mantiene las
                fechas cerradas y, por la vista de los ajustes, los días de la semana y el cupo.
   Rollback   : DROP TABLE dbo.ClosedDates; DROP INDEX IX_Orders_DeliveryDate ON dbo.Orders; volver a crear la vista de V0087
   ===================================================================== */

CREATE TABLE dbo.ClosedDates
(
  ClosedDate DATE NOT NULL CONSTRAINT PK_ClosedDates PRIMARY KEY,
  Reason     NVARCHAR(100) NULL
);
GO
GRANT SELECT, INSERT, DELETE ON dbo.ClosedDates TO shopcart_writer;
GRANT UPDATE (Reason) ON dbo.ClosedDates TO shopcart_writer;
GO

-- El cupo cuenta los pedidos de cada día en cada confirmación
CREATE INDEX IX_Orders_DeliveryDate ON dbo.Orders (RequestedDeliveryDate) INCLUDE (IDOrderStatus);
GO

ALTER VIEW dbo.VW_ShopSettings
AS
  SELECT SettingKey, SettingValue
  FROM dbo.Configuration
  WHERE SettingKey IN (N'ReservationMinutes', N'DepositReservationHours', N'MinDepositHours',
                       N'RejectionGraceHours', N'MaxDepositAttempts', N'MaxDeliveryDaysAhead', N'MaxOpenCashOrders',
                       N'MaxCashOrderUnits', N'MaxCashDaysAhead', N'ClosedWeekdays', N'MaxOrdersPerDay')
  WITH CHECK OPTION;
