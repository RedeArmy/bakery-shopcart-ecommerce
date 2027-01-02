import type { components } from '../api/generated/schema';
import { createApiClient } from '../api/client';
import { unwrap } from '../api/result';
import { TERMS_VERSION } from '../legal/version';
import { createLocalStorageHint, createSessionStore } from './session-store';
import type { SessionHint, SessionStore, SessionUser } from './session-store';

type Session = components['schemas']['Session'];
type SecondFactorChallenge = components['schemas']['SecondFactorChallenge'];
type SecondFactorSetup = components['schemas']['SecondFactorSetup'];

/**
 * Lo que sale de enviar la contraseña: la sesión abierta o, para el personal, el segundo paso que falta (escribir un código si ya
 * tiene el segundo factor, o activarlo si aún no). El desafío no abre sesión: solo sirve para las rutas del segundo factor.
 */
export type SignInResult =
  { kind: 'session'; user: SessionUser } | { kind: 'challenge'; challenge: SecondFactorChallenge };

/** La activación ya confirmada: los códigos de recuperación y la sesión, que se abre cuando la persona dice que los guardó. */
export interface SecondFactorEnrolled {
  recoveryCodes: string[];
  open: () => SessionUser;
}

export interface AuthOptions {
  /** Origen del API; con rutas absolutas del contrato (/api/v1/...) basta el origen de la página */
  baseUrl?: string;
  fetchImpl?: typeof fetch;
  store?: SessionStore;
  hint?: SessionHint;
}

export interface RegisterInput {
  email: string;
  password: string;
  fullName: string;
  phone?: string | null;
}

// Las llamadas de autenticación nunca llevan el access token ni disparan una renovación
const AUTH_PATHS = new Set([
  '/api/v1/auth/login',
  '/api/v1/auth/register',
  '/api/v1/auth/refresh',
  '/api/v1/auth/logout',
  // Los tres pasos del segundo factor ocurren antes de tener sesión: no llevan token ni disparan una renovación
  '/api/v1/auth/second-factor/verify',
  '/api/v1/auth/second-factor/enrolment',
  '/api/v1/auth/second-factor/enrolment/confirm',
  // Abrir la sesión de un invitado no tiene sesión previa: no lleva token ni dispara una renovación
  '/api/v1/auth/guest',
  // Quien usa un enlace del correo o pide uno no necesita sesión
  '/api/v1/auth/password/forgot',
  '/api/v1/auth/password/reset',
  '/api/v1/auth/email/verify',
]);

/**
 * Las pestañas comparten la cookie, así que renuevan por turnos: dos a la vez enviarían el mismo token y el servidor lo
 * tomaría como robado. Sin Web Locks (una página servida sin HTTPS) cada pestaña renueva por su cuenta.
 */
const oneTabAtATime = async (work: () => Promise<boolean>): Promise<boolean> =>
  'locks' in navigator ? await navigator.locks.request('shopcart-session-renewal', work) : work();

// Con estos estados el servidor no llegó a decidir sobre la cookie: la sesión puede seguir viva
const isUndecided = (status: number): boolean => status === 429 || status >= 500;

/**
 * Sesión del navegador: access token en memoria, refresh token en la cookie HttpOnly (ADR-0026). El cliente que devuelve
 * (`api`) añade el token y, ante un 401, renueva una sola vez aunque fallen varias peticiones a la vez (single-flight) y
 * repite la petición con el token nuevo.
 */
export function createAuth(options: AuthOptions = {}) {
  const store = options.store ?? createSessionStore();
  const hint = options.hint ?? createLocalStorageHint();
  // Se resuelve en cada llamada para que las pruebas puedan sustituir fetch después de crear la sesión
  const send: typeof fetch = options.fetchImpl ?? ((input, init) => globalThis.fetch(input, init));
  const baseUrl = options.baseUrl ?? '';
  const plain = createApiClient(baseUrl, send);

  const signIn = (session: Session): SessionUser => {
    store.set({ status: 'authenticated', user: session.user, accessToken: session.accessToken });
    hint.set();
    return session.user;
  };
  const signOut = (): void => {
    store.set({ status: 'anonymous', user: null, accessToken: null });
    hint.clear();
  };

  let inFlight: Promise<boolean> | null = null;

  async function renew(): Promise<boolean> {
    try {
      const result = await plain.POST('/api/v1/auth/refresh');
      if (result.data === undefined) {
        if (isUndecided(result.response.status)) return false;
        // El servidor rechazó la cookie (vencida, revocada o reutilizada): no hay sesión que conservar
        signOut();
        return false;
      }
      signIn(result.data);
      return true;
    } catch {
      // Sin red no se sabe si la sesión sigue viva: no se cierra, solo no se pudo renovar ahora
      return false;
    }
  }

  /** Una sola renovación a la vez: las demás peticiones esperan la misma promesa. */
  const refresh = (): Promise<boolean> => {
    inFlight ??= oneTabAtATime(renew).finally(() => {
      inFlight = null;
    });
    return inFlight;
  };

  const withToken = (request: Request, token: string | null): Request => {
    if (token === null) return request;
    const headers = new Headers(request.headers);
    headers.set('Authorization', `Bearer ${token}`);
    return new Request(request, { headers });
  };

  const authFetch = async (
    input: Request | string | URL,
    init?: RequestInit,
  ): Promise<Response> => {
    const request = input instanceof Request ? input : new Request(input, init);
    if (AUTH_PATHS.has(new URL(request.url).pathname)) return send(request);

    const used = store.get().accessToken;
    // El cuerpo de una petición se consume al enviarla: se guarda una copia para poder repetirla
    const spare = request.clone();
    const response = await send(withToken(request, used));
    if (response.status !== 401 || used === null) return response;

    // Otra petición ya pudo renovar mientras esta esperaba: se reutiliza su token en vez de renovar de nuevo
    const current = store.get().accessToken;
    const renewed = current !== null && current !== used ? true : await refresh();
    if (!renewed) return response;
    return send(withToken(spare, store.get().accessToken));
  };

  const api = createApiClient(baseUrl, authFetch);

  /** Envía la contraseña: abre la sesión, o devuelve el segundo paso si la cuenta es del personal. */
  async function login(email: string, password: string): Promise<SignInResult> {
    const data = unwrap(await plain.POST('/api/v1/auth/login', { body: { email, password } }));
    return 'challengeToken' in data
      ? { kind: 'challenge', challenge: data }
      : { kind: 'session', user: signIn(data) };
  }

  return {
    api,
    getState: () => store.get(),
    subscribe: (listener: () => void) => store.subscribe(listener),
    refresh,

    /** Al arrancar: si este navegador tuvo sesión intenta recuperarla con la cookie; si no, es un visitante anónimo. */
    async restore(): Promise<void> {
      if (store.get().status !== 'unknown') return;
      if (hint.has()) await refresh();
      if (store.get().status === 'unknown') {
        store.set({ status: 'anonymous', user: null, accessToken: null });
      }
    },

    login,

    /** El segundo paso de quien ya tiene el segundo factor: un código de la aplicación o uno de recuperación abre la sesión. */
    async verifySecondFactor(challengeToken: string, code: string): Promise<SessionUser> {
      return signIn(
        unwrap(
          await plain.POST('/api/v1/auth/second-factor/verify', { body: { challengeToken, code } }),
        ),
      );
    },

    /** Pide el secreto para activar el segundo factor; empezar otra vez reemplaza el que no se llegó a confirmar. */
    async startSecondFactorSetup(challengeToken: string): Promise<SecondFactorSetup> {
      return unwrap(
        await plain.POST('/api/v1/auth/second-factor/enrolment', { body: { challengeToken } }),
      );
    },

    /** Confirma el factor con el primer código. La sesión no se abre hasta `open()`, para que se vean los códigos de recuperación. */
    async confirmSecondFactorSetup(
      challengeToken: string,
      code: string,
    ): Promise<SecondFactorEnrolled> {
      const enrolled = unwrap(
        await plain.POST('/api/v1/auth/second-factor/enrolment/confirm', {
          body: { challengeToken, code },
        }),
      );
      return { recoveryCodes: enrolled.recoveryCodes, open: () => signIn(enrolled.session) };
    },

    /** Crea la cuenta e inicia sesión: el registro solo devuelve el identificador. */
    async register(input: RegisterInput): Promise<SessionUser> {
      unwrap(
        await plain.POST('/api/v1/auth/register', {
          body: { ...input, phone: input.phone ?? null, termsVersion: TERMS_VERSION },
        }),
      );
      const opened = await login(input.email, input.password);
      // Una cuenta recién creada es de un cliente, que nunca recibe el segundo paso
      if (opened.kind !== 'session') throw new Error('Unexpected second step after registering');
      return opened.user;
    },

    /** Abre la sesión de un invitado: una cuenta sin contraseña para usar un cupón y pagar sin registrarse (ADR-0027). */
    async startGuest(): Promise<SessionUser> {
      return signIn(unwrap(await plain.POST('/api/v1/auth/guest')));
    },

    /** Actualiza los datos del usuario de la sesión (el contacto que dio el invitado) sin tocar los tokens. */
    updateUser(user: SessionUser): void {
      const current = store.get();
      if (current.status === 'authenticated') store.set({ ...current, user });
    },

    async forgotPassword(email: string): Promise<void> {
      unwrap(await plain.POST('/api/v1/auth/password/forgot', { body: { email } }));
    },

    /** La contraseña nueva cierra todas las sesiones, también la de este navegador. */
    async resetPassword(token: string, password: string): Promise<void> {
      unwrap(await plain.POST('/api/v1/auth/password/reset', { body: { token, password } }));
      signOut();
    },

    /** Cambia la contraseña de la sesión: el servidor cierra las demás y devuelve una nueva. */
    async changePassword(currentPassword: string, newPassword: string): Promise<void> {
      signIn(
        unwrap(
          await api.POST('/api/v1/auth/password/change', {
            body: { currentPassword, newPassword },
          }),
        ),
      );
    },

    async verifyEmail(token: string): Promise<void> {
      unwrap(await plain.POST('/api/v1/auth/email/verify', { body: { token } }));
      const current = store.get();
      if (current.status === 'authenticated' && current.user !== null) {
        store.set({ ...current, user: { ...current.user, emailVerified: true } });
      }
    },

    async resendVerification(): Promise<void> {
      unwrap(await api.POST('/api/v1/auth/email/verification'));
    },

    /** La copia de lo que la tienda sabe de quien tiene la sesión. */
    async personalData() {
      return unwrap(await api.GET('/api/v1/account/data'));
    },

    /** Borra la cuenta. La sesión se olvida aparte, cuando la pantalla ya se haya ido. */
    async eraseAccount(password: string): Promise<void> {
      unwrap(await api.POST('/api/v1/account/erasure', { body: { password } }));
    },

    /** Deja de considerar que este navegador tiene sesión, sin avisar al servidor. */
    forget(): void {
      signOut();
    },

    async logout(): Promise<void> {
      try {
        await plain.POST('/api/v1/auth/logout');
      } finally {
        // Aunque el servidor no responda, este navegador deja de considerarse con sesión
        signOut();
      }
    },
  };
}

export type Auth = ReturnType<typeof createAuth>;
