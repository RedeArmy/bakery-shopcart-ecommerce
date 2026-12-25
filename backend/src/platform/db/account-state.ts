import sql from 'mssql';
import type { AccountState } from '../http/authentication.js';
import type { ProcedureExecutor } from './execute-procedure.js';

/** El estado de la cuenta por procedimiento almacenado: la aplicación no tiene SELECT sobre las tablas. */
export function createSqlAccountState(execute: ProcedureExecutor): AccountState {
  return async (idUser) => {
    const result = await execute<{ IsActive: boolean; TokenVersion: number }>(
      'dbo.SP_Users_GetTokenState',
      [{ name: 'IDUser', type: sql.Int, value: idUser }],
    );
    const row = result.rows[0];
    return row === undefined ? null : { isActive: row.IsActive, tokenVersion: row.TokenVersion };
  };
}
