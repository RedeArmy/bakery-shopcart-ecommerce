// cspell:disable
import { expect, test } from './fixtures';

// jsdom no calcula el diseño: que la cabecera quepa en un teléfono solo se comprueba en un navegador.
for (const width of [360, 375]) {
  test(`the signed-out header fits a ${width} px phone and keeps sign in and register in the menu`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 812 });
    await page.goto('/');

    const header = page.getByRole('banner');
    await expect(header.getByRole('link', { name: /carrito/i })).toBeVisible();
    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
    );
    expect(overflow).toBe(0);

    await header.getByRole('button', { name: 'Menú' }).click();
    await expect(header.getByRole('link', { name: 'Crear cuenta' })).toBeVisible();
    await header.getByRole('link', { name: 'Iniciar sesión' }).click();
    await expect(page).toHaveURL(/\/login$/);
  });
}

// La sesión se simula interceptando la API: así no gasta el límite de /auth ni necesita una cuenta.
for (const width of [360, 375]) {
  test(`the signed-in header fits a ${width} px phone and keeps sign out in the menu`, async ({
    page,
  }) => {
    await page.setViewportSize({ width, height: 812 });
    const user = {
      id: 1,
      email: 'cliente@shopcart.test',
      fullName: 'Cliente E2E',
      role: 'Customer',
      isGuest: false,
    };
    await page.route('**/api/v1/auth/refresh', (route) =>
      route.fulfill({ json: { accessToken: 'prueba', expiresIn: 900, user } }),
    );
    await page.addInitScript(() => {
      localStorage.setItem('shopcart.session', '1');
    });
    await page.goto('/');

    const header = page.getByRole('banner');
    await header.getByRole('button', { name: 'Menú' }).click();
    await expect(header.getByRole('button', { name: 'Cerrar sesión' })).toBeVisible();
    await expect(header.getByRole('button', { name: 'Cerrar sesión' })).toHaveCount(1);
    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
    );
    expect(overflow).toBe(0);
  });
}
