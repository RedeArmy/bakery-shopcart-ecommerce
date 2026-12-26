// Prueba de concurrencia real contra SQL Server: decenas de conexiones llaman a la vez a los procedimientos que quedan. tSQLt no
// puede hacerlo porque ejecuta cada prueba dentro de una sola transacción. Las carreras por apartar existencias, cobrar, revisar y vencer se
// prueban con el backend .NET, que es quien las resuelve.
// Requiere la base de pruebas ya migrada (npm run db:migrate). No instala nada y deja la base como la encontró.
// Códigos de salida: 0 todas las garantías se cumplen, 1 alguna falla, 2 error de la herramienta.
import { existsSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import sql from 'mssql';

import { inSequence } from '../../runner/src/sequence.js';
import { retryOnDeadlock, tally, type Outcome } from './lib/concurrency.js';
import { loadConfig } from './lib/config.js';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '../../..');
const MAX_CONNECTIONS = 110;
const EMAIL_PATTERN = 'race-%@shopcart.test';
const SKU_PATTERN = 'RACE-%';
const CATEGORY_NAME = 'Concurrency fixture';
const LOCK_RELEASE_TIMEOUT_MS = 10_000;
const LOCK_RETRY_MS = 100;

const failures: string[] = [];

// Administrador de la prueba: a su nombre quedan las entradas de stock, como en producción
let adminId = 0;

function check(name: string, actual: unknown, expected: unknown): void {
  const ok = actual === expected;
  // Sin plantillas anidadas: lo esperado solo se muestra cuando la comprobación falla
  const detail = ok ? '' : ' (expected ' + String(expected) + ')';
  console.log(`  ${ok ? 'ok  ' : 'FAIL'} ${name}: ${String(actual)}${detail}`);
  if (!ok) failures.push(name);
}

// Todo se ejecuta con sa sobre la base de pruebas: los datos de la prueba se identifican por su prefijo y se borran al terminar
// El libro de inventario y la bitácora son de solo inserción (triggers de inmutabilidad): solo durante el borrado, y solo en
// la base de pruebas _CI, se desactivan para no dejar movimientos de la prueba que descuadrarían otras pruebas
async function cleanUp(pool: sql.ConnectionPool): Promise<void> {
  await pool
    .request()
    .input('email', sql.NVarChar(256), EMAIL_PATTERN)
    .input('sku', sql.NVarChar(40), SKU_PATTERN)
    .input('category', sql.NVarChar(80), CATEGORY_NAME).batch(`
    DISABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
    DISABLE TRIGGER dbo.TR_AuditLog_Immutable ON dbo.AuditLog;
    DISABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
    DISABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
    DISABLE TRIGGER dbo.TR_FinancialMovements_Immutable ON dbo.FinancialMovements;
    BEGIN TRY
      DELETE m FROM dbo.InventoryMovements AS m JOIN dbo.Variants AS v ON v.IDVariant = m.IDVariant WHERE v.SKU LIKE @sku;
      DELETE a FROM dbo.AuditLog AS a JOIN dbo.Variants AS v ON a.Module = N'Stock' AND a.EntityKey = CAST(v.IDVariant AS NVARCHAR(40)) WHERE v.SKU LIKE @sku;
      DELETE rl FROM dbo.ReservationLines AS rl JOIN dbo.Variants AS v ON v.IDVariant = rl.IDVariant WHERE v.SKU LIKE @sku;
      DELETE r FROM dbo.Reservations AS r JOIN dbo.Users AS u ON u.IDUser = r.IDUser WHERE u.Email LIKE @email;
      DELETE a FROM dbo.AuditLog AS a JOIN dbo.Orders AS o ON a.Module = N'Orders' AND a.EntityKey = CAST(o.IDOrder AS NVARCHAR(40)) JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE a FROM dbo.AuditLog AS a JOIN dbo.Payments AS p ON a.Module = N'Payments' AND a.EntityKey = CAST(p.IDPayment AS NVARCHAR(40)) JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE pr FROM dbo.PaymentProofs AS pr JOIN dbo.Payments AS p ON p.IDPayment = pr.IDPayment JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE f FROM dbo.FinancialMovements AS f JOIN dbo.Orders AS o ON o.IDOrder = f.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE a FROM dbo.AuditLog AS a JOIN dbo.Refunds AS rf ON a.Module = N'Payments' AND a.EntityName = N'Refund' AND a.EntityKey = CAST(rf.IDRefund AS NVARCHAR(40)) JOIN dbo.Payments AS p ON p.IDPayment = rf.IDPayment JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE a FROM dbo.AuditLog AS a JOIN dbo.Returns AS rt ON a.Module = N'Orders' AND a.EntityName = N'Return' AND a.EntityKey = CAST(rt.IDReturn AS NVARCHAR(40)) JOIN dbo.Orders AS o ON o.IDOrder = rt.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE rf FROM dbo.Refunds AS rf JOIN dbo.Payments AS p ON p.IDPayment = rf.IDPayment JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE rl FROM dbo.ReturnLines AS rl JOIN dbo.Returns AS rt ON rt.IDReturn = rl.IDReturn JOIN dbo.Orders AS o ON o.IDOrder = rt.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE rt FROM dbo.Returns AS rt JOIN dbo.Orders AS o ON o.IDOrder = rt.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE h FROM dbo.PaymentStatusHistory AS h JOIN dbo.Payments AS p ON p.IDPayment = h.IDPayment JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE h FROM dbo.OrderStatusHistory AS h JOIN dbo.Orders AS o ON o.IDOrder = h.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE d FROM dbo.PaymentDeposits AS d JOIN dbo.Payments AS p ON p.IDPayment = d.IDPayment JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE p FROM dbo.Payments AS p JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE cu FROM dbo.CouponUsages AS cu JOIN dbo.Users AS u ON u.IDUser = cu.IDUser WHERE u.Email LIKE @email;
      DELETE l FROM dbo.OrderLines AS l JOIN dbo.Orders AS o ON o.IDOrder = l.IDOrder JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
      DELETE o FROM dbo.Orders AS o JOIN dbo.Users AS u ON u.IDUser = o.IDUser WHERE u.Email LIKE @email;
    END TRY
    BEGIN CATCH
      ENABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
      ENABLE TRIGGER dbo.TR_AuditLog_Immutable ON dbo.AuditLog;
      ENABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
      ENABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
      ENABLE TRIGGER dbo.TR_FinancialMovements_Immutable ON dbo.FinancialMovements;
      THROW;
    END CATCH;
    ENABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
    ENABLE TRIGGER dbo.TR_AuditLog_Immutable ON dbo.AuditLog;
    ENABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
    ENABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
    ENABLE TRIGGER dbo.TR_FinancialMovements_Immutable ON dbo.FinancialMovements;
    DELETE FROM dbo.BankAccounts WHERE BankName = N'RACE Bank';

    DELETE ad FROM dbo.Addresses AS ad JOIN dbo.Users AS u ON u.IDUser = ad.IDUser WHERE u.Email LIKE @email;
    DELETE ci FROM dbo.CartItems AS ci JOIN dbo.Carts AS c ON c.IDCart = ci.IDCart JOIN dbo.Users AS u ON u.IDUser = c.IDUser WHERE u.Email LIKE @email;
    DELETE c FROM dbo.Carts AS c JOIN dbo.Users AS u ON u.IDUser = c.IDUser WHERE u.Email LIKE @email;
    DELETE FROM dbo.Coupons WHERE Code LIKE N'RACE-%';
    DELETE FROM dbo.Variants WHERE SKU LIKE @sku;
    DELETE p FROM dbo.Products AS p JOIN dbo.Categories AS cat ON cat.IDCategory = p.IDCategory WHERE cat.Name = @category;
    DELETE FROM dbo.Categories WHERE Name = @category;
    DELETE FROM dbo.Users WHERE Email LIKE @email;
    DELETE FROM dbo.IdempotentRequests WHERE Scope LIKE N'G:race-%';
  `);
}

async function createVariants(
  pool: sql.ConnectionPool,
  tag: string,
  stocks: readonly number[],
): Promise<number[]> {
  await pool.request().input('category', sql.NVarChar(80), CATEGORY_NAME).batch(`
    IF NOT EXISTS (SELECT 1 FROM dbo.Categories WHERE Name = @category) INSERT INTO dbo.Categories (Name) VALUES (@category);
  `);
  const ids = await Promise.all(
    stocks.map(async (stock, index) => {
      const result = await pool
        .request()
        .input('category', sql.NVarChar(80), CATEGORY_NAME)
        .input('product', sql.NVarChar(150), `Concurrency ${tag} ${index}`)
        .input('sku', sql.NVarChar(40), `RACE-${tag}-${index}`).query<{ IDVariant: number }>(`
        INSERT INTO dbo.Products (IDCategory, Name) SELECT IDCategory, @product FROM dbo.Categories WHERE Name = @category;
        INSERT INTO dbo.Variants (IDProduct, SKU, Price)
        OUTPUT inserted.IDVariant
        SELECT IDProduct, @sku, 10.00 FROM dbo.Products WHERE Name = @product;
      `);
      const idVariant = result.recordset[0]?.IDVariant ?? 0;
      if (stock > 0) await registerEntry(pool, idVariant, stock);
      return idVariant;
    }),
  );
  return ids;
}

async function registerEntry(
  pool: sql.ConnectionPool,
  variant: number,
  quantity: number,
): Promise<Outcome> {
  return retryOnDeadlock(async () => {
    // Lo que hace la entrada del backend .NET: bloquea la fila, suma y anota el movimiento en la misma transacción
    await pool
      .request()
      .input('IDActor', sql.Int, adminId)
      .input('IDVariant', sql.Int, variant)
      .input('Quantity', sql.Int, quantity).query(`
        SET XACT_ABORT ON;
        BEGIN TRANSACTION;
        DECLARE @OnHand INT = (SELECT OnHandStock FROM dbo.Variants WITH (UPDLOCK, ROWLOCK) WHERE IDVariant = @IDVariant);
        UPDATE dbo.Variants SET OnHandStock = @OnHand + @Quantity WHERE IDVariant = @IDVariant;
        INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser)
        VALUES (@IDVariant, 1, @Quantity, @OnHand + @Quantity, N'Concurrency check', @IDActor);
        COMMIT TRANSACTION;`);
  });
}

async function createAdmin(pool: sql.ConnectionPool): Promise<void> {
  const result = await pool.request().query<{ IDUser: number }>(`
    INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
    OUTPUT inserted.IDUser
    VALUES (3, N'race-admin@shopcart.test', N'not-a-real-hash', N'Concurrency admin');
  `);
  adminId = result.recordset[0]?.IDUser ?? 0;
}

// El contrato del diseño: la vista de conciliación devuelve cero filas
async function checkReconciliation(
  pool: sql.ConnectionPool,
  label: string,
  variants: readonly number[],
): Promise<void> {
  const result = await pool
    .request()
    .input('ids', sql.NVarChar(sql.MAX), JSON.stringify(variants))
    .query<{ Differences: number }>(
      'SELECT Differences = COUNT(*) FROM dbo.VW_Inventory_Reconciliation WHERE IDVariant IN (SELECT value FROM OPENJSON(@ids));',
    );
  check(`${label}: the reconciliation view returns no rows`, result.recordset[0]?.Differences, 0);
}

async function ledgerEntries(pool: sql.ConnectionPool): Promise<void> {
  const entries = 50;
  console.log(`\n${entries} simultaneous entries of one unit`);
  const [variant = 0] = await createVariants(pool, 'led', [0]);

  const counts = tally(
    await Promise.all(Array.from({ length: entries }, () => registerEntry(pool, variant, 1))),
  );
  console.log(`  done ${counts.reserved}, deadlock ${counts.deadlock}, other ${counts.other}`);
  check('every entry succeeds', counts.reserved, entries);

  const ledger = await pool.request().input('id', sql.Int, variant).query<{
    OnHandStock: number;
    Movements: number;
    Total: number;
    DistinctBalances: number;
    MaxBalance: number;
  }>(`
    SELECT v.OnHandStock,
           Movements = COUNT(m.IDInventoryMovement), Total = ISNULL(SUM(m.Quantity), 0),
           DistinctBalances = COUNT(DISTINCT m.ResultingBalance), MaxBalance = ISNULL(MAX(m.ResultingBalance), 0)
    FROM dbo.Variants AS v LEFT JOIN dbo.InventoryMovements AS m ON m.IDVariant = v.IDVariant
    WHERE v.IDVariant = @id GROUP BY v.OnHandStock;
  `);
  const row = ledger.recordset[0];
  check('the stock holds every unit', row?.OnHandStock, entries);
  check('the ledger has one movement per entry', row?.Movements, entries);
  check('the ledger adds up to the stock', row?.Total, entries);
  check('every resulting balance is different', row?.DistinctBalances, entries);
  check('the last balance is the stock', row?.MaxBalance, entries);
  await checkReconciliation(pool, 'ledger entries', [variant]);
}

interface BeginRow {
  Outcome: string;
  HttpStatus: number | null;
  ResponseBody: string | null;
}

const IDEMPOTENCY_HASH = 'a'.repeat(64);
const IDEMPOTENCY_SCOPE = 'G:race-idempotency';
const IDEMPOTENCY_ROUTE = '/checkout/confirm';

// Un error de la llamada se cuenta como resultado 'Error' y no aborta la prueba: un duplicado que SQL Server rechaza con
// una violación del índice único también significa que dos solicitudes pasaron a la vez
async function beginIdempotent(
  pool: sql.ConnectionPool,
  key: string,
  hash: string,
): Promise<BeginRow> {
  try {
    const result = await pool
      .request()
      .input('Scope', sql.NVarChar(64), IDEMPOTENCY_SCOPE)
      .input('Method', sql.NVarChar(7), 'POST')
      .input('Route', sql.NVarChar(200), IDEMPOTENCY_ROUTE)
      .input('IdempotencyKey', sql.NVarChar(64), key)
      .input('RequestHash', sql.Char(64), hash)
      .execute<BeginRow>('dbo.SP_Idempotency_Begin');
    return result.recordset[0] ?? { Outcome: 'Error', HttpStatus: null, ResponseBody: null };
  } catch {
    return { Outcome: 'Error', HttpStatus: null, ResponseBody: null };
  }
}

function countOutcome(rows: readonly BeginRow[], outcome: string): number {
  return rows.filter((row) => row.Outcome === outcome).length;
}

async function completeIdempotent(pool: sql.ConnectionPool, key: string): Promise<void> {
  await pool
    .request()
    .input('Scope', sql.NVarChar(64), IDEMPOTENCY_SCOPE)
    .input('Method', sql.NVarChar(7), 'POST')
    .input('Route', sql.NVarChar(200), IDEMPOTENCY_ROUTE)
    .input('IdempotencyKey', sql.NVarChar(64), key)
    .input('HttpStatus', sql.SmallInt, 201)
    .input('ResponseBody', sql.NVarChar(sql.MAX), `{"key":"${key}"}`)
    .output('Stored', sql.Bit)
    .execute('dbo.SP_Idempotency_Complete');
}

// Veinte llaves con cinco solicitudes simultáneas cada una (cien conexiones a la vez): por cada llave exactamente una se
// ejecuta y las otras esperan; al completarse, todas reproducen la misma respuesta. Es el INSERT atómico del ADR-0004.
// Varias llaves a la vez, y no una sola, para que las colisiones sean seguras de provocar.
async function idempotencyRace(pool: sql.ConnectionPool): Promise<void> {
  const keys = Array.from({ length: 20 }, (_, index) => `race-key-${index}`);
  const callersPerKey = 5;
  console.log(`\n${keys.length} idempotency keys with ${callersPerKey} simultaneous requests each`);

  const first = await Promise.all(
    keys.flatMap((key) =>
      Array.from({ length: callersPerKey }, () =>
        beginIdempotent(pool, key, IDEMPOTENCY_HASH).then((row) => ({ key, row })),
      ),
    ),
  );
  const rowsOf = (key: string) =>
    first.filter((entry) => entry.key === key).map((entry) => entry.row);
  const executedOnce = keys.filter((key) => countOutcome(rowsOf(key), 'New') === 1).length;
  const waiting = first.filter((entry) => entry.row.Outcome === 'InProgress').length;
  console.log(
    `  keys executed once ${executedOnce} of ${keys.length}, waiting ${waiting}, errors ${countOutcome(
      first.map((e) => e.row),
      'Error',
    )}`,
  );
  check('every key is allowed to execute exactly once', executedOnce, keys.length);
  check(
    'all the other requests are told it is in progress',
    waiting,
    keys.length * (callersPerKey - 1),
  );
  check(
    'no request fails with a duplicate error',
    countOutcome(
      first.map((e) => e.row),
      'Error',
    ),
    0,
  );

  await Promise.all(keys.map((key) => completeIdempotent(pool, key)));

  const replays = await Promise.all(
    keys.flatMap((key) =>
      Array.from({ length: callersPerKey }, () =>
        beginIdempotent(pool, key, IDEMPOTENCY_HASH).then((row) => ({ key, row })),
      ),
    ),
  );
  check(
    'once completed, every retry replays',
    replays.filter((e) => e.row.Outcome === 'Replay').length,
    keys.length * callersPerKey,
  );
  check(
    'every replay carries the exact response stored for its key',
    replays.every((e) => e.row.HttpStatus === 201 && e.row.ResponseBody === `{"key":"${e.key}"}`),
    true,
  );

  const mismatches = await Promise.all(
    keys.map((key) => beginIdempotent(pool, key, 'b'.repeat(64))),
  );
  check(
    'the same key with another body is always a mismatch',
    countOutcome(mismatches, 'Mismatch'),
    keys.length,
  );

  const rows = await pool
    .request()
    .input('Scope', sql.NVarChar(64), IDEMPOTENCY_SCOPE)
    .query<{ Rows: number }>(
      'SELECT Rows = COUNT(*) FROM dbo.IdempotentRequests WHERE Scope = @Scope;',
    );
  check('only one row exists per key', rows.recordset[0]?.Rows, keys.length);
}

async function scalar(pool: sql.ConnectionPool, query: string): Promise<number> {
  const result = await pool.request().query<{ Value: number }>(query);
  return result.recordset[0]?.Value ?? -1;
}

// Resultado de una ejecución del job de purga: 'error N' si falló, que en esta prueba nunca debe ocurrir
async function runPurgeJob(pool: sql.ConnectionPool): Promise<string> {
  try {
    const result = await pool
      .request()
      .output('Outcome', sql.VarChar(10))
      .execute('dbo.SP_Jobs_PurgeExpired');
    return String(result.output['Outcome']);
  } catch (error) {
    return `error ${(error as { number?: number }).number ?? '?'}`;
  }
}

// SQL Server libera el bloqueo de una conexión cerrada de forma asíncrona: durante un instante el job aún puede responder
// Skipped. Solo ese resultado se reintenta, y hasta un plazo: si el bloqueo nunca se libera, la comprobación sigue fallando
async function runPurgeJobOnceFree(pool: sql.ConnectionPool, deadline: number): Promise<string> {
  const outcome = await runPurgeJob(pool);
  if (outcome !== 'Skipped' || Date.now() >= deadline) return outcome;
  await sleep(LOCK_RETRY_MS);
  return runPurgeJobOnceFree(pool, deadline);
}

// El bloqueo de ejecución única: mientras otra conexión sostiene el del job, la llamada responde Skipped sin esperar; los demás
// jobs no se ven afectados; y si la conexión que lo sostenía muere sin soltarlo, SQL Server lo libera
async function jobLock(pool: sql.ConnectionPool, settings: sql.config): Promise<void> {
  console.log('\nthe job lock is held by another connection');
  const take =
    "DECLARE @r INT; EXEC @r = sys.sp_getapplock @Resource = N'Job:PurgeExpired', @LockMode = N'Exclusive', @LockOwner = N'Session', @LockTimeout = 0; IF @r < 0 THROW 50000, 'The test could not take the lock', 1;";
  const holder = await new sql.ConnectionPool({ ...settings, pool: { min: 1, max: 1 } }).connect();
  try {
    await holder.request().batch(take);
    check(
      'a run while the lock is held is skipped without waiting',
      await runPurgeJob(pool),
      'Skipped',
    );

    const reconcile = await pool
      .request()
      .output('Outcome', sql.VarChar(10))
      .execute('dbo.SP_Jobs_ReconcileAmounts');
    check('another job is not blocked by it', String(reconcile.output['Outcome']), 'Ran');

    await holder
      .request()
      .batch(
        "EXEC sys.sp_releaseapplock @Resource = N'Job:PurgeExpired', @LockOwner = N'Session';",
      );
    check('once the lock is released the job runs', await runPurgeJob(pool), 'Ran');

    await holder.request().batch(take);
    check('the lock is taken again', await runPurgeJob(pool), 'Skipped');
  } finally {
    // Cerrar la conexión SIN soltar el bloqueo: es lo que hace un proceso que muere
    await holder.close();
  }
  check(
    'the lock of a connection that died is released by SQL Server',
    await runPurgeJobOnceFree(pool, Date.now() + LOCK_RELEASE_TIMEOUT_MS),
    'Ran',
  );
}

// Un escritor con una fila bloqueada no hace esperar a quien lee. Con READ_COMMITTED_SNAPSHOT el lector ve la última versión
// confirmada; con el aislamiento por bloqueos esperaría a que el escritor termine, y un panel de control o el catálogo se
// quedarían colgados detrás de cualquier transacción larga. El lector tiene un tiempo límite corto para que la falla sea clara.
async function readersDoNotWaitForWriters(
  pool: sql.ConnectionPool,
  settings: sql.config,
): Promise<void> {
  console.log('\nreaders do not wait for writers');
  const enabled = await scalar(
    pool,
    'SELECT Value = CAST(is_read_committed_snapshot_on AS INT) FROM sys.databases WHERE name = DB_NAME()',
  );
  check('READ_COMMITTED_SNAPSHOT is on', enabled, 1);

  const [variant] = await createVariants(pool, 'snapshot', [5]);
  const writer = await new sql.ConnectionPool({ ...settings, pool: { min: 1, max: 1 } }).connect();
  const reader = await new sql.ConnectionPool({
    ...settings,
    requestTimeout: 3000,
    pool: { min: 1, max: 1 },
  }).connect();
  const transaction = new sql.Transaction(writer);
  try {
    await transaction.begin();
    await new sql.Request(transaction)
      .input('id', sql.Int, variant)
      .batch('UPDATE dbo.Variants SET Price = 99.00 WHERE IDVariant = @id;');

    const outcome = await reader
      .request()
      .input('id', sql.Int, variant)
      .query<{ Price: number }>('SELECT Price FROM dbo.Variants WHERE IDVariant = @id;')
      .then((result) => result.recordset[0]?.Price ?? -1)
      .catch(() => 'the reader waited for the writer');
    check('a reader gets the last committed price while a writer holds the row', outcome, 10);

    const search = await reader
      .request()
      .input('Name', sql.NVarChar(150), 'Concurrency snapshot')
      .query<{ MinPrice: string }>(
        `SELECT MinPrice = CAST(MIN(v.Price) AS VARCHAR(20))
         FROM dbo.Products AS p JOIN dbo.Variants AS v ON v.IDProduct = p.IDProduct
         WHERE p.Name LIKE @Name + N'%' AND p.IsActive = 1 AND v.IsActive = 1;`,
      )
      .then((result) => result.recordset[0]?.MinPrice ?? 'no row')
      .catch(() => 'the catalogue waited for the writer');
    check('the catalogue answers while a writer holds a variant', search, '10.00');
  } finally {
    await transaction.rollback().catch(() => undefined);
    await writer.close();
    await reader.close();
  }
}

async function main(): Promise<number> {
  const envFile = join(ROOT, '.env');
  if (existsSync(envFile)) process.loadEnvFile(envFile);
  const config = loadConfig(process.env);

  const settings: sql.config = {
    server: config.host,
    port: config.port,
    user: config.user,
    password: config.password,
    database: config.database,
    options: { trustServerCertificate: true, encrypt: true },
    requestTimeout: 60_000,
    pool: { min: 1, max: MAX_CONNECTIONS },
  };
  const pool = await new sql.ConnectionPool(settings).connect();

  try {
    console.log(`Concurrency checks in ${config.database} on ${config.host}:${config.port}.`);
    await cleanUp(pool);
    await createAdmin(pool);
    const scenarios = [
      () => ledgerEntries(pool),
      () => idempotencyRace(pool),

      () => jobLock(pool, settings),
      () => readersDoNotWaitForWriters(pool, settings),
    ];
    await inSequence(scenarios, (scenario) => scenario());
  } finally {
    await cleanUp(pool).catch((error: unknown) => {
      console.error(
        'Could not remove the test data:',
        error instanceof Error ? error.message : error,
      );
    });
    await pool.close();
  }

  if (failures.length > 0) {
    console.error(`\n${failures.length} check(s) failed: ${failures.join('; ')}`);
    return 1;
  }
  console.log('\nAll concurrency guarantees hold.');
  return 0;
}

try {
  process.exitCode = await main();
} catch (error) {
  console.error(error instanceof Error ? error.message : error);
  process.exitCode = 2;
}
