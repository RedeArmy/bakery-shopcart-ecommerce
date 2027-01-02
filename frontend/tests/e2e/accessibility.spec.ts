import AxeBuilder from '@axe-core/playwright';
import { expect, test } from './fixtures';

// Las pantallas públicas no deben tener problemas graves de accesibilidad según axe (TD-50). Revisa lo que una máquina puede ver:
// no sustituye probar con un lector de pantalla
const PAGES = [
  '/',
  '/catalogue',
  '/catalogue/1',
  '/cart',
  '/orders',
  '/login',
  '/register',
  '/legal/terms',
];

for (const path of PAGES) {
  test(`${path} has no serious accessibility problem`, async ({ page }) => {
    // Sin animaciones, axe no mide un contraste a mitad de una transición
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.goto(path);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await expect(page.getByRole('status')).toHaveCount(0);

    const { violations } = await new AxeBuilder({ page })
      .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
      .analyze(); // spelling-ignore: es el nombre del método de axe

    expect(
      violations
        .filter((violation) => violation.impact === 'serious' || violation.impact === 'critical')
        .map((violation) => ({
          rule: violation.id,
          where: violation.nodes.map((node) => node.target.join(' ')),
        })),
    ).toEqual([]);
  });
}

test('the search engines get a title per page, the product data and the sitemap', async ({
  page,
  request,
}) => {
  await page.goto('/catalogue/1');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  await expect(page).toHaveTitle(/ \| Luca's Bakery$/);
  const data = await page.locator('script[type="application/ld+json"]').textContent();
  expect(JSON.parse(data ?? '{}')).toMatchObject({ '@type': 'Product' });

  const sitemap = await request.get('/sitemap.xml');
  expect(sitemap.headers()['content-type']).toContain('application/xml');
  expect(await sitemap.text()).toContain('/catalogue/1</loc>');
});
