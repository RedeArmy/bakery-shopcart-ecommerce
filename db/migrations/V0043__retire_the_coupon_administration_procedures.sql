/* =====================================================================
   Migración : V0043__retire_the_coupon_administration_procedures
   Cambio    : El listado, el alta, la edición, la baja, la reactivación y el borrado de cupones los hace el backend en .NET
               (V0042). Se retiran los seis procedimientos que usaba Express.
   Forward   : Solo borra procedimientos; ninguna tabla ni dato se toca. Para volver atrás basta restaurar los archivos de
               db/objects/procedures desde el historial de git y aplicar de nuevo. Pasaron a
               dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures porque las pruebas de paridad de .NET los usan de oráculo.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Coupons_Create;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Coupons_Update;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Coupons_Deactivate;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Coupons_List;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Coupons_Reactivate;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Coupons_Delete;
GO

-- El runner lleva el registro de los objetos programables vigentes: al retirarlos dejan de estar vigentes, si no `db:verify` los daría
-- por faltantes. El historial de sus versiones se conserva.
UPDATE dbo.ObjectVersions
SET IsCurrent = 0
WHERE ObjectName IN (N'dbo.SP_Coupons_Create', N'dbo.SP_Coupons_Update', N'dbo.SP_Coupons_Deactivate',
                     N'dbo.SP_Coupons_List', N'dbo.SP_Coupons_Reactivate', N'dbo.SP_Coupons_Delete')
  AND IsCurrent = 1;
GO
