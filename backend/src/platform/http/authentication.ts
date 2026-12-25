import type { Request, RequestHandler } from 'express';
import { AppError } from '../../shared-kernel/index.js';
import type { AccessClaims, RoleName, TokenService } from '../security/tokens.js';

const BEARER = /^Bearer\s+(\S+)$/i;

/** Quien llama, ya verificado: el IDUser sale siempre de aquí y nunca del cuerpo, la ruta o la consulta. */
export function currentUser(req: Request): AccessClaims | undefined {
  return (req.res?.locals['user'] as AccessClaims | undefined) ?? undefined;
}

/** Igual que currentUser pero para rutas protegidas: authenticate ya garantizó que existe. */
export function requireUser(req: Request): AccessClaims {
  const user = currentUser(req);
  if (user === undefined) throw new AppError(401, 'UNAUTHENTICATED', 'Authentication is required');
  return user;
}

/** El estado de una cuenta: null si no existe. */
export type AccountState = (
  idUser: number,
) => Promise<{ isActive: boolean; tokenVersion: number } | null>;

const SAFE_METHODS: ReadonlySet<string> = new Set(['GET', 'HEAD', 'OPTIONS']);

// El personal ve datos de otros y una escritura cambia algo: ahí se consulta la cuenta, igual que en el backend .NET
const needsCurrentAccount = (claims: AccessClaims, method: string): boolean =>
  claims.role !== 'Customer' || !SAFE_METHODS.has(method);

async function isCurrent(accounts: AccountState, claims: AccessClaims): Promise<boolean> {
  const account = await accounts(claims.idUser);
  return account !== null && account.isActive && account.tokenVersion === (claims.version ?? 0);
}

/**
 * Verifica el access token. Si es opcional, una petición sin token pasa como visitante; uno inválido nunca pasa. Un token de una cuenta
 * desactivada o de una versión anterior deja de valer antes de vencer.
 */
export function createAuthenticate(
  tokens: TokenService,
  accounts: AccountState,
  options: { optional?: boolean } = {},
): RequestHandler {
  return async (req, res, next) => {
    const header = req.header('Authorization');
    if (header === undefined) {
      if (options.optional === true) {
        next();
        return;
      }
      throw new AppError(401, 'UNAUTHENTICATED', 'Authentication is required');
    }
    const token = BEARER.exec(header)?.[1];
    const claims = token === undefined ? null : await tokens.verifyAccess(token);
    if (
      claims === null ||
      (needsCurrentAccount(claims, req.method) && !(await isCurrent(accounts, claims)))
    )
      throw new AppError(401, 'TOKEN_INVALID', 'The access token is invalid or expired');
    res.locals['user'] = claims;
    next();
  };
}

/** 403 cuando el rol no alcanza; 401 es solo para token ausente o vencido. */
export function requireRole(...roles: RoleName[]): RequestHandler {
  return (req, _res, next) => {
    const user = requireUser(req);
    if (!roles.includes(user.role)) {
      throw new AppError(403, 'FORBIDDEN', 'The role is not allowed to do this');
    }
    next();
  };
}
