import { Router } from 'express';
import type { CookieOptions, RequestHandler } from 'express';
import { z } from 'zod';
import { requireUser } from '../../../platform/http/authentication.js';
import { unwrap } from '../../../platform/http/unwrap.js';
import type { AuthService } from '../application/auth-service.js';

const email = z.string().trim().toLowerCase().pipe(z.email().max(256));

const phone = z
  .string()
  .trim()
  .regex(/^[0-9+() -]{6,20}$/)
  .nullish()
  .transform((value) => value ?? null);

const guestContactBody = z.object({
  email,
  fullName: z.string().trim().min(1).max(120),
  phone,
});

/** La cookie solo viaja a las rutas de autenticación: el resto de la API nunca la recibe (ADR-0026) */
export const REFRESH_COOKIE_NAME = 'refreshToken';
export const REFRESH_COOKIE_PATH = '/api/v1/auth';

export interface RefreshCookieSettings {
  /** Vida de la cookie en milisegundos: la misma que la del token de refresco */
  maxAgeMs: number;
  /** Solo con HTTPS; en desarrollo local por http el navegador la descartaría */
  secure: boolean;
}

export interface AuthRouteDependencies {
  service: AuthService;
  authenticate: RequestHandler;
  /** Límite de docs/api/conventions.md: 5 por minuto, el mismo del inicio de sesión que sirve .NET */
  limitAuthentication: RequestHandler;
  refreshCookie: RefreshCookieSettings;
}

export function createAuthRouter({
  service,
  authenticate,
  limitAuthentication,
  refreshCookie,
}: AuthRouteDependencies): Router {
  const router = Router();
  const cookieBase: CookieOptions = {
    httpOnly: true,
    sameSite: 'strict',
    secure: refreshCookie.secure,
    path: REFRESH_COOKIE_PATH,
  };

  // El inicio de sesión, la renovación, el cierre de sesión y el perfil los sirve el backend .NET; aquí quedan las cuentas de invitado.

  // Quien compra sin registrarse recibe una sesión de invitado; el límite es el mismo que el del inicio de sesión
  router.post('/auth/guest', limitAuthentication, async (_req, res) => {
    const session = await service.startGuest();
    res.cookie(REFRESH_COOKIE_NAME, session.refreshToken, {
      ...cookieBase,
      maxAge: refreshCookie.maxAgeMs,
    });
    res.status(201).json(session);
  });

  router.put('/auth/guest/contact', authenticate, async (req, res) => {
    const body = guestContactBody.parse(req.body);
    res.json(unwrap(await service.setGuestContact(requireUser(req).idUser, body)));
  });

  return router;
}
