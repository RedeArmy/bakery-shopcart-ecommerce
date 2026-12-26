import sql from 'mssql';
import type { ProcedureExecutor } from '../../../platform/db/execute-procedure.js';
import type { PaymentsRepository } from '../application/payments-repository.js';

/** Adaptador SQL del cierre de los reembolsos. */
export function createSqlPaymentsRepository(execute: ProcedureExecutor): PaymentsRepository {
  return {
    async markRefund(
      actor: number,
      idRefund: number,
      status: 'Processed' | 'Failed',
      externalReference: string | null,
    ): Promise<void> {
      await execute('dbo.SP_Refunds_Mark', [
        { name: 'IDActor', type: sql.Int, value: actor },
        { name: 'IDRefund', type: sql.Int, value: idRefund },
        { name: 'Status', type: sql.NVarChar(12), value: status },
        { name: 'ExternalReference', type: sql.NVarChar(80), value: externalReference },
      ]);
    },
  };
}
