import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';

// La web se sirve desde nginx en local y desde Vercel en el despliegue: la misma política en los dos (ADR-0048)
const read = (path: string): string =>
  readFileSync(new URL(`../../../${path}`, import.meta.url), 'utf8');

interface Header {
  key: string;
  value: string;
}

const vercel = JSON.parse(read('vercel.json')) as {
  routes: { src: string; transforms: { target: { key: string } }[] }[];
  headers: { source: string; headers: Header[] }[];
};
const nginx = read('docker/nginx/nginx.conf');

const sent = new Map(
  vercel.headers
    .find((rule) => rule.source === '/(.*)')
    ?.headers.map(({ key, value }) => [key, value]),
);

describe('vercel.json', () => {
  it('sends the content security policy of the nginx edge', () => {
    const policy = /map "" \$csp_policy \{\s+default "([^"]+)";/.exec(nginx)?.[1];

    expect(policy).toBeDefined();
    expect(sent.get('Content-Security-Policy')).toBe(policy);
  });

  it.each(['X-Content-Type-Options', 'X-Frame-Options', 'Referrer-Policy', 'Permissions-Policy'])(
    'sends %s as the nginx edge does',
    (name) => {
      expect(nginx).toContain(`add_header ${name} "${sent.get(name) ?? ''}" always;`);
    },
  );

  it('adds the secret that the API asks for to what it forwards', () => {
    expect(vercel.routes[0]?.transforms[0]?.target.key).toBe('x-edge-secret');
  });

  it('forwards to the API every path that nginx sends to it', () => {
    const forwarded = new RegExp(`^${vercel.routes[0]?.src ?? ''}$`);

    for (const path of ['/api/v1/products', '/webhooks/recurrente', '/health/ready']) {
      expect(forwarded.test(path), path).toBe(true);
    }
    expect(forwarded.test('/admin/products')).toBe(false);
  });
});
