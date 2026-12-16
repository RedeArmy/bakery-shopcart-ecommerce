/* =====================================================================
   Migración : V0024__retire_the_read_procedures_served_by_dotnet
   Cambio    : Las lecturas del administrador y las públicas de categorías, productos y sucursales, la lista de cuentas y la bitácora
               las sirve el backend en .NET con EF Core (V0020 a V0022), y nginx ya no manda esas peticiones a Express. Se retiran los
               seis procedimientos que las respondían: SP_Audit_Query, SP_Users_List, SP_Categories_List, SP_Products_Get,
               SP_Products_Search y SP_Branches_List. Los del panel (SP_Dashboard_*) se quedan: la exportación sigue en Express.
   Forward   : Solo borra procedimientos; ninguna tabla ni dato se toca. Las funciones y vistas que usaban siguen en su sitio. Para
               volver atrás basta restaurar los seis archivos de db/objects/procedures desde el historial de git y aplicar de nuevo.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Audit_Query;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Users_List;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Categories_List;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Products_Get;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Products_Search;
GO

DROP PROCEDURE IF EXISTS dbo.SP_Branches_List;
GO

-- El runner lleva el registro de los objetos programables vigentes: al retirarlos dejan de estar vigentes, si no `db:verify` los daría
-- por faltantes. El historial de sus versiones se conserva.
UPDATE dbo.ObjectVersions
SET IsCurrent = 0
WHERE ObjectName IN (N'dbo.SP_Audit_Query', N'dbo.SP_Users_List', N'dbo.SP_Categories_List',
                     N'dbo.SP_Products_Get', N'dbo.SP_Products_Search', N'dbo.SP_Branches_List')
  AND IsCurrent = 1;
GO
