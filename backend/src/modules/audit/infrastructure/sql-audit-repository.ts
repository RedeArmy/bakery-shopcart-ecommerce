import sql from 'mssql';
import type { ProcedureExecutor } from '../../../platform/db/execute-procedure.js';
import { camelRow } from '../../../platform/http/serialise.js';
import type { Row } from '../../../platform/http/serialise.js';
import type { AuditRepository } from '../application/audit-repository.js';

/** Adaptador SQL de la bitácora de auditoría y de la versión del sistema: solo lectura. */
export function createSqlAuditRepository(execute: ProcedureExecutor): AuditRepository {
  return {
    async systemVersion(): Promise<{ schemaVersion: number; objects: Row[] }> {
      const [schema, objects] = await Promise.all([
        execute<{ SchemaVersion: number }>('dbo.SP_System_GetSchemaVersion'),
        execute<Row>('dbo.SP_System_ListObjectVersions'),
      ]);
      return {
        schemaVersion: schema.rows[0]?.SchemaVersion ?? 0,
        objects: objects.rows.map((row) => camelRow(row)),
      };
    },

    async reconciliation(limit: number): Promise<Row[]> {
      const result = await execute<Row>('dbo.SP_Reconciliation_List', [
        { name: 'Limit', type: sql.Int, value: limit },
      ]);
      return result.rows.map((row) => camelRow(row));
    },
  };
}
