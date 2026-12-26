import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { parse } from 'yaml';
import { buildContainer } from '../../src/composition-root.js';
import { loadEnv } from '../../src/platform/config/env.js';

const here = dirname(fileURLToPath(import.meta.url));
const specPath = resolve(here, '../../../docs/api/openapi/openapi.yaml');

type Json = Record<string, unknown>;
const spec = parse(readFileSync(specPath, 'utf8')) as {
  paths: Record<string, Record<string, Json>>;
  components: Record<string, Record<string, unknown>>;
};

const METHODS = ['get', 'post', 'put', 'patch', 'delete'];

/** "METHOD /ruta/:param" de cada operación del contrato. */
const specOperations = (): string[] =>
  Object.entries(spec.paths).flatMap(([path, operations]) =>
    Object.keys(operations)
      .filter((method) => METHODS.includes(method))
      .map((method) => `${method.toUpperCase()} ${path.replace(/\{(\w+)\}/g, ':$1')}`),
  );

interface Layer {
  route?: { path: string; methods: Record<string, boolean> };
  handle?: { stack?: Layer[] };
}

/** Recorre el enrutador de Express 5 y devuelve "METHOD /ruta" de cada ruta registrada. */
function expressOperations(stack: Layer[]): string[] {
  const found: string[] = [];
  for (const layer of stack) {
    if (layer.route !== undefined) {
      for (const method of Object.keys(layer.route.methods)) {
        // Los módulos se montan en /api/v1; las sondas de salud, en la raíz
        const prefix = layer.route.path.startsWith('/health') ? '' : '/api/v1';
        found.push(`${method.toUpperCase()} ${prefix}${layer.route.path}`);
      }
    } else if (layer.handle?.stack !== undefined) {
      found.push(...expressOperations(layer.handle.stack));
    }
  }
  return found;
}

const env = loadEnv({
  NODE_ENV: 'test',
  DB_APP_USER: 'shopcart_app',
  DB_APP_PASSWORD: 'secret',
  JWT_ACCESS_SECRET: 'a-test-secret-of-sufficient-length',
});

/** Operaciones que ya sirve el backend .NET (nginx les da la ruta): el contrato las sigue describiendo, Express ya no las atiende. */
const servedByDotnet = [
  'POST /api/v1/orders/:id/payment/verify',
  'POST /api/v1/orders/:id/payment/checkout',
  'POST /api/v1/admin/payments/:id/approve',
  'POST /api/v1/admin/payments/:id/reject',
  'POST /api/v1/admin/payments/:id/confirm-cash',
  'PATCH /api/v1/admin/orders/:id/status',
  'POST /api/v1/admin/orders/:id/returns',
  'POST /api/v1/orders/:id/cancel',
  'GET /api/v1/checkout/payment-methods',
  'POST /api/v1/checkout/confirm',
  'POST /api/v1/checkout/start',
  'GET /api/v1/admin/orders',
  'GET /api/v1/admin/orders/:id',
  'GET /api/v1/orders',
  'GET /api/v1/orders/:id',
  'GET /api/v1/orders/track',
  'DELETE /api/v1/admin/branches/:id',
  'DELETE /api/v1/admin/categories/:id',
  'DELETE /api/v1/admin/coupons/:id',
  'DELETE /api/v1/admin/coupons/:id/permanent',
  'DELETE /api/v1/admin/payment-methods/:id',
  'DELETE /api/v1/admin/products/:id',
  'DELETE /api/v1/cart/coupon',
  'DELETE /api/v1/cart/items/:variantId',
  'GET /api/v1/addresses',
  'GET /api/v1/admin/audit-log',
  'GET /api/v1/admin/bank-accounts',
  'GET /api/v1/admin/orders/:id/payment',
  'GET /api/v1/admin/payments/cash',
  'GET /api/v1/admin/payments/deposits',
  'GET /api/v1/admin/payments/:id/proofs/:proofId',
  'GET /api/v1/orders/:id/payment/proofs/:proofId',
  'POST /api/v1/orders/:id/payment/attempts',
  'POST /api/v1/orders/:id/payment/proofs',
  'GET /api/v1/admin/refunds',
  'PATCH /api/v1/admin/refunds/:id',
  'GET /api/v1/bank-accounts',
  'GET /api/v1/orders/:id/payment',
  'GET /api/v1/admin/branches',
  'GET /api/v1/admin/categories',
  'GET /api/v1/admin/coupons',
  'GET /api/v1/admin/dashboard/abandoned-carts',
  'GET /api/v1/admin/dashboard/sales',
  'GET /api/v1/admin/dashboard/sales-by-category',
  'GET /api/v1/admin/dashboard/summary',
  'GET /api/v1/admin/dashboard/top-products',
  'GET /api/v1/admin/inventory/ledger',
  'GET /api/v1/admin/payment-methods',
  'GET /api/v1/admin/products',
  'GET /api/v1/admin/products/:id',
  'GET /api/v1/admin/users',
  'GET /api/v1/auth/me',
  'GET /api/v1/branches',
  'GET /api/v1/cart',
  'GET /api/v1/categories',
  'GET /api/v1/products',
  'GET /api/v1/products/:id',
  'PATCH /api/v1/admin/users/:id',
  'PATCH /api/v1/admin/variants/:id/price',
  'POST /api/v1/addresses',
  'POST /api/v1/admin/bank-accounts',
  'POST /api/v1/admin/branches',
  'POST /api/v1/admin/categories',
  'POST /api/v1/admin/coupons',
  'POST /api/v1/admin/coupons/:id/reactivate',
  'POST /api/v1/admin/inventory/adjustments',
  'POST /api/v1/admin/inventory/entries',
  'POST /api/v1/admin/payment-methods',
  'POST /api/v1/admin/products',
  'POST /api/v1/admin/variants',
  'POST /api/v1/auth/guest',
  'POST /api/v1/cart/coupon',
  'POST /api/v1/cart/merge',
  'POST /api/v1/auth/login',
  'POST /api/v1/auth/logout',
  'POST /api/v1/auth/refresh',
  'POST /api/v1/auth/register',
  'POST /api/v1/platform/csp-reports',
  'POST /api/v1/auth/second-factor/enrolment',
  'POST /api/v1/auth/second-factor/enrolment/confirm',
  'POST /api/v1/auth/second-factor/verify',
  'PUT /api/v1/addresses/:id',
  'PUT /api/v1/auth/guest/contact',
  'PUT /api/v1/cart/items/:variantId',
  'PUT /api/v1/admin/bank-accounts/:id',
  'PUT /api/v1/admin/coupons/:id',
  'PUT /api/v1/admin/branches/:id',
  'PUT /api/v1/admin/categories/:id',
  'PUT /api/v1/admin/payment-methods/:id',
  'PUT /api/v1/admin/products/:id',
  'PUT /api/v1/admin/variants/:id',
];

describe('OpenAPI contract', () => {
  it('describes exactly the operations the application serves', () => {
    const container = buildContainer(env);
    const router = (container.app as unknown as { router: { stack: Layer[] } }).router;
    const served = [...new Set(expressOperations(router.stack))].sort();
    const documented = specOperations().sort();

    expect(served.filter((operation) => !documented.includes(operation))).toEqual([]);
    expect(
      documented.filter(
        (operation) => !served.includes(operation) && !servedByDotnet.includes(operation),
      ),
    ).toEqual([]);
    // Lo migrado debe seguir en el contrato y ya no en Express
    expect(servedByDotnet.filter((operation) => !documented.includes(operation))).toEqual([]);
    expect(servedByDotnet.filter((operation) => served.includes(operation))).toEqual([]);
  });

  it('uses a unique operationId for every operation', () => {
    const ids = Object.values(spec.paths).flatMap((operations) =>
      Object.entries(operations)
        .filter(([method]) => METHODS.includes(method))
        .map(([, operation]) => operation['operationId'] as string),
    );
    expect(ids.every((id) => typeof id === 'string' && id !== '')).toBe(true);
    expect(new Set(ids).size).toBe(ids.length);
  });

  it('resolves every $ref to something defined in the components', () => {
    const missing: string[] = [];
    const walk = (node: unknown): void => {
      if (Array.isArray(node)) node.forEach(walk);
      else if (typeof node === 'object' && node !== null) {
        for (const [key, value] of Object.entries(node)) {
          if (key === '$ref' && typeof value === 'string') {
            const [, section, name] = /^#\/components\/(\w+)\/(\w+)$/.exec(value) ?? [];
            if (
              section === undefined ||
              name === undefined ||
              spec.components[section]?.[name] === undefined
            ) {
              missing.push(value);
            }
          } else walk(value);
        }
      }
    };
    walk(spec.paths);
    walk(spec.components);
    expect(missing).toEqual([]);
  });

  it('requires an Idempotency-Key on every mutating call except sign-in, renewal, the cart merge and the guest session calls', () => {
    const exempt = new Set([
      'POST /api/v1/auth/register',
      'POST /api/v1/auth/login',
      'POST /api/v1/auth/refresh',
      'POST /api/v1/auth/logout',
      'POST /api/v1/cart/merge',
      // Devuelven un token: repetirlos desde un almacén de respuestas lo dejaría guardado en claro
      'POST /api/v1/auth/guest',
      // Un informe del navegador: no lleva credenciales ni cabeceras propias y no cambia ningún dato
      'POST /api/v1/platform/csp-reports',
      // Los pasos del segundo factor devuelven la sesión o el secreto: tampoco se guardan para repetirlos
      'POST /api/v1/auth/second-factor/verify',
      'POST /api/v1/auth/second-factor/enrolment',
      'POST /api/v1/auth/second-factor/enrolment/confirm',
    ]);
    const lacking: string[] = [];
    for (const [path, operations] of Object.entries(spec.paths)) {
      for (const method of ['post', 'patch']) {
        const operation = operations[method];
        if (operation === undefined || exempt.has(`${method.toUpperCase()} ${path}`)) continue;
        const parameters = (operation['parameters'] ?? []) as Json[];
        if (
          !parameters.some(
            (parameter) => parameter['$ref'] === '#/components/parameters/IdempotencyKey',
          )
        ) {
          lacking.push(`${method.toUpperCase()} ${path}`);
        }
      }
    }
    expect(lacking).toEqual([]);
  });

  it('never declares an amount as a JSON number', () => {
    const offenders: string[] = [];
    for (const [name, schema] of Object.entries(spec.components['schemas'] ?? {})) {
      const properties = ((schema as Json)['properties'] ?? {}) as Record<string, Json>;
      for (const [property, definition] of Object.entries(properties)) {
        const looksLikeMoney =
          /(amount|price|total|subtotal|discount|vat|taxableBase|shipping|value)$/i.test(property);
        if (looksLikeMoney && definition['type'] === 'number')
          offenders.push(`${name}.${property}`);
      }
    }
    expect(offenders).toEqual([]);
  });
});
