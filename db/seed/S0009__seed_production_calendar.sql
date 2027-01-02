/* =====================================================================
   Semilla : S0009 · Calendario de producción
   Contenido : Dos parámetros, sin días cerrados ni cupo
   Nota      : Idempotente (MERGE). Solo inserta las claves que faltan y nunca pisa un valor existente.
   ===================================================================== */
SET NOCOUNT ON;

MERGE dbo.Configuration AS target
USING (VALUES
  -- Días de la semana en que no se entrega, como máscara de bits: el bit 0 es el lunes y el 6 el domingo
  (N'ClosedWeekdays', N'0'),
  -- Pedidos que se toman como máximo para un mismo día; 0 es sin límite
  (N'MaxOrdersPerDay', N'0')
) AS source (SettingKey, SettingValue)
ON target.SettingKey = source.SettingKey
WHEN NOT MATCHED BY TARGET THEN
  INSERT (SettingKey, SettingValue) VALUES (source.SettingKey, source.SettingValue);
