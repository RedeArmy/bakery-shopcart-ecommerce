/* =====================================================================
   Semilla : S0008 · Topes del pago en efectivo
   Contenido : Dos parámetros con su valor por defecto
   Nota      : Idempotente (MERGE). Solo inserta las claves que faltan y nunca pisa un valor existente.
   ===================================================================== */
SET NOCOUNT ON;

MERGE dbo.Configuration AS target
USING (VALUES
  -- Unidades que una persona puede tener apartadas en pedidos en efectivo sin pagar
  (N'MaxCashOrderUnits', N'20'),
  -- Días después de la primera fecha posible hasta los que se toma un pedido en efectivo
  (N'MaxCashDaysAhead', N'15')
) AS source (SettingKey, SettingValue)
ON target.SettingKey = source.SettingKey
WHEN NOT MATCHED BY TARGET THEN
  INSERT (SettingKey, SettingValue) VALUES (source.SettingKey, source.SettingValue);
