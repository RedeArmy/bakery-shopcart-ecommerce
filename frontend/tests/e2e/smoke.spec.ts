import { expect, test } from '@playwright/test';

test('the shop answers through the edge and shows its name', async ({ page }) => {
  await page.goto('/');
  await expect(page).toHaveTitle('Pastelería');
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
