import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';

const conf = readFileSync(resolve(import.meta.dirname, '../../../docker/nginx/nginx.conf'), 'utf8');

/** Cada bloque `location ... { ... }` con su cabecera; no hay llaves anidadas dentro de una ubicación. */
const locations = [...conf.matchAll(/^\s*location\s+([^{]+?)\s*\{([^}]*)\}/gm)].map((match) => ({
  selector: match[1] ?? '',
  body: match[2] ?? '',
}));

describe('docker/nginx/nginx.conf', () => {
  it('finds the locations it is meant to check', () => {
    expect(locations.length).toBeGreaterThan(8);
  });

  // En nginx, una sola proxy_set_header dentro de una ubicación anula todas las del nivel superior: la ruta pierde Host,
  // X-Forwarded-For y la conexión persistente sin que nada falle. Así llegó .NET al principio, sin la IP real del cliente.
  it.each(locations.map((location) => [location.selector, location.body]))(
    'does not redefine proxy headers inside %s',
    (_selector, body) => {
      expect(body).not.toMatch(/proxy_set_header/);
    },
  );

  it('sets the headers of the proxy once, at server level, including the request id', () => {
    for (const header of [
      'Host',
      'X-Real-IP',
      'X-Forwarded-For',
      'X-Forwarded-Proto',
      'X-Request-Id',
    ]) {
      expect(conf.match(new RegExp(`proxy_set_header ${header} `, 'g'))).toHaveLength(1);
    }
  });

  // La política fina (120 por minuto por IP, con RateLimit-* y Retry-After exacto) la aplica .NET; el borde solo pone el tope grueso.
  // Una zona más estricta aquí cortaría antes que la aplicación y respondería sin esas cabeceras.
  it('leaves the public catalogue the coarse general cap and sends it to .NET', () => {
    const catalogue = locations.filter(({ selector }) =>
      /\/api\/v1\/(categories|products)/.test(selector),
    );
    expect(catalogue).toHaveLength(3);
    for (const { body } of catalogue) {
      expect(body).toMatch(/limit_req zone=general /);
      expect(body).toMatch(/proxy_pass http:\/\/dotnet_upstream;/);
    }
    expect(conf).not.toMatch(/zone=catalogue/);
  });

  // La autenticación tiene su propia zona: el borde corta antes que cualquier otro tope, sea cual sea el backend que responda
  it('gives the sign-in and guest routes served by .NET the strict authentication zone', () => {
    const signIn = locations.find(({ selector }) =>
      selector.includes('auth/(?:login|refresh|logout|me|guest|guest/contact|'),
    );
    expect(signIn?.body).toMatch(/limit_req zone=auth burst=5 nodelay;/);
    expect(signIn?.body).toMatch(/proxy_pass http:\/\/dotnet_upstream;/);
    // Los tres pasos del segundo factor comparten esa zona: son otra forma de probar credenciales
    expect(signIn?.selector).toContain('second-factor/verify');
    expect(signIn?.selector).toContain('second-factor/enrolment/confirm');
    // Ya no queda ninguna ruta de autenticación en Express: lo que no sea de .NET no tiene una zona propia
    expect(locations.find(({ selector }) => selector === '/api/v1/auth/')).toBeUndefined();
  });

  // Una ubicación con otra ráfaga haría que la suite e2e (una sola IP, unas 250 llamadas en menos de 40 s) volviera a recibir 429 según la velocidad del ejecutor
  it('uses the same burst in every location of the general zone', () => {
    const general = locations.filter(({ body }) => /limit_req zone=general /.test(body));
    expect(general.length).toBeGreaterThan(5);
    for (const { body } of general) {
      expect(body).toMatch(/limit_req zone=general burst=200 nodelay;/);
    }
    expect(conf).toMatch(/limit_req_zone \$binary_remote_addr zone=general:\w+ rate=300r\/m;/);
  });

  // El método decide el backend: si una de estas rutas fuera de .NET para todos los métodos, sus altas, ediciones y bajas dejarían de funcionar
  it.each([
    '= /api/v1/admin/audit-log',
    '~ ^/api/v1/admin/dashboard/(?:summary|sales|sales-by-category|top-products|abandoned-carts)$',
  ])('sends only the reads of %s to .NET and keeps the writes in Express', (selector) => {
    const location = locations.find((candidate) => candidate.selector === selector);
    expect(location?.body).toMatch(/proxy_pass http:\/\/\$admin_reads_upstream;/);
    const map = /map \$request_method \$admin_reads_upstream \{([^}]*)\}/.exec(conf)?.[1] ?? '';
    expect(map).toMatch(/default backend_upstream;/);
    expect(map).toMatch(/GET dotnet_upstream;/);
    expect(map.match(/dotnet_upstream/g)).toHaveLength(1);
  });

  // Lo que ya migró entero: un método que volviera a Express respondería 404, porque allí esas rutas ya no existen
  it.each([
    '= /api/v1/addresses',
    '~ ^/api/v1/addresses/[^/]+$',
    '= /api/v1/admin/bank-accounts',
    '~ ^/api/v1/admin/bank-accounts/[^/]+$',
    '= /api/v1/admin/branches',
    '~ ^/api/v1/admin/branches/[^/]+$',
    '= /api/v1/auth/register',
    '= /api/v1/admin/categories',
    '~ ^/api/v1/admin/categories/[^/]+$',
    '= /api/v1/admin/products',
    '~ ^/api/v1/admin/products/[^/]+$',
    '= /api/v1/admin/variants',
    '~ ^/api/v1/admin/variants/[^/]+(?:/price)?$',
    '= /api/v1/admin/payment-methods',
    '~ ^/api/v1/admin/payment-methods/[^/]+$',
  ])('sends every method of %s to .NET', (selector) => {
    const location = locations.find((candidate) => candidate.selector === selector);
    expect(location?.body).toMatch(/proxy_pass http:\/\/dotnet_upstream;/);
  });

  // La exportación comparte la caché de los reportes en Express: no entra en la ruta de los reportes que se leen en .NET
  it('keeps the export of the dashboard reports in Express', () => {
    const reads = locations.find((candidate) => candidate.selector.includes('/admin/dashboard/'));
    const pattern = new RegExp(reads?.selector.replace(/^~ /, '') ?? '');
    expect(pattern.test('/api/v1/admin/dashboard/export')).toBe(false);
    for (const report of [
      'summary',
      'sales',
      'sales-by-category',
      'top-products',
      'abandoned-carts',
    ]) {
      expect(pattern.test(`/api/v1/admin/dashboard/${report}`)).toBe(true);
    }
    expect(pattern.test('/api/v1/admin/dashboard/summary/extra')).toBe(false);
  });

  it('answers the rate limit of the edge with the error of the contract', () => {
    expect(conf).toMatch(/error_page 429 = @rate_limited;/);
    expect(conf).toMatch(/"code":"RATE_LIMITED"/);
  });
});
