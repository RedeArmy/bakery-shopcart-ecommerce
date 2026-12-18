import sql from 'mssql';
import type { ProcedureExecutor } from '../../../platform/db/execute-procedure.js';
import type { RoleName } from '../../../platform/security/tokens.js';
import type { AuthRepositoryPort, UserRecord } from '../application/auth-service.js';

interface UserRow {
  IDUser: number;
  RoleName: RoleName;
  Email: string;
  FullName: string;
  Phone: string | null;
  IsActive: boolean;
  /** SP_Users_GetByEmail no lo devuelve: quien inicia sesión por correo nunca es un invitado */
  IsGuest?: boolean;
}

const toUser = (row: UserRow): UserRecord => ({
  idUser: row.IDUser,
  role: row.RoleName,
  email: row.Email,
  fullName: row.FullName,
  phone: row.Phone,
  isActive: row.IsActive,
  isGuest: row.IsGuest ?? false,
});

/** Adaptador SQL de la autenticación: no hay SQL en línea, solo llamadas a procedimientos con parámetros tipados. */
export function createSqlAuthRepository(execute: ProcedureExecutor): AuthRepositoryPort {
  return {
    async findById(idUser) {
      const result = await execute<UserRow>('dbo.SP_Users_GetById', [
        { name: 'IDUser', type: sql.Int, value: idUser },
      ]);
      const row = result.rows[0];
      return row === undefined ? null : toUser(row);
    },

    async saveRefreshToken(input) {
      await execute(
        'dbo.SP_Tokens_Save',
        [
          { name: 'IDUser', type: sql.Int, value: input.idUser },
          { name: 'IDFamily', type: sql.UniqueIdentifier, value: input.idFamily },
          { name: 'TokenHash', type: sql.Char(64), value: input.tokenHash },
          { name: 'ExpiresAt', type: sql.DateTime2(3), value: input.expiresAt },
        ],
        [{ name: 'IDRefreshToken', type: sql.BigInt }],
      );
    },

    async createGuest() {
      const result = await execute(
        'dbo.SP_Users_CreateGuest',
        [],
        [{ name: 'IDUser', type: sql.Int }],
      );
      return result.output['IDUser'] as number;
    },

    async setGuestContact(input) {
      await execute('dbo.SP_Users_SetGuestContact', [
        { name: 'IDUser', type: sql.Int, value: input.idUser },
        { name: 'Email', type: sql.NVarChar(256), value: input.email },
        { name: 'FullName', type: sql.NVarChar(120), value: input.fullName },
        { name: 'Phone', type: sql.NVarChar(20), value: input.phone },
      ]);
    },
  };
}
