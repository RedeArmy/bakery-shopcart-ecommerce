import sql from 'mssql';
import type { ProcedureExecutor } from '../../../platform/db/execute-procedure.js';
import type { OrdersRepository, ReturnLineInput } from '../application/orders-repository.js';

/** Adaptador SQL de los pedidos: la pertenencia se comprueba dentro de cada procedimiento con el actor del token. */
export function createSqlOrdersRepository(execute: ProcedureExecutor): OrdersRepository {
  return {
    async registerReturn(
      actor: number,
      idOrder: number,
      reason: string,
      lines: readonly ReturnLineInput[],
    ): Promise<{ idReturn: number; idRefund: number; refundAmount: string }> {
      const result = await execute(
        'dbo.SP_Returns_Register',
        [
          { name: 'IDActor', type: sql.Int, value: actor },
          { name: 'IDOrder', type: sql.Int, value: idOrder },
          { name: 'Reason', type: sql.NVarChar(250), value: reason },
          { name: 'Lines', type: sql.NVarChar(sql.MAX), value: JSON.stringify(lines) },
        ],
        [
          { name: 'IDReturn', type: sql.Int },
          { name: 'IDRefund', type: sql.Int },
          { name: 'RefundAmountText', type: sql.VarChar(25) },
        ],
      );
      return {
        idReturn: result.output['IDReturn'] as number,
        idRefund: result.output['IDRefund'] as number,
        // El importe ya viene como texto de dos decimales desde la base de datos: nunca pasa por un número de coma flotante
        refundAmount: result.output['RefundAmountText'] as string,
      };
    },
  };
}
