import { SignJWT } from 'jose';
import type { AccessClaims } from '../../src/platform/security/tokens.js';

/**
 * Firma un access token como lo hace el backend .NET: HS256, emisor "shopcart", el usuario en `sub` y el rol en `role`. Este backend solo
 * los verifica; las pruebas los firman aquí para actuar en nombre de una cuenta sin pasar por el inicio de sesión.
 */
export async function signAccessToken(
  secret: string,
  claims: AccessClaims,
  options: { now?: Date; minutes?: number; keyId?: string } = {},
): Promise<string> {
  const issuedAt = Math.floor((options.now ?? new Date()).getTime() / 1000);
  return new SignJWT({
    role: claims.role,
    ...(claims.version === undefined ? {} : { ver: claims.version }),
  })
    .setProtectedHeader(
      options.keyId === undefined ? { alg: 'HS256' } : { alg: 'HS256', kid: options.keyId },
    )
    .setSubject(String(claims.idUser))
    .setIssuer('shopcart')
    .setIssuedAt(issuedAt)
    .setExpirationTime(issuedAt + (options.minutes ?? 15) * 60)
    .sign(new TextEncoder().encode(secret));
}
