import sql from 'mssql';
import type { ProcedureExecutor } from '../../../platform/db/execute-procedure.js';
import type { UsersRepository } from '../application/users-repository.js';

/** Adaptador SQL de las cuentas. */
export function createSqlUsersRepository(execute: ProcedureExecutor): UsersRepository {
  return {
    async setUserStatus(actor: number, idUser: number, isActive: boolean): Promise<void> {
      await execute('dbo.SP_Users_SetStatus', [
        { name: 'IDActor', type: sql.Int, value: actor },
        { name: 'IDUser', type: sql.Int, value: idUser },
        { name: 'IsActive', type: sql.Bit, value: isActive },
      ]);
    },
  };
}
