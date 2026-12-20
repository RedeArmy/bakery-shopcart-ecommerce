// cspell:disable
import { expect, test as base } from '@playwright/test';
import type { BrowserContext, Locator, Page } from '@playwright/test';

export interface Violation {
  directive: string;
  blocked: string;
  page: string;
}

/**
 * La política de contenido se aplica (ADR-0041): lo que no permite queda bloqueado en silencio para quien mira la pantalla. Cada
 * contexto anota los avisos `securitypolicyviolation` de todos sus documentos y la prueba que provoque uno falla.
 */
async function watchPolicy(context: BrowserContext): Promise<Violation[]> {
  const seen: Violation[] = [];
  await context.exposeBinding('__cspViolation', (_source, violation: Violation) => {
    seen.push(violation);
  });
  await context.addInitScript(() => {
    document.addEventListener('securitypolicyviolation', (event) => {
      void (
        window as unknown as { __cspViolation: (violation: Violation) => Promise<void> }
      ).__cspViolation({
        directive: event.effectiveDirective,
        blocked: event.blockedURI,
        page: location.pathname,
      });
    });
  });
  return seen;
}

// El borde deja pasar 10 llamadas por minuto a /auth (ráfaga de 5) y cada ingreso, registro, sesión de invitado o recarga con
// sesión cuenta. Por eso el personal inicia sesión UNA vez por ejecución y todas las pruebas de administración comparten esa
// pestaña (con un solo trabajador, ver playwright.config.ts): navegan con el menú, sin recargar, para no renovar la sesión.
// La contraseña de la cuenta de demostración sale del entorno (E2E_ADMIN_PASSWORD, el valor de SEED_ADMIN_PASSWORD del .env):
// nunca se escribe en el repositorio. Sin ella las pruebas de personal se omiten.

/** Los avisos de la pestaña del personal, que vive más que una prueba. */
const staffViolations = new WeakMap<Page, Violation[]>();

export const test = base.extend<{ staff: Page }, { staffSession: Page | null }>({
  context: async ({ context }, use) => {
    const violations = await watchPolicy(context);
    await use(context);
    expect(violations, 'Content-Security-Policy violations').toEqual([]);
  },

  staffSession: [
    async ({ browser }, use, workerInfo) => {
      const password = process.env['E2E_ADMIN_PASSWORD'];
      if (password === undefined) {
        await use(null);
        return;
      }
      const context = await browser.newContext({ baseURL: workerInfo.project.use.baseURL });
      const violations = await watchPolicy(context);
      const page = await context.newPage();
      await page.goto('/login');
      await page.getByLabel('Correo electrónico').fill('admin@shopcart.test');
      await page.getByLabel('Contraseña').fill(password);
      await page.getByRole('button', { name: 'Iniciar sesión' }).click();
      // El personal entra a su panel y no a la tienda
      await expect(page).toHaveURL(/\/admin$/);
      await expect(
        page.getByRole('banner').getByRole('link', { name: 'Sucursales' }),
      ).toBeVisible();
      staffViolations.set(page, violations);
      await use(page);
      await context.close();
    },
    { scope: 'worker' },
  ],

  /** La pestaña del personal, ya con sesión; la prueba se omite si no hay contraseña. */
  staff: async ({ staffSession }, use) => {
    base.skip(staffSession === null, 'Falta E2E_ADMIN_PASSWORD');
    const page = staffSession as Page;
    await use(page);
    // Se vacía tras comprobar: el aviso se atribuye a la prueba que lo provocó
    expect(staffViolations.get(page)?.splice(0), 'Content-Security-Policy violations').toEqual([]);
  },
});

/**
 * Espera a que algo se vea y, si la pantalla muestra un error con «Reintentar», lo pulsa y sigue esperando, como haría una persona.
 * El servidor limita por minuto las lecturas públicas desde una misma dirección y la suite las hace todas desde una: una lista que
 * la primera vez llega con error no es un defecto de la pantalla, que ya ofrece reintentar.
 */
export async function expectVisibleRetrying(
  page: Page,
  target: Locator,
  timeoutMs = 60_000,
): Promise<void> {
  await expect(async () => {
    const retry = page.getByRole('main').getByRole('button', { name: 'Reintentar' });
    if (await retry.isVisible()) await retry.click();
    await expect(target).toBeVisible({ timeout: 5_000 });
  }).toPass({ timeout: timeoutMs });
}

export { expect };
