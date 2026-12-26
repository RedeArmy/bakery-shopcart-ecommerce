import sql from 'mssql';
import type { ProcedureExecutor } from '../../../platform/db/execute-procedure.js';
import type { PaymentsRepository } from '../application/payments-repository.js';

/** Adaptador SQL de la revisión de los depósitos, el efectivo y los reembolsos. */
export function createSqlPaymentsRepository(execute: ProcedureExecutor): PaymentsRepository {
  return {
    /** Resultados esperados en `outcome` (Approved, AlreadyApproved, Orphan, RejectedAmountMismatch); el 422 es para lo inválido. */
    async approve(actor: number, idPayment: number): Promise<string> {
      const result = await execute(
        'dbo.SP_Payments_ApproveDeposit',
        [
          { name: 'IDActor', type: sql.Int, value: actor },
          { name: 'IDPayment', type: sql.Int, value: idPayment },
        ],
        [{ name: 'Outcome', type: sql.VarChar(30) }],
      );
      return result.output['Outcome'] as string;
    },

    async confirmCash(actor: number, idPayment: number): Promise<string> {
      const result = await execute(
        'dbo.SP_Payments_ConfirmCash',
        [
          { name: 'IDActor', type: sql.Int, value: actor },
          { name: 'IDPayment', type: sql.Int, value: idPayment },
        ],
        [{ name: 'Outcome', type: sql.VarChar(30) }],
      );
      return result.output['Outcome'] as string;
    },

    /** Rejected, RejectedOrderCancelled (se agotaron los intentos) o AlreadyRejected. */
    async reject(actor: number, idPayment: number, reason: string): Promise<string> {
      const result = await execute(
        'dbo.SP_Payments_RejectDeposit',
        [
          { name: 'IDActor', type: sql.Int, value: actor },
          { name: 'IDPayment', type: sql.Int, value: idPayment },
          { name: 'Reason', type: sql.NVarChar(250), value: reason },
        ],
        [{ name: 'Outcome', type: sql.VarChar(30) }],
      );
      return result.output['Outcome'] as string;
    },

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
