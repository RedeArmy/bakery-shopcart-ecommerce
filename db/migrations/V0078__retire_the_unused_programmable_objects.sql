/* =====================================================================
   Migración  : V0078__retire_the_unused_programmable_objects
   Propósito  : El backend en .NET no llama a ningún procedimiento ni función. Se retiran los objetos que quedaban y las dos vistas de
                conciliación, que sí se leen, pasan a definirse aquí (fase 8).
   Rollback   : Volver a crear los objetos desde el historial de git
   ===================================================================== */

CREATE OR ALTER VIEW dbo.VW_Inventory_Reconciliation
AS
  -- 1. La existencia física debe ser exactamente la suma con signo del libro de inventario. Una variante sin movimientos
  --    debe estar en cero, porque las variantes nacen sin existencias y solo el libro las modifica.
  SELECT v.IDVariant, v.SKU, Issue = CAST(N'OnHandVsLedger' AS NVARCHAR(30)),
         Expected = ISNULL(l.Balance, 0), Actual = CAST(v.OnHandStock AS BIGINT)
  FROM dbo.Variants AS v
  LEFT JOIN (
    SELECT IDVariant, Balance = SUM(CAST(Quantity AS BIGINT)) FROM dbo.InventoryMovements GROUP BY IDVariant
  ) AS l ON l.IDVariant = v.IDVariant
  WHERE v.OnHandStock <> ISNULL(l.Balance, 0)

  UNION ALL

  -- 2. Lo reservado debe ser exactamente la suma de las líneas de las reservas activas, tengan o no pedido: una reserva
  --    ligada a un pedido sigue reteniendo existencias hasta que el pago la consume.
  SELECT v.IDVariant, v.SKU, N'ReservedVsReservations', ISNULL(r.Held, 0), CAST(v.ReservedStock AS BIGINT)
  FROM dbo.Variants AS v
  LEFT JOIN (
    SELECT sv.IDStockHolder, Held = SUM(CAST(rl.Quantity AS BIGINT) * sv.UnitsPerPack)
    FROM dbo.ReservationLines AS rl
    JOIN dbo.Reservations AS res ON res.IDReservation = rl.IDReservation AND res.Status = N'Active'
    JOIN dbo.Variants AS sv ON sv.IDVariant = rl.IDVariant
    GROUP BY sv.IDStockHolder
  ) AS r ON r.IDStockHolder = v.IDVariant
  WHERE v.ReservedStock <> ISNULL(r.Held, 0);
GO

GRANT SELECT ON dbo.VW_Inventory_Reconciliation TO shopcart_reader;
GO

CREATE OR ALTER VIEW dbo.VW_Reconciliation_Amounts
AS
  -- 1. El subtotal del pedido es la suma de precio por cantidad de sus líneas
  SELECT [Check] = CAST(N'OrderSubtotal' AS NVARCHAR(30)), EntityKey = CAST(o.IDOrder AS NVARCHAR(40)),
         Expected = CAST(ISNULL(l.Subtotal, 0) AS DECIMAL(18,2)), Actual = o.Subtotal
  FROM dbo.Orders AS o
  LEFT JOIN (SELECT IDOrder, Subtotal = SUM(UnitPrice * Quantity) FROM dbo.OrderLines GROUP BY IDOrder) AS l ON l.IDOrder = o.IDOrder
  WHERE o.Subtotal <> ISNULL(l.Subtotal, 0)

  UNION ALL

  -- 2. El descuento del pedido es la suma de los descuentos de sus líneas
  SELECT N'OrderDiscount', CAST(o.IDOrder AS NVARCHAR(40)), CAST(ISNULL(l.Discount, 0) AS DECIMAL(18,2)), o.Discount
  FROM dbo.Orders AS o
  LEFT JOIN (SELECT IDOrder, Discount = SUM(LineDiscount) FROM dbo.OrderLines GROUP BY IDOrder) AS l ON l.IDOrder = o.IDOrder
  WHERE o.Discount <> ISNULL(l.Discount, 0)

  UNION ALL

  -- 3. El pago aprobado (o ya reembolsado) cobró exactamente el total del pedido
  SELECT N'PaymentVsOrderTotal', CAST(p.IDPayment AS NVARCHAR(40)), o.Total, p.Amount
  FROM dbo.Payments AS p
  JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
  WHERE p.IDPaymentStatus IN (3, 7) AND p.Amount <> o.Total

  UNION ALL

  -- 4. El libro registra un cobro por cada pago aprobado o reembolsado y por el importe exacto
  SELECT N'ChargeVsPayment', CAST(p.IDPayment AS NVARCHAR(40)), p.Amount, CAST(ISNULL(c.Charged, 0) AS DECIMAL(18,2))
  FROM dbo.Payments AS p
  LEFT JOIN (SELECT IDPayment, Charged = SUM(Amount) FROM dbo.FinancialMovements WHERE Type = N'Charge' GROUP BY IDPayment) AS c
    ON c.IDPayment = p.IDPayment
  WHERE p.IDPaymentStatus IN (3, 7) AND p.Amount <> ISNULL(c.Charged, 0)

  UNION ALL

  -- 5. Lo reembolsado o por reembolsar de un pago nunca supera lo cobrado
  SELECT N'RefundsExceedPayment', CAST(p.IDPayment AS NVARCHAR(40)), p.Amount, r.Total
  FROM dbo.Payments AS p
  JOIN (SELECT IDPayment, Total = SUM(Amount) FROM dbo.Refunds WHERE Status IN (N'Pending', N'Processed')
          AND Reason <> N'Card charge of a different amount than the order' GROUP BY IDPayment) AS r
    ON r.IDPayment = p.IDPayment
  WHERE r.Total > p.Amount

  UNION ALL

  -- 6. Los reembolsos del libro (con signo negativo) son exactamente los reembolsos procesados
  SELECT N'RefundLedger', CAST(r.IDRefund AS NVARCHAR(40)), r.Amount, CAST(-ISNULL(f.Ledger, 0) AS DECIMAL(18,2))
  FROM dbo.Refunds AS r
  LEFT JOIN (SELECT IDRefund, Ledger = SUM(Amount) FROM dbo.FinancialMovements WHERE Type = N'Refund' GROUP BY IDRefund) AS f
    ON f.IDRefund = r.IDRefund
  WHERE (r.Status = N'Processed' AND r.Amount <> -ISNULL(f.Ledger, 0))
     OR (r.Status <> N'Processed' AND f.Ledger IS NOT NULL)

  UNION ALL

  -- 7. El reembolso de una devolución es la suma de los reembolsos de sus líneas
  SELECT N'ReturnTotal', CAST(r.IDReturn AS NVARCHAR(40)), r.RefundAmount, CAST(ISNULL(l.Total, 0) AS DECIMAL(18,2))
  FROM dbo.Returns AS r
  LEFT JOIN (SELECT IDReturn, Total = SUM(RefundAmount) FROM dbo.ReturnLines GROUP BY IDReturn) AS l ON l.IDReturn = r.IDReturn
  WHERE r.RefundAmount <> ISNULL(l.Total, 0)

  UNION ALL

  -- 8. Las unidades devueltas de cada línea son la suma de sus líneas de devolución
  SELECT N'ReturnedQuantity', CAST(ol.IDOrderLine AS NVARCHAR(40)), CAST(ISNULL(rl.Quantity, 0) AS DECIMAL(18,2)), CAST(ol.ReturnedQuantity AS DECIMAL(18,2))
  FROM dbo.OrderLines AS ol
  LEFT JOIN (SELECT IDOrderLine, Quantity = SUM(Quantity) FROM dbo.ReturnLines GROUP BY IDOrderLine) AS rl ON rl.IDOrderLine = ol.IDOrderLine
  WHERE ol.ReturnedQuantity <> ISNULL(rl.Quantity, 0)

  UNION ALL

  -- 9. Una línea devuelta por completo reembolsó exactamente su total, sin perder ni sobrar centavos
  SELECT N'FullReturnExact', CAST(ol.IDOrderLine AS NVARCHAR(40)), ol.LineTotal, CAST(rl.Total AS DECIMAL(18,2))
  FROM dbo.OrderLines AS ol
  JOIN (SELECT IDOrderLine, Total = SUM(RefundAmount) FROM dbo.ReturnLines GROUP BY IDOrderLine) AS rl ON rl.IDOrderLine = ol.IDOrderLine
  WHERE ol.ReturnedQuantity = ol.Quantity AND rl.Total <> ol.LineTotal

  UNION ALL

  -- 10. Las comisiones del libro (con signo negativo) son las comisiones registradas en los pagos
  SELECT N'FeeLedger', CAST(p.IDPayment AS NVARCHAR(40)), ISNULL(p.ProviderFee, 0), CAST(-ISNULL(f.Ledger, 0) AS DECIMAL(18,2))
  FROM dbo.Payments AS p
  LEFT JOIN (SELECT IDPayment, Ledger = SUM(Amount) FROM dbo.FinancialMovements WHERE Type = N'Fee' GROUP BY IDPayment) AS f
    ON f.IDPayment = p.IDPayment
  WHERE p.IDPaymentStatus IN (3, 7) AND ISNULL(p.ProviderFee, 0) <> -ISNULL(f.Ledger, 0)

  UNION ALL

  -- 11. El contador de usos de un cupón son sus usos no anulados
  SELECT N'CouponUsage', CAST(c.IDCoupon AS NVARCHAR(40)), CAST(ISNULL(u.Used, 0) AS DECIMAL(18,2)), CAST(c.UsageCount AS DECIMAL(18,2))
  FROM dbo.Coupons AS c
  LEFT JOIN (SELECT IDCoupon, Used = COUNT(*) FROM dbo.CouponUsages WHERE IsVoided = 0 GROUP BY IDCoupon) AS u ON u.IDCoupon = c.IDCoupon
  WHERE c.UsageCount <> ISNULL(u.Used, 0);
GO

GRANT SELECT ON dbo.VW_Reconciliation_Amounts TO shopcart_reader;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Audit_Record;
DROP PROCEDURE IF EXISTS dbo.SP_Dashboard_DataVersion;
DROP PROCEDURE IF EXISTS dbo.SP_Dashboard_SalesByCategory;
DROP PROCEDURE IF EXISTS dbo.SP_Dashboard_SalesByPeriod;
DROP PROCEDURE IF EXISTS dbo.SP_Dashboard_Summary;
DROP PROCEDURE IF EXISTS dbo.SP_Dashboard_TopProducts;
DROP PROCEDURE IF EXISTS dbo.SP_Idempotency_Begin;
DROP PROCEDURE IF EXISTS dbo.SP_Idempotency_Complete;
DROP PROCEDURE IF EXISTS dbo.SP_Idempotency_Fail;
DROP PROCEDURE IF EXISTS dbo.SP_Reconciliation_List;
DROP PROCEDURE IF EXISTS dbo.SP_System_GetSchemaVersion;
DROP PROCEDURE IF EXISTS dbo.SP_System_ListObjectVersions;
DROP PROCEDURE IF EXISTS dbo.SP_System_WarmUp;
DROP PROCEDURE IF EXISTS dbo.SP_Users_GetTokenState;
DROP VIEW IF EXISTS dbo.VW_Carts_Abandoned;
DROP VIEW IF EXISTS dbo.VW_Dashboard_SoldLines;
DROP VIEW IF EXISTS dbo.VW_Dashboard_SoldOrders;
DROP VIEW IF EXISTS dbo.VW_Inventory_Availability;
DROP FUNCTION IF EXISTS dbo.FU_Carts_AbandonmentCutoff;
DROP FUNCTION IF EXISTS dbo.FU_Dashboard_PeriodStart;
DROP FUNCTION IF EXISTS dbo.FU_Dashboard_Range;
DROP FUNCTION IF EXISTS dbo.FU_Dashboard_SalesByPeriod;
DROP FUNCTION IF EXISTS dbo.FU_Money_CentsToText;
DROP FUNCTION IF EXISTS dbo.FU_Money_HalfEvenDivision;
DROP FUNCTION IF EXISTS dbo.FU_Users_ActiveAdministrator;
DROP FUNCTION IF EXISTS dbo.FU_Users_ActiveStaff;
GO

-- El ejecutor lleva el registro de los objetos programables vigentes: ya no queda ninguno. Sin esto db:verify los daría por faltantes
UPDATE dbo.ObjectVersions SET IsCurrent = 0 WHERE IsCurrent = 1;
GO
