// cspell:ignore networkidle
import { expect, test } from './fixtures';
import type { Page } from '@playwright/test';

// La política de contenido está en modo solo informe: el navegador no bloquea nada, pero avisa con un evento `securitypolicyviolation`
// de cada cosa que bloquearía. Estas pruebas recorren la tienda y el panel con la política puesta y exigen que no haya ni un aviso:
// así, cuando se decida aplicarla (ADR-0037), ya se sabe que la aplicación no se rompe. Un aviso nuevo es un defecto, de la
// política o del código que lo causa, y se corrige antes de que llegue a producción.

interface Violation {
  directive: string;
  blocked: string;
  page: string;
}

/** Empieza a anotar los avisos de la página, también en los documentos que cargue después (una navegación completa). */
async function listen(page: Page): Promise<void> {
  await page.addInitScript(() => {
    const seen: Violation[] = [];
    (window as unknown as { __csp: Violation[] }).__csp = seen;
    document.addEventListener('securitypolicyviolation', (event) => {
      seen.push({
        directive: event.effectiveDirective,
        blocked: event.blockedURI,
        page: location.pathname,
      });
    });
  });
}

const violationsOf = (page: Page): Promise<Violation[]> =>
  page.evaluate(() => (window as unknown as { __csp?: Violation[] }).__csp ?? []);

test('the edge sends the content policy as report-only, with a destination for its reports', async ({
  request,
}) => {
  const response = await request.get('/');
  const headers = response.headers();

  expect(headers['content-security-policy']).toBeUndefined();
  const policy = headers['content-security-policy-report-only'] ?? '';
  expect(policy).toContain("script-src 'self'");
  expect(policy).toContain("object-src 'none'");
  expect(policy).toContain("frame-ancestors 'none'");
  expect(policy).toContain('report-uri /api/v1/platform/csp-reports');
  expect(headers['reporting-endpoints']).toBe('csp="/api/v1/platform/csp-reports"');
  expect(headers['permissions-policy']).toContain('camera=()');
});

test('the destination of the reports takes a report and answers 204', async ({ request }) => {
  const response = await request.post('/api/v1/platform/csp-reports', {
    headers: { 'content-type': 'application/csp-report' },
    data: JSON.stringify({
      'csp-report': {
        'document-uri': 'http://localhost/e2e',
        'effective-directive': 'img-src',
        'blocked-uri': 'https://example.invalid/a.png',
        disposition: 'report',
      },
    }),
  });
  expect(response.status()).toBe(204);
});

test('the public pages run under the policy with no violation', async ({ page }) => {
  await listen(page);
  const found: Violation[] = [];
  for (const path of ['/', '/catalogue', '/catalogue?category=1', '/cart', '/login', '/register']) {
    await page.goto(path);
    await page.waitForLoadState('networkidle');
    found.push(...(await violationsOf(page)));
  }
  expect(found).toEqual([]);
});

test('the staff panel runs under the policy with no violation', async ({ staff }) => {
  // La pestaña del personal se reutiliza sin recargar (límite de /auth): se instala el aviso en esta página y se navega con el menú
  await staff.evaluate(() => {
    const seen: Violation[] = [];
    (window as unknown as { __csp: Violation[] }).__csp = seen;
    document.addEventListener('securitypolicyviolation', (event) => {
      seen.push({
        directive: event.effectiveDirective,
        blocked: event.blockedURI,
        page: location.pathname,
      });
    });
  });
  const links = staff.getByRole('banner').getByRole('link');
  const total = await links.count();
  for (let index = 0; index < total; index += 1) {
    const link = links.nth(index);
    const href = await link.getAttribute('href');
    if (href?.startsWith('/admin') !== true) continue;
    await link.click();
    await staff.waitForLoadState('networkidle');
  }
  expect(await violationsOf(staff)).toEqual([]);
});
