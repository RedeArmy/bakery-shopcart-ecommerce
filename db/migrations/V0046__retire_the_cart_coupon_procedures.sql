/* =====================================================================
   Migración : V0046__retire_the_cart_coupon_procedures
   Cambio    : Aplicar y quitar el cupón del carrito lo hace el backend en .NET (V0045), con las reglas de precios en C#. Se retiran los
               dos procedimientos que usaba Express.
   Forward   : Solo borra procedimientos; ninguna tabla ni dato se toca. Para volver atrás basta restaurar los archivos de
               db/objects/procedures desde el historial de git y aplicar de nuevo. Pasaron a
               dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures porque las pruebas de paridad de .NET los usan de oráculo.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Cart_ApplyCoupon;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Cart_RemoveCoupon;
GO

-- El runner lleva el registro de los objetos programables vigentes: al retirarlos dejan de estar vigentes, si no `db:verify` los daría
-- por faltantes. El historial de sus versiones se conserva.
UPDATE dbo.ObjectVersions
SET IsCurrent = 0
WHERE ObjectName IN (N'dbo.SP_Cart_ApplyCoupon', N'dbo.SP_Cart_RemoveCoupon') AND IsCurrent = 1;
GO
