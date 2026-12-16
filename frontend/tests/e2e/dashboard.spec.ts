// cspell:disable
import { readFileSync } from 'node:fs';
import { expect, test } from './fixtures';

// El administrador usa la pestaña de personal que comparte toda la ejecución (fixtures.ts): no inicia sesión aquí. Navega con el
// menú, sin recargar, para no renovar la sesión.
test('the administrator opens the dashboard from the menu, reads the reports and picks a period', async ({
  staff: page,
}) => {
  // Los cuatro reportes de la pantalla los sirve el backend en .NET: se espera a sus respuestas y se comprueba quién las dio
  const reports = ['summary', 'sales', 'sales-by-category', 'top-products'].map((report) =>
    page.waitForResponse(
      (response) => new URL(response.url()).pathname === `/api/v1/admin/dashboard/${report}`,
    ),
  );
  await page.getByRole('banner').getByRole('link', { name: 'Panel', exact: true }).click();
  await expect(page.getByRole('heading', { level: 1, name: /^Hola / })).toBeVisible();
  for (const response of await Promise.all(reports)) {
    expect(response.status(), response.url()).toBe(200);
    expect(response.headers()['api-supported-versions'], response.url()).toBe('1.0');
  }

  // El personal no compra: sin tienda, sin carrito y sin el aviso de los pasteles por encargo
  const header = page.getByRole('banner');
  await expect(header.getByRole('link', { name: 'Catálogo', exact: true })).toHaveCount(0);
  await expect(header.getByRole('link', { name: /Carrito/ })).toHaveCount(0);
  await expect(page.getByText(/Pasteles por encargo: cada producto indica/)).toHaveCount(0);

  // Cada reporte resuelve su estado: con datos o vacío, pero siempre a la vista
  for (const name of [
    'Resumen del período',
    'Ventas por período',
    'Ventas por categoría',
    'Los 10 productos más vendidos',
  ]) {
    await expect(page.getByRole('region', { name })).toBeVisible();
  }

  // El período se elige con un clic y queda en la dirección
  const preset = page.getByRole('button', { name: 'Últimos 7 días' });
  await preset.click();
  await expect(page).toHaveURL(/from=\d{4}-\d{2}-\d{2}/);
  await expect(preset).toHaveAttribute('aria-pressed', 'true');

  // Agrupar por mes cambia lo que se pide al servidor y se ve en la dirección
  await page.getByLabel('Agrupar por').selectOption('month');
  await expect(page).toHaveURL(/granularity=month/);
  await expect(page.getByRole('region', { name: 'Ventas por período' })).toBeVisible();

  // El reporte del período se descarga como Excel y como PDF: archivos de verdad, con su nombre y su contenido
  for (const [button, extension, magic] of [
    ['Exportar a Excel', 'xlsx', 'PK'],
    ['Exportar a PDF', 'pdf', '%PDF'],
  ] as const) {
    const [download] = await Promise.all([
      page.waitForEvent('download'),
      page.getByRole('button', { name: button }).click(),
    ]);
    const name = download.suggestedFilename();
    expect(name.startsWith('reporte-ventas-')).toBe(true);
    expect(name.endsWith(`.${extension}`)).toBe(true);
    const bytes = readFileSync(await download.path());
    expect(bytes.subarray(0, magic.length).toString()).toBe(magic);
  }

  // Un período al revés se explica sin preguntar al servidor
  await page.getByLabel('Desde').fill('2030-06-10');
  await page.getByLabel('Hasta').fill('2030-06-01');
  await expect(
    page.getByText('La fecha «Desde» no puede ser posterior a «Hasta».').first(),
  ).toBeVisible();
  await expect(page.getByRole('region', { name: 'Ventas por período' })).toHaveCount(0);

  // Restablecer vuelve a los últimos 30 días del servidor
  await page.getByRole('button', { name: 'Restablecer' }).click();
  await expect(page).not.toHaveURL(/from=/);
  await expect(page.getByRole('region', { name: 'Resumen del período' })).toBeVisible();
});
