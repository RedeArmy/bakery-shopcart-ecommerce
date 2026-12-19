/* =====================================================================
   Migración : V0038__retire_the_unused_reads
   Cambio    : Dos lecturas que ya no llama nadie. SP_Addresses_List la reemplazó el backend en .NET (la libreta de direcciones
               se lee ahora allí) y SP_Coupons_Validate no la llama ninguna ruta: el carrito aplica el cupón con SP_Cart_ApplyCoupon
               y muestra el descuento que calcula el propio carrito. Se retiran las dos.
   Forward   : Solo borra procedimientos; ninguna tabla ni dato se toca. Para volver atrás basta restaurar los archivos de
               db/objects/procedures desde el historial de git y aplicar de nuevo. SP_Addresses_List pasó a
               dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures porque la prueba de paridad de .NET la usa de oráculo.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Addresses_List;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Coupons_Validate;
GO

-- El runner lleva el registro de los objetos programables vigentes: al retirarlos dejan de estar vigentes, si no `db:verify` los daría
-- por faltantes. El historial de sus versiones se conserva.
UPDATE dbo.ObjectVersions
SET IsCurrent = 0
WHERE ObjectName IN (N'dbo.SP_Addresses_List', N'dbo.SP_Coupons_Validate')
  AND IsCurrent = 1;
GO
