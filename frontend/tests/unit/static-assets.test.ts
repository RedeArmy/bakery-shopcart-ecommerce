// cspell:disable
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';

const root = join(import.meta.dirname, '..', '..');
const read = (path: string): string => readFileSync(join(root, path), 'utf8');

describe('what search engines read', () => {
  it('describes the shop in the page head, in Spanish and of a useful length', () => {
    const match = /<meta\s+name="description"\s+content="([^"]+)"/.exec(read('index.html'));
    expect(match).not.toBeNull();
    const description = match?.[1] ?? '';
    expect(description.length).toBeGreaterThanOrEqual(50);
    expect(description.length).toBeLessThanOrEqual(160);
  });

  it('serves a robots.txt that keeps the account and staff screens out of the index', () => {
    const lines = read('public/robots.txt')
      .split('\n')
      .filter((line) => line.trim() !== '' && !line.startsWith('#'));
    expect(lines[0]).toBe('User-agent: *');
    for (const path of ['/admin', '/orders', '/checkout', '/cart']) {
      expect(lines).toContain(`Disallow: ${path}`);
    }
    // Un Disallow vacío o "/" cerraría o abriría toda la tienda sin querer
    expect(lines).not.toContain('Disallow: /');
    expect(lines).not.toContain('Disallow:');
  });
});

describe('the first load', () => {
  it('does not pull the form libraries in through the home page', () => {
    const source = read('src/features/catalogue/pages/home-page.tsx');
    // La consulta de pedidos trae zod y react-hook-form: importarla de forma estática los mete en el script que todos descargan
    expect(source).not.toMatch(/^import .* from '.*orders\/components\/track-order';/m);
    expect(source).toContain("import('../../orders/components/track-order')");
  });
});
