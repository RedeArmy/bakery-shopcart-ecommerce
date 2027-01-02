// Lo que el contrato debe cumplir por sí mismo. Que describa exactamente las rutas que se sirven lo comprueba la suite de .NET
// (ContractRoutesTests), que es quien las conoce.
import { readFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { describe, expect, it } from 'vitest';
import { parse } from 'yaml';

const here = dirname(fileURLToPath(import.meta.url));
const specPath = resolve(here, '../../../docs/api/openapi/openapi.yaml');

type Json = Record<string, unknown>;
const spec = parse(readFileSync(specPath, 'utf8')) as {
  paths: Record<string, Record<string, Json>>;
  components: Record<string, Record<string, unknown>>;
};

const METHODS = ['get', 'post', 'put', 'patch', 'delete'];

describe('OpenAPI contract', () => {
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
      // Los de la cuenta: repetirlos no hace daño (el enlace se gasta y los correos se limitan)
      'POST /api/v1/auth/password/forgot',
      'POST /api/v1/auth/password/reset',
      'POST /api/v1/auth/password/change',
      'POST /api/v1/auth/email/verify',
      'POST /api/v1/auth/email/verification',
      // Borrar la cuenta cierra la sesión: un segundo intento recibe 401 y no repite nada
      'POST /api/v1/account/erasure',
      'POST /api/v1/cart/merge',
      // Devuelven un token: repetirlos desde un almacén de respuestas lo dejaría guardado en claro
      'POST /api/v1/auth/guest',
      // Un informe del navegador: no lleva credenciales ni cabeceras propias y no cambia ningún dato
      'POST /api/v1/platform/csp-reports',
      'POST /api/v1/platform/client-errors',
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
