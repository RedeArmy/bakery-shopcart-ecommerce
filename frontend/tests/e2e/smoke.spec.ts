// cspell:ignore personalizados
import { expect, test } from '@playwright/test';

test('the shop answers through the edge and shows its name', async ({ page }) => {
  await page.goto('/');
  await expect(page).toHaveTitle("Luca's Bakery | Pasteles y postres personalizados en Guatemala");
});

test('the API answers through the same origin', async ({ request }) => {
  const response = await request.get('/api/v1/categories');
  expect(response.status()).toBe(200);
});

test('the application script and the style sheet are sent compressed', async ({ request }) => {
  const page = await (await request.get('/')).text();
  const assets = [...page.matchAll(/(?:src|href)="(\/assets\/[^"]+\.(?:js|css))"/g)].map(
    (match) => match[1] as string,
  );
  expect(assets.length).toBeGreaterThanOrEqual(2);
  for (const path of assets) {
    const response = await request.get(path);
    expect(response.status(), path).toBe(200);
    expect(response.headers()['content-encoding'], path).toBe('gzip');
    expect(response.headers()['vary'], path).toContain('Accept-Encoding');
  }
});

test('the API answers are not compressed, because they carry session data (BREACH)', async ({
  request,
}) => {
  const response = await request.get('/api/v1/products?size=20');
  expect(response.status()).toBe(200);
  expect(response.headers()['content-encoding']).toBeUndefined();
});

test('the public branch list is served by the .NET backend through the edge', async ({
  request,
}) => {
  const response = await request.get('/api/v1/branches');
  expect(response.status()).toBe(200);
  // Solo el backend en .NET anuncia las versiones de la API; Express no manda esta cabecera
  expect(response.headers()['api-supported-versions']).toBe('1.0');
  expect(Array.isArray(await response.json())).toBe(true);
});

test('the branch administration is still served by Express', async ({ request }) => {
  const response = await request.get('/api/v1/admin/branches');
  // Sin sesión el panel responde 401 desde Express; si el borde lo enviara al .NET respondería 404
  expect(response.status()).toBe(401);
  expect(response.headers()['api-supported-versions']).toBeUndefined();
});

test('the public catalogue is served by the .NET backend through the edge', async ({ request }) => {
  const categories = await request.get('/api/v1/categories');
  expect(categories.status()).toBe(200);
  expect(categories.headers()['api-supported-versions']).toBe('1.0');

  const products = await request.get('/api/v1/products?size=1');
  expect(products.status()).toBe(200);
  expect(products.headers()['api-supported-versions']).toBe('1.0');
  const page = (await products.json()) as { items: { idProduct: number }[]; total: number };
  expect(page.total).toBeGreaterThan(0);

  const product = await request.get(`/api/v1/products/${page.items[0]?.idProduct}`);
  expect(product.status()).toBe(200);
  expect(product.headers()['api-supported-versions']).toBe('1.0');
});

test('an unknown product answers the error of the contract, from .NET', async ({ request }) => {
  const response = await request.get('/api/v1/products/999999');
  expect(response.status()).toBe(404);
  const body = (await response.json()) as { error: { code: string; requestId: string } };
  expect(body.error.code).toBe('NOT_FOUND');
  expect(body.error.requestId).toBe(response.headers()['x-request-id']);
});

test('a page past the last one still reports how many products there are', async ({ request }) => {
  const response = await request.get('/api/v1/products?page=999');
  expect(response.status()).toBe(200);
  const page = (await response.json()) as { items: unknown[]; total: number };
  expect(page.items).toHaveLength(0);
  expect(page.total).toBeGreaterThan(0);
});

test('the branch list of the administrator asks for a token and answers the error of the contract', async ({
  request,
}) => {
  const response = await request.get('/api/v1/admin/branches');
  expect(response.status()).toBe(401);
  // Un 401 de la autorización responde antes del endpoint y no lleva la cabecera de versiones; que lo sirve .NET lo prueba el e2e de sucursales
  const body = (await response.json()) as { error: { code: string; requestId: string } };
  expect(body.error.code).toBe('UNAUTHENTICATED');
  expect(body.error.requestId).toBe(response.headers()['x-request-id']);

  const invalid = await request.get('/api/v1/admin/branches', {
    headers: { Authorization: 'Bearer not-a-token' },
  });
  expect(invalid.status()).toBe(401);
  expect(((await invalid.json()) as { error: { code: string } }).error.code).toBe('TOKEN_INVALID');
});

test('the writes on the branches of the administrator are still served by Express', async ({
  request,
}) => {
  const response = await request.post('/api/v1/admin/branches', { data: {} });
  expect(response.status()).toBe(401);
  expect(response.headers()['api-supported-versions']).toBeUndefined();
});

test('the catalogue reads of the administrator ask for a token and their writes stay in Express', async ({
  request,
}) => {
  for (const path of [
    '/api/v1/admin/categories',
    '/api/v1/admin/products',
    '/api/v1/admin/products/1',
  ]) {
    const response = await request.get(path);
    expect(response.status(), path).toBe(401);
    const body = (await response.json()) as { error: { code: string; requestId: string } };
    expect(body.error.code, path).toBe('UNAUTHENTICATED');
    expect(body.error.requestId, path).toBe(response.headers()['x-request-id']);
  }

  // Las escrituras no se tocan: un 401 de Express no lleva la cabecera de versiones de .NET
  for (const [method, path] of [
    ['POST', '/api/v1/admin/categories'],
    ['PUT', '/api/v1/admin/categories/1'],
    ['POST', '/api/v1/admin/products'],
    ['PUT', '/api/v1/admin/products/1'],
  ] as const) {
    const response = await request.fetch(path, { method, data: {} });
    expect(response.status(), `${method} ${path}`).toBe(401);
    expect(response.headers()['api-supported-versions'], `${method} ${path}`).toBeUndefined();
  }
});

test('the accounts and the audit log of the administrator ask for a token and the status change stays in Express', async ({
  request,
}) => {
  for (const path of ['/api/v1/admin/users', '/api/v1/admin/audit-log']) {
    const response = await request.get(path);
    expect(response.status(), path).toBe(401);
    const body = (await response.json()) as { error: { code: string; requestId: string } };
    expect(body.error.code, path).toBe('UNAUTHENTICATED');
    expect(body.error.requestId, path).toBe(response.headers()['x-request-id']);
  }

  // Cambiar el estado de una cuenta no se toca: un 401 de Express no lleva la cabecera de versiones de .NET
  const response = await request.patch('/api/v1/admin/users/1', { data: { isActive: false } });
  expect(response.status()).toBe(401);
  expect(response.headers()['api-supported-versions']).toBeUndefined();
});

test('the reports of the dashboard ask for a token and the export stays in Express', async ({
  request,
}) => {
  const reports = ['summary', 'sales', 'sales-by-category', 'top-products', 'abandoned-carts'];
  for (const report of reports) {
    const path = `/api/v1/admin/dashboard/${report}`;
    const response = await request.get(path);
    expect(response.status(), path).toBe(401);
    const body = (await response.json()) as { error: { code: string; requestId: string } };
    expect(body.error.code, path).toBe('UNAUTHENTICATED');
    expect(body.error.requestId, path).toBe(response.headers()['x-request-id']);
  }

  // La exportación comparte la caché de los reportes en Express: su 401 no lleva la cabecera de versiones de .NET
  const exported = await request.get('/api/v1/admin/dashboard/export?format=pdf');
  expect(exported.status()).toBe(401);
  expect(exported.headers()['api-supported-versions']).toBeUndefined();
});
