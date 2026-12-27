import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createAuth } from '../../src/shared/auth/session';
import { createSessionStore } from '../../src/shared/auth/session-store';
import type { SessionHint } from '../../src/shared/auth/session-store';
import { apiError, installFakeApi, json, session } from './support/fake-api';

/** jsdom no trae Web Locks: un turno por nombre, compartido por las «pestañas», como hace el navegador. */
function installWebLocks() {
  const queues = new Map<string, Promise<unknown>>();
  Object.defineProperty(navigator, 'locks', {
    configurable: true,
    value: {
      request: (name: string, work: () => Promise<unknown>) => {
        const turn = (queues.get(name) ?? Promise.resolve()).then(work);
        queues.set(
          name,
          turn.catch(() => undefined),
        );
        return turn;
      },
    },
  });
}

beforeEach(installWebLocks);

afterEach(() => {
  Reflect.deleteProperty(navigator, 'locks');
  vi.unstubAllGlobals();
});

const sharedHint = (): SessionHint => {
  let value = true;
  return {
    has: () => value,
    set: () => {
      value = true;
    },
    clear: () => {
      value = false;
    },
  };
};

/**
 * Un navegador y un servidor mínimos: todas las pestañas comparten la cookie, que viaja con la petición tal como está al
 * enviarla y solo cambia cuando llega la respuesta. El servidor rota el token y, si le presentan uno ya rotado, cierra la
 * familia entera (`SessionStore.RotateAsync`; en .NET lo comprueba `Two_renewals_at_once_...`).
 */
function browserWithOneCookie() {
  let cookie = 1;
  let current = 1;
  let revoked = false;
  installFakeApi({
    'POST /api/v1/auth/refresh': async () => {
      const presented = cookie;
      await new Promise((resolve) => setTimeout(resolve, 10));
      if (revoked || presented !== current) {
        revoked = true;
        return apiError(401, 'REFRESH_TOKEN_REUSED');
      }
      current += 1;
      cookie = current;
      return json(session('Ana'));
    },
  });
  return { familyRevoked: () => revoked };
}

const openTab = (hint: SessionHint) => {
  const store = createSessionStore();
  const auth = createAuth({ baseUrl: 'http://localhost', store, hint });
  return { auth, store };
};

describe('session renewal with several tabs', () => {
  it('lets two tabs renew one after the other', async () => {
    const server = browserWithOneCookie();
    const hint = sharedHint();
    const [first, second] = [openTab(hint), openTab(hint)];

    await first.auth.restore();
    await second.auth.restore();

    expect(server.familyRevoked()).toBe(false);
    expect(second.store.get().status).toBe('authenticated');
  });

  it('still renews in a browser without Web Locks', async () => {
    Reflect.deleteProperty(navigator, 'locks');
    browserWithOneCookie();
    const tab = openTab(sharedHint());

    await tab.auth.restore();

    expect(tab.store.get().status).toBe('authenticated');
  });

  // TD-19: el single-flight es de cada pestaña; al restaurar la ventana las dos envían la misma cookie
  it('keeps both tabs signed in when they renew at the same time', async () => {
    const server = browserWithOneCookie();
    const hint = sharedHint();
    const [first, second] = [openTab(hint), openTab(hint)];

    await Promise.all([first.auth.restore(), second.auth.restore()]);

    expect(server.familyRevoked()).toBe(false);
    expect(first.store.get().status).toBe('authenticated');
    expect(second.store.get().status).toBe('authenticated');
  });
});

describe('a renewal the server could not answer', () => {
  it.each([
    [429, 'RATE_LIMITED'],
    [500, 'INTERNAL_ERROR'],
    [503, 'SERVICE_BUSY'],
  ])('keeps the hint after a %i, so the next load tries again', async (status, code) => {
    installFakeApi({ 'POST /api/v1/auth/refresh': apiError(status, code) });
    const hint = sharedHint();

    await openTab(hint).auth.restore();

    expect(hint.has()).toBe(true);
  });

  // Sin cookie (borrada o vencida en el navegador) el servidor contesta 400: ahí sí se olvida la sesión
  it.each([
    [400, 'VALIDATION_ERROR'],
    [401, 'REFRESH_TOKEN_INVALID'],
  ])('forgets the hint after a %i', async (status, code) => {
    installFakeApi({ 'POST /api/v1/auth/refresh': apiError(status, code) });
    const hint = sharedHint();

    await openTab(hint).auth.restore();

    expect(hint.has()).toBe(false);
  });
});
