import { createHash, randomUUID } from 'node:crypto';
import { mkdtemp, readdir, rm, utimes, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import express from 'express';
import sql from 'mssql';
import request from 'supertest';
import type { Test } from 'supertest';
import { afterAll, beforeAll, describe, expect, it } from 'vitest';
import { buildContainer } from '../../src/composition-root.js';
import type { Container } from '../../src/composition-root.js';
import { loadEnv } from '../../src/platform/config/env.js';
import type { RoleName } from '../../src/platform/security/tokens.js';
import { signAccessToken } from '../support/access-token.js';
import { createRecorder, loadContract } from '../support/contract.js';

/**
 * Lo que Express sirve todavía, contra un SQL Server real y por HTTP: la versión del sistema, los trabajos, la conciliación y la
 * exportación del panel. La compra, el cobro y los reembolsos son del backend .NET y se prueban allí y de extremo a extremo.
 * Se salta sola si no hay servidor configurado.
 * Deja sus datos en la base: está pensada para una base desechable (la del CI o la de pruebas locales).
 */
const configured = process.env['SQL_TEST_HOST'] !== undefined;

type Json = Record<string, unknown>;
const field = (value: unknown, path: string): unknown =>
  path.split('.').reduce<unknown>((current, key) => (current as Json | undefined)?.[key], value);
const num = (value: unknown, path: string): number => field(value, path) as number;
const str = (value: unknown, path: string): string => field(value, path) as string;
const list = (value: unknown, path: string): Json[] => field(value, path) as Json[];

const runId = Date.now().toString(36);
// El contenido lleva el identificador de la ejecución: la base conserva las huellas de los archivos de ejecuciones anteriores
const PNG = Buffer.concat([
  Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
  Buffer.from(runId),
  Buffer.alloc(64, 7),
]);

describe.skipIf(!configured)('API against a real SQL Server', () => {
  // El secreto con el que se firman los tokens de las cuentas que se siembran: es el mismo que verifica la aplicación
  let accessSecret = '';
  let container: Container;
  let storageDir: string;
  let admin: SA;
  let customer: string;
  let operator: string;
  let administrator: string;

  interface SA {
    query: (text: string) => Promise<sql.IResult<Json>>;
    close: () => Promise<void>;
  }

  // Delante de la aplicación va un registro de cada respuesta JSON: la última prueba las comprueba contra el contrato OpenAPI
  const recorder = createRecorder();
  const recorded = express();
  recorded.use(recorder.middleware);
  const api = (): ReturnType<typeof request> => request(recorded);

  const as = (token: string, call: Test): Test => call.set('Authorization', `Bearer ${token}`);
  const get = (token: string, path: string): Test => as(token, api().get(`/api/v1${path}`));

  // Las cuentas las crea el backend .NET: aquí se siembran y se emite su token de acceso con el mismo secreto
  async function createAccount(role: number, label: string): Promise<string> {
    const account = (
      await admin.query(
        `INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
         VALUES (${role}, N'it-${label}-${runId}@shopcart.test', N'not-a-real-hash', N'IT ${label}');
         SELECT u.IDUser AS id, r.Name AS role FROM dbo.Users AS u JOIN dbo.Roles AS r ON r.IDRole = u.IDRole
         WHERE u.IDUser = SCOPE_IDENTITY();`,
      )
    ).recordset[0];
    return signAccessToken(accessSecret, {
      idUser: num(account, 'id'),
      role: str(account, 'role') as RoleName,
    });
  }

  // Una venta cobrada por depósito y su comprobante, como los deja el backend .NET: la exportación necesita qué sumar y el
  // barrido de comprobantes, un archivo que sí tiene registro
  async function seedPaidSale(): Promise<void> {
    const storageKey = randomUUID();
    await writeFile(join(storageDir, storageKey), PNG);
    await admin.query(
      `SET XACT_ABORT ON;
       BEGIN TRANSACTION;
       INSERT INTO dbo.Categories (Name) VALUES (N'IT Cakes ${runId}');
       INSERT INTO dbo.Products (IDCategory, Name) VALUES (SCOPE_IDENTITY(), N'IT Milk cake ${runId}');
       DECLARE @product INT = SCOPE_IDENTITY();
       INSERT INTO dbo.Variants (IDProduct, SKU, Price) VALUES (@product, N'IT${runId}', 100.00);
       DECLARE @variant INT = SCOPE_IDENTITY();
       DECLARE @user INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'it-ana-${runId}@shopcart.test');
       INSERT INTO dbo.Orders
         (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
          RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, PaidAt)
       VALUES (N'IT-${runId}', @user, 2, N'IT Ana', N'55550000', N'5th Avenue 10-20', N'Guatemala', N'Guatemala',
               DATEADD(DAY, 7, CAST(SYSUTCDATETIME() AS DATE)), 200.00, 0, 0, 200.00, 178.57, 21.43, SYSUTCDATETIME());
       DECLARE @order INT = SCOPE_IDENTITY();
       INSERT INTO dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal)
       SELECT @order, @variant, IDCategory, N'IT${runId}', Name, N'', 2, 100.00, 0, 200.00 FROM dbo.Products WHERE IDProduct = @product;
       INSERT INTO dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt)
       VALUES (@order, 2, 3, 200.00, N'it-${runId}', DATEADD(DAY, 1, SYSUTCDATETIME()));
       DECLARE @payment INT = SCOPE_IDENTITY();
       INSERT INTO dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount) VALUES (@order, @payment, N'Charge', 200.00);
       INSERT INTO dbo.PaymentDeposits (IDPayment, ReferenceNumber, DepositDate, DepositedAmount)
       VALUES (@payment, N'IT-${runId}', CAST(SYSUTCDATETIME() AS DATE), 200.00);
       INSERT INTO dbo.PaymentProofs (IDPayment, OriginalFileName, StorageKey, MimeType, SizeBytes, Sha256Hash, IDUser)
       VALUES (@payment, N'receipt.png', N'${storageKey}', N'image/png', ${PNG.length}, '${createHash('sha256').update(PNG).digest('hex')}', @user);
       COMMIT TRANSACTION;`,
    );
  }

  beforeAll(async () => {
    storageDir = await mkdtemp(join(tmpdir(), 'shopcart-proofs-'));
    const env = loadEnv({
      ...process.env,
      NODE_ENV: 'test',
      DB_HOST: process.env['SQL_TEST_HOST'],
      DB_PORT: process.env['SQL_TEST_PORT'] ?? '1433',
      DB_NAME: process.env['DB_NAME'] ?? 'ShopCart_CI',
      DB_TRUST_SERVER_CERTIFICATE: 'true',
      LOG_LEVEL: 'silent',
      PAYMENT_PROOFS_DIR: storageDir,
    });
    accessSecret = env.JWT_ACCESS_SECRET;
    container = buildContainer(env, { disableRateLimit: true });
    recorded.use(container.app);

    // Las cuentas del personal no se pueden crear por la API: se siembran con el login administrador de la base de pruebas
    const pool = await new sql.ConnectionPool({
      server: env.DB_HOST,
      port: env.DB_PORT,
      user: 'sa',
      password: process.env['SQL_TEST_PASSWORD'] ?? '',
      database: env.DB_NAME,
      options: { trustServerCertificate: true, encrypt: true },
    }).connect();
    admin = {
      query: (text) => pool.request().query<Json>(text),
      close: () => pool.close(),
    };

    administrator = await createAccount(3, 'admin');
    operator = await createAccount(2, 'operator');
    customer = await createAccount(1, 'ana');
    await seedPaidSale();
  });

  afterAll(async () => {
    await container.database.close();
    await admin.close();
    await rm(storageDir, { recursive: true, force: true });
  });

  // --- Público y seguridad ----------------------------------------------------------------

  it('refuses a missing token, a wrong role and an unknown route', async () => {
    expect((await api().get('/api/v1/admin/system/version')).status).toBe(401);
    expect((await get(operator, '/admin/system/version')).status).toBe(403);
    expect((await api().get('/api/v1/nope')).status).toBe(404);
  });

  it('reads the system version', async () => {
    const version = await get(administrator, '/admin/system/version');
    expect(num(version.body, 'schemaVersion')).toBeGreaterThan(0);
    expect(list(version.body, 'objects').length).toBeGreaterThan(20);
  });

  it('runs the jobs against the database and reports their state', async () => {
    expect((await container.jobs.runNow('purgeExpired')).lastOutcome).toBe('Ran');
    expect((await container.jobs.runNow('reconcileAmounts')).lastOutcome).toBe('Ran');

    // De dos archivos sin registro se borra el que ya tiene dos días; el recién guardado y los comprobantes registrados se quedan
    const registered = (await readdir(storageDir)).sort();
    const [abandoned, recent] = ['1', '2'].map(
      (digit) => `00000000-0000-4000-8000-00000000000${digit}`,
    );
    const twoDaysAgo = new Date(Date.now() - 48 * 3600_000);
    await Promise.all(
      [abandoned, recent].map((name) => writeFile(join(storageDir, name ?? ''), PNG)),
    );
    await Promise.all(
      [abandoned, ...registered].map((name) =>
        utimes(join(storageDir, name ?? ''), twoDaysAgo, twoDaysAgo),
      ),
    );
    const swept = await container.jobs.runNow('sweepOrphanProofs');
    expect(swept.lastCounts).toEqual({ orphanFiles: 1, removedFiles: 1 });
    expect((await readdir(storageDir)).sort()).toEqual([...registered, recent].sort());

    expect((await get(customer, '/admin/system/jobs')).status).toBe(403);
    const jobs = await get(administrator, '/admin/system/jobs');
    const names = (jobs.body as Json[]).map((job) => job['name']);
    expect(names).toEqual(['purgeExpired', 'reconcileAmounts', 'sweepOrphanProofs']);
    expect(num((jobs.body as Json[])[0], 'runs')).toBeGreaterThanOrEqual(1);
    const reconciliation = await get(administrator, '/admin/system/reconciliation');
    expect(reconciliation.status).toBe(200);
    expect((reconciliation.body as Json[]).filter((row) => row['source'] === 'Amounts')).toEqual(
      [],
    );
  });

  it('exports the dashboard report as Excel and PDF, for an administrator only', async () => {
    const todayLocal = new Date(Date.now() - 6 * 3600 * 1000).toISOString().slice(0, 10);
    const range = `from=${todayLocal}&to=${todayLocal}`;
    const bytes = (token: string, query: string): Test =>
      get(token, `/admin/dashboard/export?${query}`)
        .buffer(true)
        .parse((res, done) => {
          const chunks: Buffer[] = [];
          res.on('data', (chunk: Buffer) => chunks.push(chunk));
          res.on('end', () => {
            done(null, Buffer.concat(chunks));
          });
        });

    expect((await get(customer, '/admin/dashboard/export?format=pdf')).status).toBe(403);
    expect((await get(operator, '/admin/dashboard/export?format=pdf')).status).toBe(403);
    expect((await get(administrator, '/admin/dashboard/export')).status).toBe(400);

    const xlsx = await bytes(administrator, `format=xlsx&${range}`);
    expect(xlsx.status).toBe(200);
    expect(xlsx.headers['content-type']).toContain('spreadsheetml.sheet');
    expect(xlsx.headers['content-disposition']).toContain(`reporte-ventas-${todayLocal}`);
    // Un libro de Excel es un ZIP: empieza con «PK» y trae las hojas del reporte
    const book = xlsx.body as Buffer;
    expect(book.subarray(0, 2).toString()).toBe('PK');
    expect(book.includes(Buffer.from('xl/worksheets/sheet4.xml'))).toBe(true);

    const pdf = await bytes(administrator, `format=pdf&${range}&limit=5`);
    expect(pdf.status).toBe(200);
    expect(pdf.headers['content-type']).toContain('application/pdf');
    expect((pdf.body as Buffer).subarray(0, 8).toString()).toBe('%PDF-1.4');
  });

  // Va la última: para entonces la suite ha recorrido casi todas las operaciones y cada respuesta quedó anotada
  it('answers everything above in the shape that the OpenAPI contract promises', () => {
    const contract = loadContract(
      resolve(dirname(fileURLToPath(import.meta.url)), '../../../docs/api/openapi/openapi.yaml'),
    );
    // Una misma desviación se repite en cada llamada de su operación: se cuenta una vez
    const violations = [
      ...new Set(
        recorder.responses
          // La ruta que no existe se pide a propósito para comprobar el 404: el contrato no la describe
          .filter((response) => response.path !== '/api/v1/nope')
          .map((response) => contract.check(response))
          .filter((violation): violation is string => violation !== null),
      ),
    ].sort();

    // Express sirve ya muy pocas operaciones: basta con saber que se registraron
    expect(recorder.responses.length).toBeGreaterThan(5);
    expect(violations).toEqual([]);
  });
});
