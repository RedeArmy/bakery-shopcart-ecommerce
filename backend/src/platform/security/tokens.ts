import { jwtVerify } from 'jose';
import type { Clock } from '../../shared-kernel/index.js';

export type RoleName = 'Customer' | 'Operator' | 'Administrator';

export interface AccessClaims {
  idUser: number;
  role: RoleName;
}

export interface TokenConfig {
  accessSecret: string;
}

const ISSUER = 'shopcart';
const ROLES: ReadonlySet<string> = new Set(['Customer', 'Operator', 'Administrator']);

/**
 * Verifica el access token. Este backend nunca lo emite: el inicio de sesión, la renovación y las cuentas de invitado los sirve el
 * backend .NET, que firma con el mismo secreto (HS256, emisor "shopcart"). Las pruebas firman los suyos con
 * `tests/support/access-token.ts`.
 */
export function createTokenService(config: TokenConfig, clock: Clock) {
  const key = new TextEncoder().encode(config.accessSecret);

  return {
    /** Devuelve null ante cualquier token inválido, vencido o de otro algoritmo: el llamador responde 401 sin distinguir */
    async verifyAccess(token: string): Promise<AccessClaims | null> {
      try {
        const { payload } = await jwtVerify(token, key, {
          algorithms: ['HS256'],
          issuer: ISSUER,
          currentDate: clock.now(),
        });
        const idUser = Number(payload.sub);
        const role = payload['role'];
        if (!Number.isInteger(idUser) || typeof role !== 'string' || !ROLES.has(role)) {
          return null;
        }
        return { idUser, role: role as RoleName };
      } catch {
        return null;
      }
    },
  };
}

export type TokenService = ReturnType<typeof createTokenService>;
