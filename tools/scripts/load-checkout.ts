// cspell:disable
// Prueba de carga del catálogo y del cobro (FD-08): muchos compradores a la vez sobre pocos productos. Solo contra una base
// desechable: crea cuentas de invitado, direcciones y pedidos. Ver docs/operations/performance.md.
//
// Habla con la API sin nginx, en el modo «detrás de un proxy» (ADR-0048): cada comprador trae su propia dirección y así cada
// uno tiene sus topes, como en la tienda real. Por eso necesita el secreto del borde.
import { randomUUID } from 'node:crypto';
import { readFileSync } from 'node:fs';

const API = process.env['LOAD_API'] ?? 'http://127.0.0.1:8081';
const SECRET = process.env['LOAD_EDGE_SECRET'] ?? '';
const SHOPPERS = Number(process.env['LOAD_SHOPPERS'] ?? '200');
const HOT_VARIANTS = Number(process.env['LOAD_VARIANTS'] ?? '20');

if (!/^http:\/\/(127\.0\.0\.1|localhost)[:/]/.test(API)) {
  throw new Error('La prueba de carga solo corre contra este equipo.');
}

const termsVersion = /TERMS_VERSION = '([^']+)'/.exec(
  readFileSync(new URL('../../frontend/src/shared/legal/version.ts', import.meta.url), 'utf8'),
)?.[1];

const samples = new Map<string, number[]>();
const failures = new Map<string, number>();

interface Call {
  step: string;
  method?: string;
  path: string;
  client: number;
  token?: string;
  body?: unknown;
}

const address = (client: number) =>
  `10.${String(client >> 16)}.${String((client >> 8) & 255)}.${String(client & 255)}`;

async function call<T>({ step, method = 'GET', path, client, token, body }: Call): Promise<T> {
  const headers: Record<string, string> = {
    'X-Edge-Secret': SECRET,
    'X-Real-IP': address(client),
  };
  if (method !== 'GET') headers['Idempotency-Key'] = `load-${randomUUID()}`;
  if (token !== undefined) headers['Authorization'] = `Bearer ${token}`;
  if (body !== undefined) headers['Content-Type'] = 'application/json';

  const started = performance.now();
  const response = await fetch(`${API}/api/v1${path}`, {
    method,
    headers,
    ...(body === undefined ? {} : { body: JSON.stringify(body) }),
  });
  const text = await response.text();
  const timings = samples.get(step) ?? [];
  timings.push(performance.now() - started);
  samples.set(step, timings);

  if (!response.ok) {
    const code = /"code":"([A-Z_]+)"/.exec(text)?.[1] ?? '';
    const key = `${step} ${String(response.status)} ${code}`;
    failures.set(key, (failures.get(key) ?? 0) + 1);
    throw new Error(key);
  }
  return JSON.parse(text) as T;
}

interface Variant {
  idProduct: number;
  idVariant: number;
  available: number;
}

interface Detail {
  leadTimeDays?: number;
  variants: { idVariant: number; available?: number; unitsPerPack?: number }[];
}

/** Una pieza suelta de cada producto que se entrega sin anticipación: así lo vendido es exactamente lo que baja su existencia. */
async function hotVariants(): Promise<Variant[]> {
  const page = await call<{ items: { idProduct: number }[] }>({
    step: 'setup',
    path: '/products?size=100',
    client: 1,
  });
  const found: Variant[] = [];
  for (const [index, { idProduct }] of page.items.entries()) {
    if (found.length === HOT_VARIANTS) break;
    const product = await call<Detail>({
      step: 'setup',
      path: `/products/${String(idProduct)}`,
      client: 2 + Math.floor(index / 100),
    });
    const single = product.variants.find(
      (variant) => (variant.unitsPerPack ?? 1) === 1 && (variant.available ?? 0) > 0,
    );
    if ((product.leadTimeDays ?? 0) === 0 && single !== undefined) {
      found.push({ idProduct, idVariant: single.idVariant, available: single.available ?? 0 });
    }
  }
  return found;
}

async function browse(client: number, variant: Variant) {
  await call({ step: 'categories', path: '/categories', client });
  await call({ step: 'search', path: '/products', client });
  await call({ step: 'product', path: `/products/${String(variant.idProduct)}`, client });
}

/** El recorrido de un invitado hasta el pedido. Devuelve las unidades que quedaron apartadas. */
async function buy(client: number, variant: Variant, run: string): Promise<number> {
  const session = await call<{ accessToken: string }>({
    step: 'guest',
    method: 'POST',
    path: '/auth/guest',
    client,
  });
  const token = session.accessToken;
  const as = { client, token };
  let reserved = 0;
  try {
    await call({
      ...as,
      step: 'contact',
      method: 'PUT',
      path: '/auth/guest/contact',
      body: { email: `load-${run}-${String(client)}@example.test`, fullName: 'Load Shopper' },
    });
    const home = await call<{ idAddress: number }>({
      ...as,
      step: 'address',
      method: 'POST',
      path: '/addresses',
      body: {
        label: 'Home',
        recipient: 'Load Shopper',
        phone: '55550000',
        line1: '5a avenida 10-20',
        municipality: 'Guatemala',
        department: 'Guatemala',
      },
    });
    await call({
      ...as,
      step: 'cart',
      method: 'PUT',
      path: `/cart/items/${String(variant.idVariant)}`,
      body: { quantity: 1 },
    });
    const offer = await call<{ methods: { idPaymentMethod: number; available?: boolean }[] }>({
      ...as,
      step: 'methods',
      path: '/checkout/payment-methods?fulfilment=Delivery',
    });
    const method = offer.methods.find((candidate) => candidate.available !== false);
    const reservation = await call<{ idReservation: number }>({
      ...as,
      step: 'start',
      method: 'POST',
      path: '/checkout/start',
    });
    reserved = 1;
    await call({
      ...as,
      step: 'confirm',
      method: 'POST',
      path: '/checkout/confirm',
      body: {
        idReservation: reservation.idReservation,
        idPaymentMethod: method?.idPaymentMethod,
        termsVersion,
        fulfilmentType: 'Delivery',
        idAddress: home.idAddress,
      },
    });
  } catch {
    // Ya quedó contado por paso y código
  }
  return reserved;
}

const percentile = (sorted: number[], share: number) =>
  Math.round(sorted[Math.min(sorted.length - 1, Math.ceil(sorted.length * share) - 1)] ?? 0);

const variants = await hotVariants();
if (variants.length === 0) throw new Error('No hay variantes que comprar: sembrar el catálogo.');
const of = (index: number) => variants[index % variants.length] as Variant;
const shoppers = Array.from({ length: SHOPPERS }, (_, index) => index);
const run = randomUUID().slice(0, 8);

let started = performance.now();
await Promise.allSettled(shoppers.map((n) => browse(1000 + n, of(n))));
const browsing = performance.now() - started;

started = performance.now();
const reserved = await Promise.all(shoppers.map((n) => buy(1000 + n, of(n), run).catch(() => 0)));
const buying = performance.now() - started;

// Más que la vida de la caché del catálogo: lo que se lee ahora ya es lo de la base
await new Promise((resolve) => setTimeout(resolve, 20_000));
let mismatches = 0;
for (const [index, variant] of variants.entries()) {
  const sold = reserved.reduce((sum, units, n) => sum + (of(n) === variant ? units : 0), 0);
  const product = await call<Detail>({
    step: 'verify',
    path: `/products/${String(variant.idProduct)}`,
    client: 100 + index,
  });
  const now = product.variants.find((candidate) => candidate.idVariant === variant.idVariant);
  if (now?.available !== variant.available - sold) {
    mismatches += 1;
    console.error(
      `variant ${String(variant.idVariant)}: ${String(variant.available)} - ${String(sold)} != ${String(now?.available)}`,
    );
  }
}

console.log(`${String(SHOPPERS)} shoppers over ${String(variants.length)} variants`);
console.log(`browse ${String(Math.round(browsing))} ms, buy ${String(Math.round(buying))} ms`);
console.log('step'.padEnd(12), 'calls', '  p50', '  p95', '  max');
for (const [step, timings] of samples) {
  if (step === 'setup' || step === 'verify') continue;
  const sorted = [...timings].sort((a, b) => a - b);
  console.log(
    step.padEnd(12),
    String(sorted.length).padStart(5),
    ...[0.5, 0.95, 1].map((share) => String(percentile(sorted, share)).padStart(5)),
  );
}
console.log(`reserved units: ${String(reserved.reduce((a, b) => a + b, 0))}`);
console.log('failures:', Object.fromEntries(failures));
console.log(`stock mismatches: ${String(mismatches)}`);

const serverErrors = [...failures.keys()].some((key) => / 5\d\d /.test(key));
process.exitCode = mismatches > 0 || serverErrors ? 1 : 0;
