// cspell:ignore networkidle
import { expect, test } from './fixtures';

// La política de contenido se aplica (ADR-0041). La fixture de todas las pruebas falla ante cualquier aviso `securitypolicyviolation`;
// aquí se comprueban la cabecera y el destino de los informes, se recorren las páginas que las demás pruebas no visitan y se verifica
// que el bloqueo es real.

test('the edge enforces the content policy, with a destination for its reports', async ({
  request,
}) => {
  const response = await request.get('/');
  const headers = response.headers();

  expect(headers['content-security-policy-report-only']).toBeUndefined();
  const policy = headers['content-security-policy'] ?? '';
  expect(policy).toContain("script-src 'self'");
  expect(policy).toContain("object-src 'none'");
  expect(policy).toContain("frame-ancestors 'none'");
  expect(policy).toContain('report-uri /api/v1/platform/csp-reports');
  expect(headers['reporting-endpoints']).toBe('csp="/api/v1/platform/csp-reports"');
  expect(headers['permissions-policy']).toContain('camera=()');
});

test('the edge asks for HTTPS only when TLS ends in front of it', async ({ request }) => {
  const plain = await request.get('/');
  const secure = await request.get('/', { headers: { 'x-forwarded-proto': 'https' } });

  expect(plain.headers()['strict-transport-security']).toBeUndefined();
  expect(secure.headers()['strict-transport-security']).toBe('max-age=31536000');
});

test('the destination of the reports takes a report and answers 204', async ({ request }) => {
  const response = await request.post('/api/v1/platform/csp-reports', {
    headers: { 'content-type': 'application/csp-report' },
    data: JSON.stringify({
      'csp-report': {
        'document-uri': 'http://localhost/e2e',
        'effective-directive': 'img-src',
        'blocked-uri': 'https://example.invalid/a.png',
        disposition: 'enforce',
      },
    }),
  });
  expect(response.status()).toBe(204);
});

test('the browser blocks an inline script', async ({ browser, baseURL }) => {
  // Contexto aparte: este aviso es el esperado y no debe hacer fallar la fixture
  const context = await browser.newContext({ baseURL: baseURL ?? '' });
  const page = await context.newPage();
  await page.goto('/');

  const ran = await page.evaluate(() => {
    const script = document.createElement('script');
    script.textContent = 'window.__inline = true';
    document.body.append(script);
    return (window as unknown as { __inline?: boolean }).__inline === true;
  });

  expect(ran).toBe(false);
  await context.close();
});

test('the public pages run under the policy with no violation', async ({ page }) => {
  for (const path of ['/', '/catalogue', '/catalogue?category=1', '/cart', '/login', '/register']) {
    const response = await page.goto(path);
    await page.waitForLoadState('networkidle');
    // La página se sirvió con la política y la aplicación llegó a pintar: sin esto, una página en blanco también «no avisa»
    expect(response?.headers()['content-security-policy'], path).toBeDefined();
    await expect(page.getByRole('main'), path).toBeVisible();
  }
});

test('the staff panel runs under the policy with no violation', async ({ staff }) => {
  // La pestaña del personal se reutiliza sin recargar (límite de /auth): se navega con el menú
  const links = staff.getByRole('banner').getByRole('link');
  const total = await links.count();
  let visited = 0;
  for (let index = 0; index < total; index += 1) {
    const link = links.nth(index);
    const href = await link.getAttribute('href');
    if (href?.startsWith('/admin') !== true) continue;
    await link.click();
    await staff.waitForLoadState('networkidle');
    await expect(staff).toHaveURL((url) => url.pathname === href);
    await expect(staff.getByRole('main'), href).toBeVisible();
    visited += 1;
  }
  // Un menú sin enlaces del panel no habría recorrido nada
  expect(visited).toBeGreaterThan(1);
});
