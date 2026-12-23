/* =====================================================================
   Migración : V0050__retire_the_order_list_and_tracking_procedures
   Cambio    : El listado de pedidos y el rastreo público pasaron al backend en .NET. SP_Orders_GetDetail se queda: Express aún responde
               con él tras cancelar, cambiar de estado y devolver.
   Forward   : Borra dos procedimientos; las tablas, los datos y las funciones que usaban siguen.
   Rollback  : Volver a ejecutar R0305 y R0307 desde el historial de Git.
   ===================================================================== */

DROP PROCEDURE IF EXISTS dbo.SP_Orders_List;
DROP PROCEDURE IF EXISTS dbo.SP_Orders_Track;

UPDATE dbo.ObjectVersions SET IsCurrent = 0 WHERE ObjectName IN (N'SP_Orders_List', N'SP_Orders_Track') AND IsCurrent = 1;
GO
