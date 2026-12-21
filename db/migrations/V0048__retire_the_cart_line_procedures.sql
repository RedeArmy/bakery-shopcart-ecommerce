/* =====================================================================
   Migración : V0048__retire_the_cart_line_procedures
   Cambio    : Agregar, cambiar y quitar líneas del carrito y fusionar el del visitante lo hace el backend en .NET (V0047). Se retiran
               los tres procedimientos que usaba Express y la función de existencia disponible, que solo ellos usaban.
   Forward   : Solo borra objetos; ninguna tabla ni dato se toca. Para volver atrás basta restaurar los archivos de
               db/objects desde el historial de git y aplicar de nuevo. Los procedimientos pasaron a
               dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures porque las pruebas de paridad de .NET los usan de oráculo.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Cart_SetItemQuantity;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Cart_RemoveItem;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Cart_MergeGuest;
GO

DROP FUNCTION IF EXISTS dbo.FU_Cart_AvailableStock;
GO

-- El runner lleva el registro de los objetos programables vigentes: al retirarlos dejan de estar vigentes, si no `db:verify` los daría
-- por faltantes. El historial de sus versiones se conserva.
UPDATE dbo.ObjectVersions
SET IsCurrent = 0
WHERE ObjectName IN (N'dbo.SP_Cart_SetItemQuantity', N'dbo.SP_Cart_RemoveItem', N'dbo.SP_Cart_MergeGuest', N'dbo.FU_Cart_AvailableStock') AND IsCurrent = 1;
GO
