/* =====================================================================
   Migración : V0032__retire_the_creation_procedures_of_the_demo_seed
   Cambio    : El catálogo de demostración inserta sus filas sin procedimientos, así que las altas de categoría, producto,
               variante (con sus atributos), sucursal, cuenta bancaria y cuenta de demostración se quedan sin llamador.
               Se retiran los siete.
   Forward   : Solo borra procedimientos; ninguna tabla ni dato se toca. Para volver atrás basta restaurar los archivos de
               db/objects/procedures desde el historial de git y aplicar de nuevo.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Categories_Create;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Products_Create;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Variants_Create;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Variants_SetAttributes;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Branches_Create;
GO

DROP PROCEDURE IF EXISTS dbo.SP_BankAccounts_Save;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Users_Provision;
GO

-- El runner lleva el registro de los objetos programables vigentes: al retirarlos dejan de estar vigentes, si no `db:verify` los daría
-- por faltantes. El historial de sus versiones se conserva.
UPDATE dbo.ObjectVersions
SET IsCurrent = 0
WHERE ObjectName IN (N'dbo.SP_Categories_Create', N'dbo.SP_Products_Create', N'dbo.SP_Variants_Create',
                     N'dbo.SP_Variants_SetAttributes', N'dbo.SP_Branches_Create', N'dbo.SP_BankAccounts_Save',
                     N'dbo.SP_Users_Provision')
  AND IsCurrent = 1;
GO
