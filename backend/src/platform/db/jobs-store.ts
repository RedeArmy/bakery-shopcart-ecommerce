import sql from 'mssql';
import type { JobsPort } from '../jobs/job-definitions.js';
import type { ProcedureExecutor } from './execute-procedure.js';

type Outcome = 'Ran' | 'Skipped';

/** De las claves de archivo dadas, las que ningún comprobante de pago respalda. */
export function createSqlProofKeys(
  execute: ProcedureExecutor,
): (keys: readonly string[]) => Promise<string[]> {
  return async (keys) => {
    const result = await execute<{ StorageKey: string }>(
      'dbo.SP_Payments_ListUnreferencedProofKeys',
      [{ name: 'Keys', type: sql.NVarChar(sql.MAX), value: JSON.stringify(keys) }],
    );
    return result.rows.map((row) => row.StorageKey);
  };
}

/** Adaptador SQL de los trabajos: el bloqueo de ejecución única y el trabajo mismo viven en SP_Jobs_*. */
export function createSqlJobs(execute: ProcedureExecutor): Omit<JobsPort, 'sweepOrphanProofs'> {
  return {
    async expirePayments(batchSize) {
      const result = await execute(
        'dbo.SP_Jobs_ExpirePayments',
        [{ name: 'BatchSize', type: sql.Int, value: batchSize }],
        [
          { name: 'Outcome', type: sql.VarChar(10) },
          { name: 'ExpiredOrders', type: sql.Int },
          { name: 'ReleasedReservations', type: sql.Int },
        ],
      );
      return {
        outcome: result.output['Outcome'] as Outcome,
        expiredOrders: Number(result.output['ExpiredOrders'] ?? 0),
        releasedReservations: Number(result.output['ReleasedReservations'] ?? 0),
      };
    },

    async purgeExpired() {
      const result = await execute(
        'dbo.SP_Jobs_PurgeExpired',
        [],
        [
          { name: 'Outcome', type: sql.VarChar(10) },
          { name: 'PurgedIdempotency', type: sql.Int },
          { name: 'PurgedRefreshTokens', type: sql.Int },
          { name: 'PurgedWebhooks', type: sql.Int },
          { name: 'PurgedGuestCarts', type: sql.Int },
          { name: 'PurgedReservations', type: sql.Int },
          { name: 'PurgedDdlHistory', type: sql.Int },
        ],
      );
      const count = (name: string): number => Number(result.output[name] ?? 0);
      return {
        outcome: result.output['Outcome'] as Outcome,
        purgedIdempotency: count('PurgedIdempotency'),
        purgedRefreshTokens: count('PurgedRefreshTokens'),
        purgedWebhooks: count('PurgedWebhooks'),
        purgedGuestCarts: count('PurgedGuestCarts'),
        purgedReservations: count('PurgedReservations'),
        purgedDdlHistory: count('PurgedDdlHistory'),
      };
    },

    async reconcile() {
      const result = await execute(
        'dbo.SP_Jobs_ReconcileAmounts',
        [],
        [
          { name: 'Outcome', type: sql.VarChar(10) },
          { name: 'AmountDiscrepancies', type: sql.Int },
          { name: 'InventoryDiscrepancies', type: sql.Int },
        ],
      );
      return {
        outcome: result.output['Outcome'] as Outcome,
        amountDiscrepancies: Number(result.output['AmountDiscrepancies'] ?? 0),
        inventoryDiscrepancies: Number(result.output['InventoryDiscrepancies'] ?? 0),
      };
    },
  };
}
