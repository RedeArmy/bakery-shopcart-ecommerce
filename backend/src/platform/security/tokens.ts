import { createHash } from 'node:crypto';
import { errors, jwtVerify } from 'jose';
import type { Clock } from '../../shared-kernel/index.js';

export type RoleName = 'Customer' | 'Operator' | 'Administrator';

export interface AccessClaims {
  idUser: number;
  role: RoleName;
  /** La versión de los tokens de la cuenta (claim «ver»); falta en los emitidos antes de existir, y vale 0 */
  version?: number;
}

export interface TokenConfig {
  accessSecret: string;
  /** La llave que se retira en una rotación: sigue verificando los tokens que ya salieron, pero nadie firma con ella */
  previousAccessSecret?: string;
}

/**
 * Identificador de una llave: ocho caracteres base64url de su resumen con una etiqueta. No permite recuperar el secreto y el backend .NET
 * calcula el mismo, de modo que el `kid` de un token dice con cuál de las dos llaves se firmó.
 */
export const accessKeyId = (secret: string): string =>
  createHash('sha256')
    .update(`shopcart:access-key-id:${secret}`)
    .digest()
    .subarray(0, 6)
    .toString('base64url');

const ISSUER = 'shopcart';
const ROLES: ReadonlySet<string> = new Set(['Customer', 'Operator', 'Administrator']);

/**
 * Verifica el access token. Este backend nunca lo emite: el inicio de sesión, la renovación y las cuentas de invitado los sirve el
 * backend .NET, que firma con el mismo secreto (HS256, emisor "shopcart"). Las pruebas firman los suyos con
 * `tests/support/access-token.ts`.
 */
export function createTokenService(config: TokenConfig, clock: Clock) {
  const encoder = new TextEncoder();
  const keys = [config.accessSecret, config.previousAccessSecret]
    .filter((secret): secret is string => secret !== undefined && secret !== '')
    .map((secret) => ({ id: accessKeyId(secret), key: encoder.encode(secret) }));

  // Con kid, la llave que lo lleva y ninguna otra; sin kid (un token anterior a la rotación) prueba las configuradas en orden
  const candidates = (kid: string | undefined) =>
    kid === undefined ? keys : keys.filter((candidate) => candidate.id === kid);

  return {
    /** Devuelve null ante cualquier token inválido, vencido o de otro algoritmo: el llamador responde 401 sin distinguir */
    async verifyAccess(token: string): Promise<AccessClaims | null> {
      try {
        const options = { algorithms: ['HS256'], issuer: ISSUER, currentDate: clock.now() };
        const kid = decodeKid(token);
        let verified: Awaited<ReturnType<typeof jwtVerify>> | null = null;
        for (const candidate of candidates(kid)) {
          try {
            verified = await jwtVerify(token, candidate.key, options);
            break;
          } catch (error) {
            // Solo una firma que no coincide pasa a la llave siguiente; un token vencido o mal formado es inválido con cualquiera
            if (!(error instanceof errors.JWSSignatureVerificationFailed)) return null;
          }
        }
        if (verified === null) return null;
        const { payload } = verified;
        const idUser = Number(payload.sub);
        const role = payload['role'];
        if (!Number.isInteger(idUser) || typeof role !== 'string' || !ROLES.has(role)) {
          return null;
        }
        const version = payload['ver'];
        if (version === undefined) return { idUser, role: role as RoleName };
        if (!Number.isInteger(version)) return null;
        return { idUser, role: role as RoleName, version: version as number };
      } catch {
        return null;
      }
    },
  };
}

/** El `kid` de la cabecera sin verificar nada: solo sirve para elegir la llave. Un valor ilegible cuenta como un `kid` que no existe. */
function decodeKid(token: string): string | undefined {
  try {
    const header = JSON.parse(
      Buffer.from(token.split('.')[0] ?? '', 'base64url').toString('utf8'),
    ) as {
      kid?: unknown;
    };
    return typeof header.kid === 'string' ? header.kid : undefined;
  } catch {
    return '';
  }
}

export type TokenService = ReturnType<typeof createTokenService>;
