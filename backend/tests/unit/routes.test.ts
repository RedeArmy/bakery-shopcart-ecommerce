import express from 'express';
import type { RequestHandler, Router } from 'express';
import request from 'supertest';
import type { Response } from 'supertest';
import { describe, expect, it } from 'vitest';
import { createAuditRouter } from '../../src/modules/audit/index.js';
import { createDashboardRouter } from '../../src/modules/dashboard/index.js';
import { createPaymentsRouter } from '../../src/modules/payments/index.js';
import { requireRole } from '../../src/platform/http/authentication.js';
import { createErrorHandler } from '../../src/platform/http/error-handler.js';
import type { RouteKit } from '../../src/platform/http/route-kit.js';
import { camelKey, camelRow, toPage } from '../../src/platform/http/serialise.js';
import { createLogger } from '../../src/platform/logging/logger.js';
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
  };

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
});

describe('payments', () => {
  function build(answers: Record<string, unknown>) {
    const { repository, calls } = fake(answers);
    return { app: appWith(createPaymentsRouter(kit, repository)), calls };
  }

  it('keeps the review and the refunds in the hands of the right roles', async () => {
    const { app, calls } = build({
      approve: 'Approved',
      confirmCash: 'Approved',
      reject: 'Rejected',
      markRefund: undefined,
    });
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
  });
});
