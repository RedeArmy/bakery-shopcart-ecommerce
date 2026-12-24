import { createHash } from 'node:crypto';
import { Readable } from 'node:stream';
import express from 'express';
import type { RequestHandler, Router } from 'express';
import request from 'supertest';
import type { Response } from 'supertest';
import { describe, expect, it } from 'vitest';
import { createAuditRouter } from '../../src/modules/audit/index.js';
import { createDashboardRouter } from '../../src/modules/dashboard/index.js';
import { storedKeyOf } from '../../src/modules/payments/application/stored-key.js';
import {
  PaymentsService,
  createPaymentsRouter,
  safeFileName,
} from '../../src/modules/payments/index.js';
import { requireRole } from '../../src/platform/http/authentication.js';
import { createErrorHandler } from '../../src/platform/http/error-handler.js';
import type { RouteKit } from '../../src/platform/http/route-kit.js';
import { camelKey, camelRow, toPage } from '../../src/platform/http/serialise.js';
import { createLogger } from '../../src/platform/logging/logger.js';
import { detectProofMime } from '../../src/platform/storage/file-signature.js';
import type { FileStoragePort } from '../../src/platform/storage/local-disk-storage.js';
import { AppError } from '../../src/shared-kernel/index.js';

const logger = createLogger({ LOG_LEVEL: 'silent', NODE_ENV: 'test' });
const passThrough: RequestHandler = (_req, _res, next) => {
  next();
};

/** "5:Customer" en X-Test-User hace de token verificado; sin la cabecera no hay sesión. */
const authenticate: RequestHandler = (req, res, next) => {
  const header = req.header('X-Test-User');
  if (header === undefined)
    throw new AppError(401, 'UNAUTHENTICATED', 'Authentication is required');
  const [id, role] = header.split(':');
  res.locals['user'] = { idUser: Number(id), role };
  next();
};
const optionalAuthenticate: RequestHandler = (req, res, next) => {
  if (req.header('X-Test-User') === undefined) next();
  else authenticate(req, res, next);
};

const kit: RouteKit = {
  execute: undefined as never,
  clock: { now: () => new Date('2030-06-01T12:00:00Z') },
  authenticate,
  optionalAuthenticate,
  rateLimit: () => passThrough,
  idempotent: () => passThrough,
  role: requireRole,
  proofMaxBytes: 1024,
};

interface Call {
  method: string;
  args: unknown[];
}

/** Repositorio falso: cada método registra su llamada y devuelve lo que se le haya preparado. */
function fake(answers: Record<string, unknown> = {}): { repository: never; calls: Call[] } {
  const calls: Call[] = [];
  const repository = new Proxy(
    {},
    {
      get:
        (_target, method: string) =>
        (...args: unknown[]) => {
          calls.push({ method, args });
          return Promise.resolve(answers[method]);
        },
    },
  );
  // `never` es asignable a cualquier puerto: así el mismo falso sirve para todos los módulos
  return { repository: repository as never, calls };
}

function appWith(router: Router): express.Express {
  const app = express();
  app.use((_req, res, next) => {
    res.locals['requestId'] = 'test-request';
    next();
  });
  app.use(express.json());
  app.use(router);
  app.use(createErrorHandler(logger));
  return app;
}

const as = (user: string) => ({ 'X-Test-User': user });
const codeOf = (response: { body: unknown }): string =>
  (response.body as { error: { code: string } }).error.code;

describe('serialisation helpers', () => {
  it.each([
    ['IDOrder', 'idOrder'],
    ['SKU', 'sku'],
    ['PrimaryImageUrl', 'primaryImageUrl'],
    ['IsActive', 'isActive'],
    ['IDUser', 'idUser'],
  ])('turns %s into %s', (from, to) => {
    expect(camelKey(from)).toBe(to);
  });

  it('keeps dates as ISO text, DATE columns as yyyy-mm-dd, binaries as base64 and parses JSON columns', () => {
    const row = camelRow(
      {
        CreatedAt: new Date('2030-06-01T12:00:00.000Z'),
        DepositDate: new Date('2030-06-20T00:00:00.000Z'),
        PeriodStart: new Date('2030-06-03T00:00:00.000Z'),
        RowVer: Buffer.from([1, 2, 3, 4]),
        Lines: '[{"IDOrderLine":1,"SKU":"A"}]',
        TotalCount: 9,
      },
      ['Lines'],
    );
    expect(row).toEqual({
      createdAt: '2030-06-01T12:00:00.000Z',
      depositDate: '2030-06-20',
      periodStart: '2030-06-03',
      rowVer: Buffer.from([1, 2, 3, 4]).toString('base64'),
      lines: [{ idOrderLine: 1, sku: 'A' }],
    });
  });

  it('gives the date and time that FOR JSON PATH writes without a zone the Z of UTC, as the other columns have', () => {
    // La base entrega los DATETIME2 de un JSON sin zona: sin la «Z» el navegador los leería como hora local
    const row = camelRow(
      {
        History:
          '[{"IDNewStatus":2,"CreatedAt":"2030-06-01T15:00:00.1234567"},{"IDNewStatus":3,"CreatedAt":"2030-06-01T16:00:00"}]',
      },
      ['History'],
    );
    expect(row).toEqual({
      history: [
        { idNewStatus: 2, createdAt: '2030-06-01T15:00:00.1234567Z' },
        { idNewStatus: 3, createdAt: '2030-06-01T16:00:00Z' },
      ],
    });
  });

  it('leaves alone what already carries a zone, what is not a date and the date-only columns', () => {
    const row = camelRow(
      {
        Events:
          '[{"CreatedAt":"2030-06-01T15:00:00Z","Name":"2030-06-01T15:00:00","DepositDate":"2030-06-20","Note":null}]',
      },
      ['Events'],
    );
    expect(row).toEqual({
      events: [
        {
          createdAt: '2030-06-01T15:00:00Z',
          name: '2030-06-01T15:00:00',
          depositDate: '2030-06-20',
          note: null,
        },
      ],
    });
  });

  it('builds a page with the total of the first row, and zero when empty', () => {
    expect(toPage([{ IDOrder: 1, TotalCount: 7 }], 2, 5)).toEqual({
      items: [{ idOrder: 1 }],
      page: 2,
      size: 5,
      total: 7,
    });
    expect(toPage([], 1, 20).total).toBe(0);
  });

  it('detects JPEG, PNG and PDF by their first bytes and refuses anything else', () => {
    expect(detectProofMime(Buffer.from([0xff, 0xd8, 0xff, 0xe0]))).toBe('image/jpeg');
    expect(detectProofMime(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]))).toBe(
      'image/png',
    );
    expect(detectProofMime(Buffer.from('%PDF-1.7'))).toBe('application/pdf');
    expect(detectProofMime(Buffer.from('MZ executable'))).toBeNull();
    expect(detectProofMime(Buffer.alloc(0))).toBeNull();
  });

  it('cleans a file name so it is safe in a header', () => {
    expect(safeFileName('../../etc/passwd')).toBe('passwd');
    expect(safeFileName('a"b\r\n.png')).toBe('a_b__.png');
    expect(safeFileName('...')).toBe('proof');
  });
});

describe('administration routes', () => {
  it('serves the system version to an administrator only', async () => {
    const { repository } = fake({
      systemVersion: { schemaVersion: 11, objects: [] },
    });
    const app = appWith(createAuditRouter(kit, repository, '0.1.0', () => []));
    expect((await request(app).get('/admin/system/version').set(as('2:Operator'))).status).toBe(
      403,
    );
    expect(
      (await request(app).get('/admin/system/version').set(as('1:Administrator'))).body,
    ).toEqual({ app: '0.1.0', schemaVersion: 11, objects: [] });
  });

  it('shows the state of the jobs and the current reconciliation discrepancies to an administrator only', async () => {
    const status = [{ name: 'expirePayments', runs: 3, lastOutcome: 'Ran' }] as never;
    const { repository, calls } = fake({
      reconciliation: [{ source: 'Amounts', check: 'RefundsExceedPayment', entityKey: '9' }],
    });
    const app = appWith(createAuditRouter(kit, repository, '0.1.0', () => status));
    expect((await request(app).get('/admin/system/jobs').set(as('2:Operator'))).status).toBe(403);
    expect((await request(app).get('/admin/system/jobs').set(as('1:Administrator'))).body).toEqual(
      status,
    );
    expect((await request(app).get('/admin/system/reconciliation')).status).toBe(401);
    const found = await request(app)
      .get('/admin/system/reconciliation?limit=5')
      .set(as('1:Administrator'));
    expect(found.body).toEqual([
      { source: 'Amounts', check: 'RefundsExceedPayment', entityKey: '9' },
    ]);
    expect(calls.at(-1)).toEqual({ method: 'reconciliation', args: [5] });
    const tooMany = await request(app)
      .get('/admin/system/reconciliation?limit=501')
      .set(as('1:Administrator'));
    expect(tooMany.status).toBe(400);
  });
});

// Deja la respuesta como bytes, sea cual sea su tipo, para comparar un archivo
const binary = (res: Response, callback: (error: Error | null, body: Buffer) => void): void => {
  const chunks: Buffer[] = [];
  res.on('data', (chunk: Buffer) => chunks.push(chunk));
  res.on('end', () => {
    callback(null, Buffer.concat(chunks));
  });
};

describe('dashboard routes', () => {
  // Cada formato responde con una marca reconocible: lo que se prueba aquí es la ruta, no el archivo
  const writers = {
    xlsx: { write: () => Buffer.from('XLSX-BYTES') },
    pdf: { write: () => Buffer.from('PDF-BYTES') },
  };
  const answers = {
    summary: { orders: 2, net: '255.90' },
    salesByPeriod: [{ periodStart: '2030-06-01', orders: 2 }],
    salesByCategory: [{ categoryName: 'Cakes', net: '145.00' }],
    topProducts: [{ position: 1, productName: 'Milk cake' }],
    abandonedCarts: { items: [], page: 1, size: 20, total: 0 },
  };

  it('lets only an administrator see the dashboard', async () => {
    const { repository } = fake(answers);
    const app = appWith(createDashboardRouter(kit, repository, writers));
    for (const path of [
      'summary',
      'sales',
      'sales-by-category',
      'top-products',
      'abandoned-carts',
    ]) {
      expect((await request(app).get(`/admin/dashboard/${path}`)).status).toBe(401);
      expect(
        (await request(app).get(`/admin/dashboard/${path}`).set(as('2:Operator'))).status,
      ).toBe(403);
      expect(
        (await request(app).get(`/admin/dashboard/${path}`).set(as('7:Customer'))).status,
      ).toBe(403);
      expect(
        (await request(app).get(`/admin/dashboard/${path}`).set(as('1:Administrator'))).status,
      ).toBe(200);
    }
  });

  it('passes the range and the granularity to the database and leaves empty dates to it', async () => {
    const { repository, calls } = fake(answers);
    const app = appWith(createDashboardRouter(kit, repository, writers));
    await request(app).get('/admin/dashboard/sales').set(as('1:Administrator'));
    expect(calls.at(-1)).toEqual({
      method: 'salesByPeriod',
      args: [{ from: null, to: null }, 'day'],
    });
    await request(app)
      .get('/admin/dashboard/sales?from=2030-06-01&to=2030-06-30&granularity=week')
      .set(as('1:Administrator'));
    expect(calls.at(-1)).toEqual({
      method: 'salesByPeriod',
      args: [{ from: '2030-06-01', to: '2030-06-30' }, 'week'],
    });
    await request(app).get('/admin/dashboard/summary?from=2030-06-01').set(as('1:Administrator'));
    expect(calls.at(-1)).toEqual({ method: 'summary', args: [{ from: '2030-06-01', to: null }] });
    await request(app)
      .get('/admin/dashboard/sales-by-category?to=2030-06-30')
      .set(as('1:Administrator'));
    expect(calls.at(-1)).toEqual({
      method: 'salesByCategory',
      args: [{ from: null, to: '2030-06-30' }],
    });
  });

  it('asks for ten best sellers by default and accepts up to fifty', async () => {
    const { repository, calls } = fake(answers);
    const app = appWith(createDashboardRouter(kit, repository, writers));
    await request(app).get('/admin/dashboard/top-products').set(as('1:Administrator'));
    expect(calls.at(-1)).toEqual({ method: 'topProducts', args: [{ from: null, to: null }, 10] });
    await request(app).get('/admin/dashboard/top-products?limit=50').set(as('1:Administrator'));
    expect(calls.at(-1)?.args[1]).toBe(50);
    expect(
      (await request(app).get('/admin/dashboard/top-products?limit=51').set(as('1:Administrator')))
        .status,
    ).toBe(400);
    expect(
      (await request(app).get('/admin/dashboard/top-products?limit=0').set(as('1:Administrator')))
        .status,
    ).toBe(400);
  });

  it('rejects a malformed date or granularity before reaching the database', async () => {
    const { repository, calls } = fake(answers);
    const app = appWith(createDashboardRouter(kit, repository, writers));
    for (const query of ['from=yesterday', 'to=2030-13-45', 'from=2030-6-1']) {
      const response = await request(app)
        .get(`/admin/dashboard/summary?${query}`)
        .set(as('1:Administrator'));
      expect(response.status).toBe(400);
      expect(codeOf(response)).toBe('VALIDATION_ERROR');
    }
    expect(
      (await request(app).get('/admin/dashboard/sales?granularity=hour').set(as('1:Administrator')))
        .status,
    ).toBe(400);
    expect(calls).toHaveLength(0);
  });

  it('exports the report of the dashboard as a file, for an administrator only', async () => {
    const { repository, calls } = fake({
      ...answers,
      summary: { fromDate: '2030-06-01', toDate: '2030-06-30', orders: 2 },
    });
    const app = appWith(createDashboardRouter(kit, repository, writers));
    const path = '/admin/dashboard/export?format=xlsx&from=2030-06-01&to=2030-06-30';
    expect((await request(app).get(path)).status).toBe(401);
    expect((await request(app).get(path).set(as('2:Operator'))).status).toBe(403);

    const xlsx = await request(app).get(path).set(as('1:Administrator')).buffer(true).parse(binary);
    expect(xlsx.status).toBe(200);
    expect(xlsx.headers['content-type']).toContain('spreadsheetml.sheet');
    expect(xlsx.headers['content-disposition']).toBe(
      'attachment; filename="reporte-ventas-2030-06-01_2030-06-30.xlsx"',
    );
    expect(xlsx.headers['cache-control']).toBe('no-store');
    expect((xlsx.body as Buffer).toString()).toBe('XLSX-BYTES');
    expect(calls.map((call) => call.method).sort()).toEqual([
      'salesByCategory',
      'salesByPeriod',
      'summary',
      'topProducts',
    ]);
    expect(calls.find((call) => call.method === 'topProducts')?.args).toEqual([
      { from: '2030-06-01', to: '2030-06-30' },
      10,
    ]);

    const pdf = await request(app)
      .get('/admin/dashboard/export?format=pdf&granularity=week&limit=5')
      .set(as('1:Administrator'))
      .buffer(true)
      .parse(binary);
    expect(pdf.headers['content-type']).toContain('application/pdf');
    expect(pdf.headers['content-disposition']).toContain('.pdf"');
    expect((pdf.body as Buffer).toString()).toBe('PDF-BYTES');
    expect(
      calls.find((call) => call.method === 'salesByPeriod' && call.args[1] === 'week'),
    ).toBeDefined();
  });

  it('refuses an export without a known format or with a malformed range', async () => {
    const { repository, calls } = fake(answers);
    const app = appWith(createDashboardRouter(kit, repository, writers));
    for (const query of ['', '?format=csv', '?format=pdf&from=yesterday', '?format=pdf&limit=51']) {
      const response = await request(app)
        .get(`/admin/dashboard/export${query}`)
        .set(as('1:Administrator'));
      expect(response.status).toBe(400);
    }
    expect(calls).toHaveLength(0);
  });

  it('pages the abandoned carts', async () => {
    const { repository, calls } = fake(answers);
    const app = appWith(createDashboardRouter(kit, repository, writers));
    await request(app)
      .get('/admin/dashboard/abandoned-carts?page=2&size=5')
      .set(as('1:Administrator'));
    expect(calls.at(-1)).toEqual({ method: 'abandonedCarts', args: [2, 5] });
    expect(
      (
        await request(app)
          .get('/admin/dashboard/abandoned-carts?size=101')
          .set(as('1:Administrator'))
      ).status,
    ).toBe(400);
  });
});

describe('stored idempotency key', () => {
  it('mixes the customer so two customers never collide', () => {
    expect(storedKeyOf(7, 'key-0001-abcd')).not.toBe(storedKeyOf(8, 'key-0001-abcd'));
    // El backend .NET calcula la misma: sha256 de "7:key-0001-abcd"
    expect(storedKeyOf(7, 'key-0001-abcd')).toBe(
      createHash('sha256').update('7:key-0001-abcd').digest('hex'),
    );
  });
});

describe('payments', () => {
  const png = Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    Buffer.alloc(32),
  ]);

  function memoryStorage(): { storage: FileStoragePort; files: Map<string, Buffer> } {
    const files = new Map<string, Buffer>();
    return {
      files,
      storage: {
        save: (key, data) => {
          files.set(key, data);
          return Promise.resolve();
        },
        open: (key) => Readable.from(files.get(key) ?? Buffer.alloc(0)),
        remove: (key) => {
          files.delete(key);
          return Promise.resolve();
        },
      },
    };
  }

  const openPayment = {
    idPayment: 11,
    idPaymentStatus: 1,
    idPaymentMethod: 2,
    proofs: [{ idPaymentProof: 5 }],
  };
  const fields = { referenceNumber: 'REF-1', depositDate: '2030-06-01', depositedAmount: '200.00' };

  function build(answers: Record<string, unknown>) {
    const { repository, calls } = fake(answers);
    const { storage, files } = memoryStorage();
    const service = new PaymentsService(repository, storage);
    return { app: appWith(createPaymentsRouter(kit, repository, service)), calls, files };
  }

  const upload = (app: express.Express, user: string, file: Buffer = png) =>
    request(app)
      .post('/orders/4/payment/proofs')
      .set(as(user))
      .field('referenceNumber', fields.referenceNumber)
      .field('depositDate', fields.depositDate)
      .field('depositedAmount', fields.depositedAmount)
      .attach('file', file, { filename: 'receipt.png', contentType: 'image/png' });

  it('stores the proof under an opaque key and registers it against the open deposit', async () => {
    const { app, calls, files } = build({ paymentsOfOrder: [openPayment], registerProof: 5 });
    const response = await upload(app, '7:Customer');
    expect(response.status).toBe(201);
    expect(response.body).toEqual({ idPaymentProof: 5, idPayment: 11 });
    const registered = calls.find((call) => call.method === 'registerProof')?.args[0] as {
      storageKey: string;
      mimeType: string;
      sha256: string;
      userId: number;
    };
    expect(registered.userId).toBe(7);
    expect(registered.mimeType).toBe('image/png');
    expect(registered.storageKey).toMatch(/^[0-9a-f-]{36}$/);
    expect(registered.sha256).toMatch(/^[0-9a-f]{64}$/);
    expect(files.has(registered.storageKey)).toBe(true);
  });

  it('refuses a file that is not an image or a PDF before saving anything', async () => {
    const { app, files } = build({ paymentsOfOrder: [openPayment] });
    const response = await upload(app, '7:Customer', Buffer.from('MZ not an image'));
    expect(response.status).toBe(415);
    expect(codeOf(response)).toBe('UNSUPPORTED_FILE_TYPE');
    expect(files.size).toBe(0);
  });

  it('refuses a proof when no deposit is waiting for it and when the file is missing', async () => {
    const { app } = build({ paymentsOfOrder: [{ ...openPayment, idPaymentStatus: 3 }] });
    const noDeposit = await upload(app, '7:Customer');
    expect(noDeposit.status).toBe(422);
    expect(codeOf(noDeposit)).toBe('NO_PENDING_DEPOSIT');
    const noFile = await request(app)
      .post('/orders/4/payment/proofs')
      .set(as('7:Customer'))
      .field('referenceNumber', 'R')
      .field('depositDate', '2030-06-01')
      .field('depositedAmount', '1.00');
    expect(noFile.status).toBe(400);
  });

  it('answers 413 for a file above the limit', async () => {
    const { app } = build({ paymentsOfOrder: [openPayment] });
    const big = await upload(app, '7:Customer', Buffer.concat([png, Buffer.alloc(2048)]));
    expect(big.status).toBe(413);
    expect(codeOf(big)).toBe('PAYLOAD_TOO_LARGE');
  });

  it('deletes the stored file when the database refuses the proof', async () => {
    const { repository } = fake({ paymentsOfOrder: [openPayment] });
    const failing = new Proxy(repository, {
      get: (target, property: string) =>
        property === 'registerProof'
          ? () => Promise.reject(new AppError(409, 'REFERENCE_ALREADY_USED', 'used'))
          : (target as Record<string, unknown>)[property],
    });
    const { storage, files } = memoryStorage();
    const app = appWith(createPaymentsRouter(kit, failing, new PaymentsService(failing, storage)));
    const response = await upload(app, '7:Customer');
    expect(response.status).toBe(409);
    expect(files.size).toBe(0);
  });

  it('serves a proof inline with private headers, only through the order of the caller', async () => {
    const { repository } = fake({
      paymentsOfOrder: [openPayment],
      getProof: {
        storageKey: 'a1b2c3d4-0000-4000-8000-000000000001',
        mimeType: 'image/png',
        originalFileName: 'receipt.png',
        sizeBytes: png.length,
      },
    });
    const { storage, files } = memoryStorage();
    files.set('a1b2c3d4-0000-4000-8000-000000000001', png);
    const app = appWith(
      createPaymentsRouter(kit, repository, new PaymentsService(repository, storage)),
    );
    const response = await request(app).get('/orders/4/payment/proofs/5').set(as('7:Customer'));
    expect(response.status).toBe(200);
    expect(response.headers['content-type']).toContain('image/png');
    expect(response.headers['cache-control']).toBe('private, no-store');
    expect(response.headers['content-disposition']).toBe('inline; filename="receipt.png"');
    expect(response.headers['x-content-type-options']).toBe('nosniff');
    const unknown = await request(app).get('/orders/4/payment/proofs/99').set(as('7:Customer'));
    expect(unknown.status).toBe(404);
  });

  it('keeps the review and the refunds in the hands of the right roles', async () => {
    const { app, calls } = build({
      listDeposits: { items: [], page: 1, size: 20, total: 0 },
      listCash: { items: [], page: 1, size: 20, total: 0 },
      approve: 'Approved',
      confirmCash: 'Approved',
      reject: 'Rejected',
      listBankAccounts: [],
      listRefunds: [],
      markRefund: undefined,
      createAttempt: { idPayment: 12, expiresAt: 'x' },
    });
    expect((await request(app).get('/admin/payments/deposits').set(as('7:Customer'))).status).toBe(
      403,
    );
    await request(app).get('/admin/payments/deposits?status=Rejected').set(as('2:Operator'));
    expect(calls.at(-1)?.args[0]).toMatchObject({
      statusId: 4,
      search: null,
      page: 1,
      size: 20,
    });
    await request(app).get('/admin/payments/deposits?search=%20PED-1%20').set(as('2:Operator'));
    expect(calls.at(-1)?.args[0]).toMatchObject({ statusId: 2, search: 'PED-1' });
    // Los cobros en efectivo: pendientes por omisión, con el texto de búsqueda tal cual; un cliente no los ve
    expect((await request(app).get('/admin/payments/cash').set(as('7:Customer'))).status).toBe(403);
    await request(app).get('/admin/payments/cash').set(as('2:Operator'));
    expect(calls.at(-1)?.args[0]).toEqual({ statusId: 1, search: null, page: 1, size: 20 });
    await request(app)
      .get('/admin/payments/cash?status=Approved&search=%20PED-1%20')
      .set(as('2:Operator'));
    expect(calls.at(-1)?.args[0]).toEqual({ statusId: 3, search: 'PED-1', page: 1, size: 20 });
    expect(
      (await request(app).get('/admin/payments/cash?status=Nope').set(as('2:Operator'))).status,
    ).toBe(400);
    expect(
      (await request(app).post('/admin/payments/11/approve').set(as('2:Operator')).send({})).body,
    ).toEqual({ outcome: 'Approved' });
    // El efectivo lo confirma quien atiende en la sucursal; un cliente no
    expect(
      (await request(app).post('/admin/payments/12/confirm-cash').set(as('7:Customer')).send({}))
        .status,
    ).toBe(403);
    const cash = await request(app)
      .post('/admin/payments/12/confirm-cash')
      .set(as('2:Operator'))
      .set('Idempotency-Key', 'key-0001-abcd')
      .send({});
    expect(cash.body).toEqual({ outcome: 'Approved' });
    expect(calls.at(-1)?.args).toEqual([2, 12]);
    // Las cuentas se muestran al cliente que paga; no se eligen
    expect((await request(app).get('/bank-accounts').set(as('7:Customer'))).status).toBe(200);
    expect(calls.at(-1)?.method).toBe('listBankAccounts');
    expect((await request(app).get('/bank-accounts')).status).toBe(401);
    expect(
      (await request(app).post('/admin/payments/11/reject').set(as('2:Operator')).send({})).status,
    ).toBe(400);
    expect(
      (
        await request(app)
          .post('/admin/payments/11/reject')
          .set(as('2:Operator'))
          .send({ reason: 'Blurry' })
      ).body,
    ).toEqual({ outcome: 'Rejected' });

    expect(
      (await request(app).get('/admin/refunds?status=Pending').set(as('1:Administrator'))).status,
    ).toBe(200);
    expect(
      (
        await request(app)
          .patch('/admin/refunds/8')
          .set(as('2:Operator'))
          .send({ status: 'Processed', externalReference: 'T' })
      ).status,
    ).toBe(403);
    expect(
      (
        await request(app)
          .patch('/admin/refunds/8')
          .set(as('1:Administrator'))
          .send({ status: 'Processed', externalReference: 'T' })
      ).status,
    ).toBe(200);
    expect(calls.at(-1)).toEqual({ method: 'markRefund', args: [1, 8, 'Processed', 'T'] });

    const attempt = await request(app)
      .post('/orders/4/payment/attempts')
      .set(as('7:Customer'))
      .set('Idempotency-Key', 'key-0001-abcd')
      .send({});
    expect(attempt.status).toBe(201);
    expect(calls.find((call) => call.method === 'createAttempt')?.args[2] as string).toMatch(
      /^[0-9a-f]{64}$/,
    );
    expect((await request(app).get('/orders/4/payment').set(as('7:Customer'))).status).toBe(200);
    expect((await request(app).get('/admin/orders/4/payment').set(as('2:Operator'))).status).toBe(
      200,
    );
  });
});
