/* =====================================================================
   Migración : V0031__retire_the_write_procedures_served_by_dotnet
   Cambio    : Las escrituras de categorías, productos, variantes, métodos de pago, sucursales, direcciones y el alta de cuentas
               las hace el backend en .NET con EF Core (V0025 a V0030). Se retiran los trece procedimientos que ya no tienen
               ningún llamador. Se quedan los que aún usa el catálogo de demostración (altas de categoría, producto, variante,
               sucursal y cuenta bancaria, y SP_Variants_SetAttributes).
   Forward   : Solo borra procedimientos; ninguna tabla ni dato se toca. Para volver atrás basta restaurar los archivos de
               db/objects/procedures desde el historial de git y aplicar de nuevo.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Categories_Update;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Categories_Deactivate;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Products_Update;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Products_Deactivate;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Variants_Update;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Variants_ChangePrice;
GO

DROP PROCEDURE IF EXISTS dbo.SP_PaymentMethods_Create;
GO

DROP PROCEDURE IF EXISTS dbo.SP_PaymentMethods_Update;
GO

DROP PROCEDURE IF EXISTS dbo.SP_PaymentMethods_Deactivate;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Branches_Update;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Branches_Deactivate;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Addresses_Save;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Users_Register;
GO

-- El runner lleva el registro de los objetos programables vigentes: al retirarlos dejan de estar vigentes, si no `db:verify` los daría
-- por faltantes. El historial de sus versiones se conserva.
UPDATE dbo.ObjectVersions
SET IsCurrent = 0
WHERE ObjectName IN (N'dbo.SP_Categories_Update', N'dbo.SP_Categories_Deactivate', N'dbo.SP_Products_Update',
                     N'dbo.SP_Products_Deactivate', N'dbo.SP_Variants_Update', N'dbo.SP_Variants_ChangePrice',
                     N'dbo.SP_PaymentMethods_Create', N'dbo.SP_PaymentMethods_Update', N'dbo.SP_PaymentMethods_Deactivate',
                     N'dbo.SP_Branches_Update', N'dbo.SP_Branches_Deactivate', N'dbo.SP_Addresses_Save',
                     N'dbo.SP_Users_Register')
  AND IsCurrent = 1;
GO
