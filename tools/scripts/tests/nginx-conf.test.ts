// cspell:ignore crit realip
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

  // La política se aplica (ADR-0041). Se escribe una sola vez y el nombre de la cabecera sale de un archivo que compose elige con
  // CSP_MODE: estas pruebas impiden que deje de aplicarse sin querer y que la política pierda sus directivas clave.
  it('applies the content policy by default, with a report-only switch that uses the same policy', () => {
    const headerFile = (mode: string): string =>
      readFileSync(resolve(import.meta.dirname, `../../../docker/nginx/csp-${mode}.conf`), 'utf8')
        .split('\n')
        .filter((line) => line.startsWith('add_header'))
        .join('\n');
    expect(headerFile('enforce').trim()).toBe(
      'add_header Content-Security-Policy $csp_policy always;',
    );
    expect(headerFile('report-only').trim()).toBe(
      'add_header Content-Security-Policy-Report-Only $csp_policy always;',
    );
    expect(conf).toMatch(/include \/etc\/nginx\/csp-header\.conf;/);
    const compose = readFileSync(
      resolve(import.meta.dirname, '../../../docker-compose.yml'),
      'utf8',
    );
    expect(compose).toContain(
      './docker/nginx/csp-${CSP_MODE:-enforce}.conf:/etc/nginx/csp-header.conf:ro',
    );
  });

  it('keeps the key directives of the content policy and a report destination', () => {
    const policy = /map "" \$csp_policy \{\s*default "([^"]+)";/.exec(conf)?.[1] ?? '';
    for (const directive of [
      "default-src 'self'",
      "script-src 'self'",
      "object-src 'none'",
      "base-uri 'self'",
      "form-action 'self'",
      "frame-ancestors 'none'",
      'report-uri /api/v1/platform/csp-reports',
      'report-to csp',
    ]) {
      expect(policy).toContain(directive);
    }
    // Un script en línea o con eval lo anularía todo: no se permite en ninguna directiva
    expect(policy).not.toMatch(/unsafe-inline|unsafe-eval|script-src[^;]*\*/);
    expect(conf).toMatch(
      /add_header Reporting-Endpoints 'csp="\/api\/v1\/platform\/csp-reports"' always;/,
    );
    expect(conf).toMatch(/add_header Permissions-Policy "[^"]*camera=\(\)[^"]*" always;/);
  });

  it('sends the policy reports to .NET with their own small cap and body size', () => {
    const reports = locations.find(({ selector }) => selector === '= /api/v1/platform/csp-reports');
    expect(reports?.body).toMatch(/limit_req zone=reports burst=10 nodelay;/);
    expect(reports?.body).toMatch(/client_max_body_size 16k;/);
    expect(reports?.body).toMatch(/proxy_pass http:\/\/dotnet_upstream;/);
    expect(conf).toMatch(/limit_req_zone \$binary_remote_addr zone=reports:\w+ rate=60r\/m;/);
  });

  // Un add_header dentro de una ubicación anula los del servidor: solo la respuesta JSON del 429 puede quedarse sin la política
  it('does not let a location drop the security headers of the server, except the rate-limit answer', () => {
    const withOwn = locations
      .filter(({ body }) => /add_header/.test(body))
      .map(({ selector }) => selector);
    expect(withOwn).toEqual(['@rate_limited']);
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

  // Lo que ya migró entero: un método que volviera a Express respondería 404, porque allí esas rutas ya no existen
  it.each([
    '= /api/v1/addresses',
    '= /api/v1/admin/audit-log',
    '~ ^/api/v1/admin/dashboard/(?:summary|sales|sales-by-category|top-products|abandoned-carts)$',
    '~ ^/api/v1/addresses/[^/]+$',
    '= /api/v1/bank-accounts',
    '~ ^/api/v1/(?:admin/)?orders/[^/]+/payment$',
    '~ ^/api/v1/admin/payments/(?:deposits|cash)$',
    '~ ^/api/v1/admin/payments/[^/]+/(?:approve|reject|confirm-cash)$',
    '~ ^/api/v1/admin/refunds(?:/[^/]+)?$',
    '= /api/v1/admin/bank-accounts',
    '~ ^/api/v1/admin/bank-accounts/[^/]+$',
    '= /api/v1/admin/branches',
    '~ ^/api/v1/admin/branches/[^/]+$',
    '= /api/v1/auth/register',
    '= /api/v1/admin/categories',
    '~ ^/api/v1/admin/categories/[^/]+$',
    '~ ^/api/v1/cart(?:/(?:coupon|merge|items/[^/]+))?$',
    '= /api/v1/admin/coupons',
    '~ ^/api/v1/admin/coupons/[^/]+(?:/reactivate|/permanent)?$',
    '~ ^/api/v1/admin/inventory/(?:ledger|entries|adjustments)$',
    '= /api/v1/admin/products',
    '~ ^/api/v1/admin/products/[^/]+$',
    '= /api/v1/admin/variants',
    '~ ^/api/v1/admin/variants/[^/]+(?:/price)?$',
    '= /api/v1/admin/payment-methods',
    '= /api/v1/checkout/payment-methods',
    '= /api/v1/checkout/start',
    '= /api/v1/checkout/confirm',
    '~ ^/api/v1/admin/payment-methods/[^/]+$',
    '~ ^/api/v1/(?:(?:admin/)?orders(?:/[^/]+)?|orders/[^/]+/cancel|admin/orders/[^/]+/(?:status|returns))$',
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

  it('sends every payment route to .NET', () => {
    const dotnet = locations.filter(({ body }) =>
      /proxy_pass http:\/\/dotnet_upstream;/.test(body),
    );
    const caught = (path: string) =>
      dotnet.some(({ selector }) =>
        selector.startsWith('~ ')
          ? new RegExp(selector.slice(2)).test(path)
          : selector === `= ${path}`,
      );
    for (const path of [
      'admin/refunds',
      'admin/refunds/3',
      'orders/5/payment',
      'orders/5/payment/attempts',
      'orders/5/payment/checkout',
      'orders/5/payment/verify',
      'orders/5/payment/proofs',
      'orders/5/payment/proofs/7',
      'admin/orders/5/payment',
      'admin/payments/9/proofs/7',
      'admin/payments/cash',
      'admin/payments/9/approve',
      'admin/payments/9/confirm-cash',
      'admin/payments/9/reject',
    ]) {
      expect(caught(`/api/v1/${path}`)).toBe(true);
    }
  });

  // La expresión de los pedidos no alcanza los pagos, que tienen su propia ubicación
  it('sends the order routes to .NET with an expression that leaves the payments out', () => {
    const orders = locations.find((candidate) => candidate.selector.includes('?orders(?:'));
    const pattern = new RegExp(orders?.selector.replace(/^~ /, '') ?? '');
    for (const path of [
      'orders',
      'orders/track',
      'orders/5',
      'orders/5/cancel',
      'admin/orders',
      'admin/orders/5',
      'admin/orders/5/status',
      'admin/orders/5/returns',
    ]) {
      expect(pattern.test(`/api/v1/${path}`)).toBe(true);
    }
    for (const path of ['orders/5/payment', 'orders/5/payment/proofs', 'admin/orders/5/payment']) {
      expect(pattern.test(`/api/v1/${path}`)).toBe(false);
    }
  });

  // Detrás de un terminador TLS sin esto toda la tienda comparte una dirección y un tope; con confianza de más, el cliente inventa la suya
  it('trusts nobody in front unless compose is given a file that names the terminator', () => {
    const file = (name: string): string =>
      readFileSync(resolve(import.meta.dirname, `../../../docker/nginx/${name}.conf`), 'utf8')
        .split('\n')
        .filter((line) => line.trim() !== '' && !line.startsWith('#'))
        .join('\n');
    expect(file('trusted-proxy-none').trim()).toBe(
      'geo $realip_remote_addr $behind_proxy { default 0; }',
    );
    const example = file('trusted-proxy.example');
    const trusted = /set_real_ip_from (\S+);/.exec(example)?.[1] ?? '';
    expect(example).toContain(`default 0; ${trusted} 1; }`);
    expect(conf).toMatch(/include \/etc\/nginx\/trusted-proxy\.conf;/);
    expect(conf).not.toMatch(/set_real_ip_from/);
    expect(conf).toMatch(/proxy_set_header X-Forwarded-Proto \$client_proto;/);
    const compose = readFileSync(
      resolve(import.meta.dirname, '../../../docker-compose.yml'),
      'utf8',
    );
    expect(compose).toContain(
      '${TRUSTED_PROXY_CONF:-./docker/nginx/trusted-proxy-none.conf}:/etc/nginx/trusted-proxy.conf:ro',
    );
  });

  it('answers the rate limit of the edge with the error of the contract', () => {
    expect(conf).toMatch(/error_page 429 = @rate_limited;/);
    expect(conf).toMatch(/"code":"RATE_LIMITED"/);
  });
});

// El rastreo de un pedido y las búsquedas del panel llevan correos en la cadena de consulta: ningún registro puede copiarla
describe.each(['docker/nginx/nginx.conf', 'frontend/nginx.conf'])(
  'what %s writes to its logs',
  (path) => {
    const server = readFileSync(resolve(import.meta.dirname, '../../..', path), 'utf8');
    const format = /log_format without_query([^;]*);/.exec(server)?.[1] ?? '';

    it('writes the access log in the format without query strings, and only in it', () => {
      const logs = [...server.matchAll(/^\s*access_log\s+([^;]+);/gm)].map((match) => match[1]);
      expect(logs.filter((log) => log !== 'off')).toEqual([
        '/var/log/nginx/access.log without_query',
      ]);
    });

    it('logs neither the request line, the address nor the referrer as they arrived', () => {
      expect(format).toContain('$logged_path');
      expect(format).not.toMatch(/\$(request|request_uri|args|query_string|http_referer)\b/);
    });

    // El registro de errores cita la petición entera y el referente, y su formato no se puede cambiar
    it('keeps only critical failures in the error log', () => {
      const logs = [...server.matchAll(/^\s*error_log\s+([^;]+);/gm)].map((match) => match[1]);
      expect(logs).toEqual(['/var/log/nginx/error.log crit']);
    });
  },
);
