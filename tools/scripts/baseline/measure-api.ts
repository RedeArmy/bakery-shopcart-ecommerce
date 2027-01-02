// Mide la latencia de los flujos clave de la API por HTTP, para comparar el backend de Express con el de .NET con el mismo script:
//   npx tsx tools/scripts/baseline/measure-api.ts --base-url http://127.0.0.1:3000 --label express
// Variables: SEED_ADMIN_PASSWORD (cuenta admin@shopcart.test de los datos de demostración). Opciones: --iterations (200),
// --warmup (20), --concurrency (1, solo para las lecturas) y --out (archivo JSON con las muestras resumidas).
import { randomUUID } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { arch, cpus, platform, totalmem } from 'node:os';
import { parseArgs } from 'node:util';
import { parseTarget, safeOutputPath } from '../lib/measurement-target.js';
import { formatMilliseconds, summarise, type LatencySummary } from '../lib/latency-stats.js';

type Json = Record<string, unknown>;

interface Flow {
  name: string;
  /** Lo que la iteración necesita y no se mide (por ejemplo, la reserva que el pedido consume). */
  before?: () => Promise<void>;
  /** Lo que deja la iteración en orden después de medirla (la reserva sin confirmar bloquearía la siguiente). */
  after?: () => Promise<void>;
  /** Una iteración medida: devuelve el estado HTTP. Las que escriben no se paralelizan. */
  run: () => Promise<number>;
  parallel: boolean;
}

interface FlowResult extends LatencySummary {
  name: string;
  errors: number;
  /** Estados HTTP no exitosos y cuántas veces salió cada uno. */
  failures: Record<string, number>;
  firstFailure?: string;
  requestsPerSecond: number;
}

const { values } = parseArgs({
  options: {
    'base-url': { type: 'string', default: 'http://127.0.0.1:3000' },
    label: { type: 'string', default: 'unlabelled' },
    iterations: { type: 'string', default: '200' },
    warmup: { type: 'string', default: '20' },
    concurrency: { type: 'string', default: '1' },
    'allow-remote': { type: 'boolean', default: false },
    out: { type: 'string' },
  },
});

// Solo el equipo local, salvo que se pida otra cosa con --allow-remote; el archivo de salida, dentro del directorio de trabajo
const target = parseTarget(values['base-url'], values['allow-remote']);
const outputPath = values.out === undefined ? undefined : safeOutputPath(values.out, process.cwd());
const iterations = Number(values.iterations);
const warmup = Number(values.warmup);
const concurrency = Number(values.concurrency);
const adminPassword = process.env['SEED_ADMIN_PASSWORD'] ?? '';
if (adminPassword === '')
  throw new Error('SEED_ADMIN_PASSWORD is required (the demo data administrator).');

/** Cuerpo de la última respuesta no exitosa, para explicar un error en el informe. */
let lastFailureBody = '';

async function call(
  method: string,
  path: string,
  options: { token?: string; body?: unknown; idempotent?: boolean } = {},
): Promise<{ status: number; body: Json; rows: Json[] }> {
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (options.token !== undefined) headers['Authorization'] = `Bearer ${options.token}`;
  if (options.body !== undefined) headers['Content-Type'] = 'application/json';
  if (options.idempotent === true) headers['Idempotency-Key'] = randomUUID();
  const response = await fetch(new URL(path, target), {
    method,
    headers,
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
  });
  const text = await response.text();
  if (!response.ok) lastFailureBody = text.slice(0, 300);
  let body: Json = {};
  let rows: Json[] = [];
  if (text.startsWith('{')) body = JSON.parse(text) as Json;
  if (text.startsWith('[')) rows = JSON.parse(text) as Json[];
  return { status: response.status, body, rows };
}

const str = (source: Json, key: string): string => {
  const value = source[key];
  if (typeof value !== 'string') throw new Error(`Expected "${key}" to be a string.`);
  return value;
};
const num = (source: Json, key: string): number => {
  const value = source[key];
  if (typeof value !== 'number') throw new Error(`Expected "${key}" to be a number.`);
  return value;
};
const list = (source: Json, key: string): Json[] => {
  const value = source[key];
  if (!Array.isArray(value)) throw new Error(`Expected "${key}" to be a list.`);
  return value as Json[];
};
const expectStatus = (actual: number, expected: number, what: string): void => {
  if (actual !== expected)
    throw new Error(`${what}: expected ${String(expected)}, got ${String(actual)}.`);
};

async function prepare(): Promise<Flow[]> {
  const adminLogin = await call('POST', '/api/v1/auth/login', {
    body: { email: 'admin@shopcart.test', password: adminPassword },
  });
  expectStatus(adminLogin.status, 200, 'Administrator login');
  const admin = str(adminLogin.body, 'accessToken');

  // Un cliente propio de la medición, para no tocar las cuentas de demostración
  const password = `Bench-${randomUUID()}`;
  const email = `bench-${randomUUID().slice(0, 8)}@shopcart.test`;
  expectStatus(
    (
      await call('POST', '/api/v1/auth/register', {
        body: { email, password, fullName: 'Bench customer', termsVersion: '2027-01-01' },
      })
    ).status,
    201,
    'Customer registration',
  );
  const customerLogin = await call('POST', '/api/v1/auth/login', { body: { email, password } });
  const customer = str(customerLogin.body, 'accessToken');
  const address = await call('POST', '/api/v1/addresses', {
    token: customer,
    idempotent: true,
    body: {
      label: 'Home',
      recipient: 'Bench customer',
      phone: '55550000',
      line1: '5th Avenue 10-20',
      municipality: 'Guatemala',
      department: 'Guatemala',
    },
  });
  expectStatus(address.status, 201, 'Address');
  const idAddress = num(address.body, 'idAddress');

  const bank = (await call('GET', '/api/v1/bank-accounts', { token: customer })).rows[0] ?? {};
  const idBankAccount = num(bank, 'idBankAccount');

  // Un producto del mismo día con stock, y stock de sobra para todas las compras de la medición
  const products = list(
    (await call('GET', '/api/v1/products?available=true&size=100')).body,
    'items',
  );
  const sameDay = products.find((product) => product['leadTimeDays'] === 0);
  if (sameDay === undefined) throw new Error('The demo catalogue has no same-day product.');
  const idProduct = num(sameDay, 'idProduct');
  const detail = (await call('GET', `/api/v1/products/${String(idProduct)}`)).body;
  const variant = list(detail, 'variants')[0] ?? {};
  const idVariant = num(variant, 'idVariant');
  // El stock se cuenta en unidades y un paquete consume varias: se calcula para todos los pedidos de la medición, con margen
  const unitsPerPack = num(variant, 'unitsPerPack');
  expectStatus(
    (
      await call('POST', '/api/v1/admin/inventory/entries', {
        token: admin,
        idempotent: true,
        body: {
          idVariant,
          quantity: ((iterations + warmup) * 2 + 100) * unitsPerPack,
          reason: 'Measurement stock',
        },
      })
    ).status,
    201,
    'Stock entry',
  );

  const deliveryDate = new Date(Date.now() + 10 * 24 * 3600 * 1000).toISOString().slice(0, 10);
  let reservation = 0;

  const putItem = async (): Promise<void> => {
    await call('PUT', `/api/v1/cart/items/${String(idVariant)}`, {
      token: customer,
      body: { quantity: 1 },
    });
  };

  const startCheckout = async (): Promise<number> => {
    const started = await call('POST', '/api/v1/checkout/start', {
      token: customer,
      idempotent: true,
      body: {},
    });
    reservation = started.status === 201 ? num(started.body, 'idReservation') : 0;
    return started.status;
  };

  const confirmCheckout = async (): Promise<number> =>
    (
      await call('POST', '/api/v1/checkout/confirm', {
        token: customer,
        idempotent: true,
        body: {
          idReservation: reservation,
          idAddress,
          deliveryDate,
          method: 'BANK_DEPOSIT',
          termsVersion: '2027-01-01',
          idBankAccount,
        },
      })
    ).status;

  const get = (path: string, token?: string): (() => Promise<number>) => {
    return async () => (await call('GET', path, { token })).status;
  };

  return [
    { name: 'health.live', parallel: true, run: get('/health/live') },
    { name: 'catalogue.list', parallel: true, run: get('/api/v1/products?sort=name&size=20') },
    { name: 'catalogue.search', parallel: true, run: get('/api/v1/products?q=pan&size=20') },
    {
      name: 'catalogue.product',
      parallel: true,
      run: get(`/api/v1/products/${String(idProduct)}`),
    },
    { name: 'auth.me', parallel: true, run: get('/api/v1/auth/me', customer) },
    { name: 'cart.get', parallel: true, run: get('/api/v1/cart', customer) },
    { name: 'admin.orders.list', parallel: true, run: get('/api/v1/admin/orders', admin) },
    {
      name: 'admin.dashboard.summary',
      parallel: true,
      run: get('/api/v1/admin/dashboard/summary', admin),
    },
    {
      name: 'admin.dashboard.sales',
      parallel: true,
      run: get('/api/v1/admin/dashboard/sales?granularity=day', admin),
    },
    {
      name: 'admin.dashboard.top-products',
      parallel: true,
      run: get('/api/v1/admin/dashboard/top-products', admin),
    },
    { name: 'admin.audit-log', parallel: true, run: get('/api/v1/admin/audit-log', admin) },
    {
      name: 'auth.login',
      parallel: false,
      run: async () =>
        (await call('POST', '/api/v1/auth/login', { body: { email, password } })).status,
    },
    {
      name: 'cart.put-item',
      parallel: false,
      run: async () =>
        (
          await call('PUT', `/api/v1/cart/items/${String(idVariant)}`, {
            token: customer,
            body: { quantity: 1 },
          })
        ).status,
    },
    {
      name: 'checkout.start',
      parallel: false,
      before: putItem,
      run: startCheckout,
      after: async () => {
        await confirmCheckout();
      },
    },
    {
      name: 'checkout.confirm',
      parallel: false,
      before: async () => {
        await putItem();
        await startCheckout();
      },
      run: confirmCheckout,
    },
  ];
}

async function timed(flow: Flow): Promise<{ elapsed: number; status: number; failure: string }> {
  await flow.before?.();
  const start = performance.now();
  const status = await flow.run();
  const elapsed = performance.now() - start;
  // El cuerpo se toma antes del paso posterior, que también hace llamadas y lo taparía
  const failure = lastFailureBody;
  await flow.after?.();
  return { elapsed, status, failure };
}

async function measure(flow: Flow, workers: number): Promise<FlowResult> {
  for (let index = 0; index < warmup; index += 1) await timed(flow);

  const samples: number[] = [];
  const failures: Record<string, number> = {};
  let errors = 0;
  let firstFailure: string | undefined;
  let next = 0;
  const begin = performance.now();
  const worker = async (): Promise<void> => {
    while (next < iterations) {
      next += 1;
      const { elapsed, status, failure } = await timed(flow);
      samples.push(elapsed);
      if (status < 200 || status >= 300) {
        errors += 1;
        firstFailure ??= failure;
        failures[String(status)] = (failures[String(status)] ?? 0) + 1;
      }
    }
  };
  await Promise.all(Array.from({ length: workers }, worker));
  const seconds = (performance.now() - begin) / 1000;
  return {
    name: flow.name,
    ...summarise(samples),
    errors,
    failures,
    firstFailure,
    requestsPerSecond: samples.length / seconds,
  };
}

async function main(): Promise<void> {
  const flows = await prepare();
  const results: FlowResult[] = [];
  for (const flow of flows) {
    results.push(await measure(flow, flow.parallel ? concurrency : 1));
    process.stderr.write(`measured ${flow.name}\n`);
  }

  const cpu = cpus()[0];
  const report = {
    label: values.label,
    baseUrl: target.origin,
    date: new Date().toISOString(),
    iterations,
    warmup,
    concurrency,
    machine: {
      cpu: cpu?.model ?? 'unknown',
      logicalCores: cpus().length,
      memoryGiB: Math.round(totalmem() / 2 ** 30),
      platform: `${platform()} ${arch()}`,
      node: process.version,
    },
    results,
  };
  if (outputPath !== undefined) writeFileSync(outputPath, `${JSON.stringify(report, null, 2)}\n`);

  const header =
    '| Flow | p50 ms | p95 ms | p99 ms | max ms | req/s | errors |\n|---|---:|---:|---:|---:|---:|---:|';
  const rows = results.map(
    (row) =>
      `| ${row.name} | ${formatMilliseconds(row.p50)} | ${formatMilliseconds(row.p95)} | ${formatMilliseconds(row.p99)} | ${formatMilliseconds(row.max)} | ${row.requestsPerSecond === 0 ? '-' : row.requestsPerSecond.toFixed(0)} | ${String(row.errors)} |`,
  );
  console.log([header, ...rows].join('\n'));
  for (const row of results.filter((candidate) => candidate.errors > 0)) {
    console.log(
      `\n${row.name} answered with: ${JSON.stringify(row.failures)}; first: ${row.firstFailure ?? ''}`,
    );
  }
}

await main();
