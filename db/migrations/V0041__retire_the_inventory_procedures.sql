/* =====================================================================
   Migración : V0041__retire_the_inventory_procedures
   Cambio    : Las entradas, los ajustes y el libro de inventario los hace el backend en .NET (V0040). Se retiran los tres
               procedimientos que usaba Express.
   Forward   : Solo borra procedimientos; ninguna tabla ni dato se toca. Para volver atrás basta restaurar los archivos de
               db/objects/procedures desde el historial de git y aplicar de nuevo. Pasaron a
               dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures porque las pruebas de paridad de .NET los usan de oráculo.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Inventory_RegisterEntry;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Inventory_AdjustStock;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Inventory_GetLedger;
GO

-- El runner lleva el registro de los objetos programables vigentes: al retirarlos dejan de estar vigentes, si no `db:verify` los daría
-- por faltantes. El historial de sus versiones se conserva.
UPDATE dbo.ObjectVersions
SET IsCurrent = 0
WHERE ObjectName IN (N'dbo.SP_Inventory_RegisterEntry', N'dbo.SP_Inventory_AdjustStock', N'dbo.SP_Inventory_GetLedger')
  AND IsCurrent = 1;
GO
