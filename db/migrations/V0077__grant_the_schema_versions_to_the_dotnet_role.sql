/* =====================================================================
   Migración  : V0077__grant_the_schema_versions_to_the_dotnet_role
   Propósito  : El backend en .NET comprueba en /health/ready que el esquema está al día y sirve /admin/system/version leyendo las
                tablas de control del ejecutor, sin pasar por los procedimientos que usaba Express (fase 8).
   Rollback   : REVOKE de estos permisos.
   ===================================================================== */

GRANT SELECT (Number, Type, IsSuccessful) ON dbo.SchemaVersion TO shopcart_reader;
GRANT SELECT (ObjectName, ObjectType, Version, Change, IsCurrent) ON dbo.ObjectVersions TO shopcart_reader;
GO
