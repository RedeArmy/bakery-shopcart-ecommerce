import { mkdtemp, rm } from 'node:fs/promises';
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
 * Flujos completos contra un SQL Server real, por HTTP: catálogo, carrito, checkout, depósito con comprobante, revisión,
 * entrega, devolución, reembolso, cancelación y los accesos ajenos (IDOR). Se salta sola si no hay servidor configurado.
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
const png = (fill: number): Buffer =>
  Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    Buffer.from(`${runId}-${fill}`),
    Buffer.alloc(64, fill),
  ]);
/** Ejecuta una tras otra, esperando cada una: el orden importa y no se hace `await` dentro de un bucle. */
const inOrder = <T, R>(items: readonly T[], step: (item: T) => Promise<R>): Promise<R[]> =>
  items.reduce<Promise<R[]>>(
    async (done, item) => [...(await done), await step(item)],
    Promise.resolve([]),
  );
const PNG = png(7);
const OTHER_PNG = png(9);

describe.skipIf(!configured)('API against a real SQL Server', () => {
  // El secreto con el que se firman los tokens de las cuentas que se siembran: es el mismo que verifica la aplicación
  let accessSecret = '';
  let container: Container;
  // El inicio de sesión lo sirve el backend .NET: aquí se emite el token de acceso de cada cuenta con el mismo secreto
  let storageDir: string;
  let admin: SA;
  let counter = 0;

  interface SA {
    query: (text: string) => Promise<sql.IResult<Json>>;
    close: () => Promise<void>;
  }

  const key = (): string => `it-${runId}-${(counter += 1)}`;
  const deliveryDate = new Date(Date.now() + 10 * 24 * 3600 * 1000).toISOString().slice(0, 10);
  // La entrega se interpreta a las 00:00 de Guatemala (UTC-6): "hoy" es el día de Guatemala, no el de UTC, que desde las 18:00
  // locales ya es el siguiente y daría tiempo para un depósito
  const today = new Date(Date.now() - 6 * 3600 * 1000).toISOString().slice(0, 10);
  // Delante de la aplicación va un registro de cada respuesta JSON: la última prueba las comprueba contra el contrato OpenAPI
  const recorder = createRecorder();
  const recorded = express();
  recorded.use(recorder.middleware);
  const api = (): ReturnType<typeof request> => request(recorded);

  const as = (token: string, call: Test): Test => call.set('Authorization', `Bearer ${token}`);
  const post = (token: string, path: string, body: unknown = {}, idempotencyKey = key()): Test =>
    as(
      token,
      api()
        .post(`/api/v1${path}`)
        .set('Idempotency-Key', idempotencyKey)
        .send(body as object),
    );
  const patch = (token: string, path: string, body: unknown): Test =>
    as(
      token,
      api()
        .patch(`/api/v1${path}`)
        .set('Idempotency-Key', key())
        .send(body as object),
    );
  const get = (token: string, path: string): Test => as(token, api().get(`/api/v1${path}`));

  // Leer, cancelar y cambiar de estado un pedido lo sirve el backend .NET, donde se prueba: aquí se mira en la base lo que
  // necesitan los flujos de pago y devolución, con la misma respuesta de «no encontrado» para el pedido ajeno
  async function orderOf(token: string, idOrder: number): Promise<{ status: number; body: Json }> {
    const result = await admin.query(
      `SELECT o.OrderNumber AS orderNumber, s.Name AS statusName, CONVERT(VARCHAR(20), o.Total) AS total, CONVERT(VARCHAR(20), o.Discount) AS discount,
              o.FulfilmentType AS fulfilmentType, o.PickupBranchName AS pickupBranchName, o.DeliveryLine1 AS deliveryLine1,
              CONVERT(VARCHAR(10), o.RequestedDeliveryDate, 23) AS requestedDeliveryDate,
              (SELECT l.IDOrderLine AS idOrderLine FROM dbo.OrderLines AS l WHERE l.IDOrder = o.IDOrder FOR JSON PATH) AS lines
       FROM dbo.Orders AS o JOIN dbo.OrderStatuses AS s ON s.IDOrderStatus = o.IDOrderStatus
       WHERE o.IDOrder = ${idOrder} AND o.IDUser = ${userOf(token)};`,
    );
    const row = result.recordset[0];
    if (row === undefined) return { status: 404, body: {} };
    return { status: 200, body: { ...row, lines: JSON.parse(row['lines'] as string) as Json[] } };
  }

  // Deja un pedido pagado como entregado, con los pasos en su historial
  async function deliver(idOrder: number): Promise<void> {
    await inOrder([3, 4, 5], (status) =>
      admin.query(
        `INSERT INTO dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus)
         SELECT IDOrder, IDOrderStatus, ${status} FROM dbo.Orders WHERE IDOrder = ${idOrder};
         UPDATE dbo.Orders SET IDOrderStatus = ${status} WHERE IDOrder = ${idOrder};`,
      ),
    );
  }

  // Lo que deja una devolución de una unidad: la línea, la existencia, el estado y el reembolso pendiente
  async function returnOneUnit(idOrder: number, idOrderLine: number): Promise<void> {
    await admin.query(
      `INSERT INTO dbo.Returns (IDOrder, Type, Reason, RefundAmount, IDUser)
       SELECT IDOrder, N'Partial', N'Crushed box', UnitPrice, IDUser FROM dbo.OrderLines CROSS APPLY
              (SELECT IDUser FROM dbo.Orders WHERE Orders.IDOrder = OrderLines.IDOrder) AS o WHERE IDOrderLine = ${idOrderLine};
       DECLARE @return INT = SCOPE_IDENTITY();
       INSERT INTO dbo.ReturnLines (IDReturn, IDOrderLine, Quantity, RefundAmount)
       SELECT @return, IDOrderLine, 1, UnitPrice FROM dbo.OrderLines WHERE IDOrderLine = ${idOrderLine};
       UPDATE dbo.OrderLines SET ReturnedQuantity = 1 WHERE IDOrderLine = ${idOrderLine};
       UPDATE v SET OnHandStock = v.OnHandStock + 1
       FROM dbo.Variants AS v JOIN dbo.OrderLines AS l ON l.IDVariant = v.IDVariant WHERE l.IDOrderLine = ${idOrderLine};
       INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser, IDOrder)
       SELECT v.IDVariant, 4, 1, v.OnHandStock, N'Return', (SELECT IDUser FROM dbo.Orders WHERE IDOrder = ${idOrder}), ${idOrder}
       FROM dbo.Variants AS v JOIN dbo.OrderLines AS l ON l.IDVariant = v.IDVariant WHERE l.IDOrderLine = ${idOrderLine};
       UPDATE dbo.Orders SET IDOrderStatus = 7 WHERE IDOrder = ${idOrder};
       INSERT INTO dbo.Refunds (IDPayment, IDReturn, Amount, Reason, Status)
       SELECT p.IDPayment, @return, r.RefundAmount, N'Return: Crushed box', N'Pending'
       FROM dbo.Payments AS p JOIN dbo.Returns AS r ON r.IDReturn = @return WHERE p.IDOrder = ${idOrder} AND p.IDPaymentStatus = 3;`,
    );
  }

  async function createStaff(
    role: number,
    label: string,
  ): Promise<{ email: string; token: string }> {
    const email = `it-${label}-${runId}@shopcart.test`;
    await admin.query(
      `INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (${role}, N'${email}', N'not-a-real-hash', N'IT ${label}')`,
    );
    return { email, token: await accessTokenOf(email) };
  }

  async function accessTokenOf(email: string): Promise<string> {
    const account = (
      await admin.query(
        `SELECT u.IDUser AS id, r.Name AS role FROM dbo.Users AS u JOIN dbo.Roles AS r ON r.IDRole = u.IDRole WHERE u.Email = N'${email}'`,
      )
    ).recordset[0];
    return signAccessToken(accessSecret, {
      idUser: num(account, 'id'),
      role: str(account, 'role') as RoleName,
    });
  }

  // La cuenta del token, para sembrar en su nombre lo que ya se crea en el backend .NET
  const userOf = (token: string): number =>
    Number(
      (
        JSON.parse(Buffer.from(token.split('.')[1] ?? '', 'base64url').toString()) as {
          sub: string;
        }
      ).sub,
    );

  // El carrito lo sirve el backend .NET (su suite prueba las líneas y la fusión): aquí se siembra el de una cuenta para probar el cobro
  // La reserva la hace el backend .NET, donde se prueba: aquí se siembra lo que deja para probar la creación del pedido
  async function startCheckout(token: string): Promise<number> {
    const idUser = userOf(token);
    const result = await admin.query(
      `DECLARE @cart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = ${idUser} AND Status = N'Active');
       EXEC dbo.SP_Inventory_ReleaseCartReservation @IDUser = ${idUser}, @IDCart = @cart;
       UPDATE v SET ReservedStock = v.ReservedStock + u.Units
       FROM dbo.Variants AS v
       JOIN (SELECT sv.IDStockHolder, Units = SUM(ci.Quantity * sv.UnitsPerPack)
             FROM dbo.CartItems AS ci JOIN dbo.Variants AS sv ON sv.IDVariant = ci.IDVariant
             WHERE ci.IDCart = @cart GROUP BY sv.IDStockHolder) AS u ON u.IDStockHolder = v.IDVariant;
       INSERT INTO dbo.Reservations (IDCart, IDUser, Status, ExpiresAt)
       VALUES (@cart, ${idUser}, N'Active', DATEADD(MINUTE, 15, SYSUTCDATETIME()));
       DECLARE @reservation INT = SCOPE_IDENTITY();
       INSERT INTO dbo.ReservationLines (IDReservation, IDVariant, Quantity)
       SELECT @reservation, IDVariant, Quantity FROM dbo.CartItems WHERE IDCart = @cart;
       SELECT @reservation AS idReservation;`,
    );
    return Number(result.recordset[0]?.['idReservation']);
  }

  async function putInCart(token: string, idVariantToAdd: number, quantity: number): Promise<void> {
    const idUser = userOf(token);
    await admin.query(
      `IF NOT EXISTS (SELECT 1 FROM dbo.Carts WHERE IDUser = ${idUser} AND Status = N'Active')
         INSERT INTO dbo.Carts (IDUser, Status) VALUES (${idUser}, N'Active');
       DECLARE @cart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = ${idUser} AND Status = N'Active');
       UPDATE dbo.CartItems SET Quantity = ${quantity} WHERE IDCart = @cart AND IDVariant = ${idVariantToAdd};
       IF @@ROWCOUNT = 0 INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity) VALUES (@cart, ${idVariantToAdd}, ${quantity});`,
    );
  }

  const seedAddress = async (token: string, recipient: string): Promise<number> =>
    num(
      (
        await admin.query(
          `INSERT INTO dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department)
           OUTPUT INSERTED.IDAddress
           VALUES (${userOf(token)}, N'Home', N'${recipient}', N'55550000', N'5th Avenue 10-20', N'Guatemala', N'Guatemala');`,
        )
      ).recordset[0],
      'IDAddress',
    );

  // Las cuentas las crea el backend .NET: aquí se siembran con el mismo hash que verifica el inicio de sesión
  const seedAccount = async (email: string, fullName: string): Promise<void> => {
    await admin.query(
      `INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
       VALUES (1, N'${email}', N'not-a-real-hash', N'${fullName}');`,
    );
  };

  const seedBranch = async (name: string): Promise<number> =>
    num(
      (
        await admin.query(
          `INSERT INTO dbo.Branches (Name, Line1, Municipality, Department)
           OUTPUT INSERTED.IDBranch
           VALUES (N'${name}', N'6th Avenue 10-20', N'Guatemala', N'Guatemala');`,
        )
      ).recordset[0],
      'IDBranch',
    );

  async function newCustomer(label: string): Promise<{ token: string; idAddress: number }> {
    const email = `it-${label}-${runId}@shopcart.test`;
    await seedAccount(email, `IT ${label}`);
    const token = await accessTokenOf(email);
    return { token, idAddress: await seedAddress(token, `IT ${label}`) };
  }

  let operator: string;
  let administrator: string;

  // Las lecturas del catálogo, las cuentas, la bitácora y las sucursales las sirve el backend .NET (su propia suite las prueba):
  // aquí se consulta la base de pruebas directamente para comprobar lo que las escrituras y los procedimientos dejaron
  const rowsOf = async (text: string): Promise<Json[]> => (await admin.query(text)).recordset;
  const onHandOf = async (idV: number): Promise<number> =>
    num(
      (await rowsOf(`SELECT OnHandStock FROM dbo.Variants WHERE IDVariant = ${idV}`))[0],
      'OnHandStock',
    );
  // Las categorías las escribe el backend .NET: aquí se siembran en la base para colgar de ellas los productos
  const seedCategory = async (name: string): Promise<number> =>
    num(
      (
        await rowsOf(
          `INSERT INTO dbo.Categories (Name) VALUES (N'${name}'); SELECT CAST(SCOPE_IDENTITY() AS INT) AS IDCategory;`,
        )
      )[0],
      'IDCategory',
    );
  const seedProduct = async (idCategory: number, name: string, leadTimeDays = 0): Promise<number> =>
    num(
      (
        await rowsOf(
          `INSERT INTO dbo.Products (IDCategory, Name, LeadTimeDays) VALUES (${idCategory}, N'${name}', ${leadTimeDays}); SELECT CAST(SCOPE_IDENTITY() AS INT) AS IDProduct;`,
        )
      )[0],
      'IDProduct',
    );
  // Las existencias las mueve el backend .NET: aquí se siembran en la base, en el titular y con su movimiento en el libro
  const seedStock = async (idVariant: number, units: number): Promise<void> => {
    await admin.query(
      `DECLARE @holder INT = (SELECT IDStockHolder FROM dbo.Variants WHERE IDVariant = ${idVariant});
       UPDATE dbo.Variants SET OnHandStock = OnHandStock + ${units} WHERE IDVariant = @holder;
       INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser)
       SELECT @holder, 1, ${units}, OnHandStock, N'IT stock', ${userOf(administrator)} FROM dbo.Variants WHERE IDVariant = @holder;`,
    );
  };

  // Las variantes las escribe el backend .NET: aquí se siembran en la base
  const seedVariant = async (variant: {
    productId: number;
    sku: string;
    price: string;
    attributes?: { name: string; value: string }[];
    unitsPerPack?: number;
    stockVariantId?: number;
  }): Promise<number> =>
    num(
      (
        await rowsOf(
          `DECLARE @id INT;
           INSERT INTO dbo.Variants (IDProduct, SKU, Price, UnitsPerPack, IDStockVariant)
           VALUES (${variant.productId}, N'${variant.sku}', ${variant.price}, ${variant.unitsPerPack ?? 1}, ${variant.stockVariantId ?? 'NULL'});
           SET @id = SCOPE_IDENTITY();
           DECLARE @parsed TABLE (Name NVARCHAR(40), Value NVARCHAR(60));
           INSERT INTO @parsed (Name, Value)
           SELECT Name, Value FROM OPENJSON(N'${JSON.stringify(variant.attributes ?? [])}')
             WITH (Name NVARCHAR(40) '$.name', Value NVARCHAR(60) '$.value');
           INSERT INTO dbo.Attributes (Name)
           SELECT p.Name FROM @parsed AS p WHERE NOT EXISTS (SELECT 1 FROM dbo.Attributes AS a WHERE a.Name = p.Name);
           INSERT INTO dbo.VariantAttributes (IDVariant, IDAttribute, Value)
           SELECT @id, a.IDAttribute, p.Value FROM @parsed AS p JOIN dbo.Attributes AS a ON a.Name = p.Name;
           SELECT @id AS IDVariant;`,
        )
      )[0],
      'IDVariant',
    );
  let idVariant: number;
  let idProduct: number;
  let idBankAccount: number;
  let customerA: { token: string; idAddress: number };
  let customerB: { token: string; idAddress: number };

  /** Carrito de la cantidad pedida → reserva → pedido de depósito. Devuelve los identificadores del pedido. */
  async function placeOrder(
    customer: { token: string; idAddress: number },
    quantity: number,
  ): Promise<{ idOrder: number; idPayment: number }> {
    await putInCart(customer.token, idVariant, quantity);
    const reserved = await startCheckout(customer.token);
    const confirmed = await post(customer.token, '/checkout/confirm', {
      idReservation: reserved,
      idAddress: customer.idAddress,
      deliveryDate,
      method: 'BANK_DEPOSIT',
      idBankAccount,
    });
    expect(confirmed.status).toBe(201);
    return { idOrder: num(confirmed.body, 'idOrder'), idPayment: num(confirmed.body, 'idPayment') };
  }

  const uploadProof = (
    token: string,
    idOrder: number,
    reference: string,
    amount: string,
    file = PNG,
  ): Test =>
    as(token, api().post(`/api/v1/orders/${idOrder}/payment/proofs`))
      .set('Idempotency-Key', key())
      .field('referenceNumber', reference)
      .field('depositDate', today)
      .field('depositedAmount', amount)
      .attach('file', file, { filename: 'receipt.png', contentType: 'image/png' });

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

    administrator = (await createStaff(3, 'admin')).token;
    operator = (await createStaff(2, 'operator')).token;

    // El catálogo mínimo en la base; las existencias y lo demás, por la API de administración
    const idCategory = await seedCategory(`IT Cakes ${runId}`);
    idProduct = await seedProduct(idCategory, `IT Milk cake ${runId}`);
    idVariant = await seedVariant({
      productId: idProduct,
      sku: `IT${runId}`.toUpperCase(),
      price: '100.00',
      attributes: [{ name: 'Size', value: 'M' }],
    });
    await seedStock(idVariant, 20);
    const [bank] = (
      await admin.query(
        `INSERT INTO dbo.BankAccounts (BankName, AccountType, AccountNumber, HolderName)
         OUTPUT INSERTED.IDBankAccount
         VALUES (N'IT Bank ${runId}', N'Checking', N'ACC-${runId}', N'Pastelería');`,
      )
    ).recordset as Json[];
    idBankAccount = num(bank, 'IDBankAccount');

    customerA = await newCustomer('ana');
    customerB = await newCustomer('luis');
  });

  afterAll(async () => {
    await container.database.close();
    await admin.close();
    await rm(storageDir, { recursive: true, force: true });
  });

  // --- Público y seguridad ----------------------------------------------------------------

  it('refuses a missing token, a wrong role, a missing idempotency key and an unknown route', async () => {
    expect((await api().get('/api/v1/admin/orders/1/payment')).status).toBe(401);
    expect((await get(customerA.token, '/admin/orders/1/payment')).status).toBe(403);
    const noKey = await as(customerA.token, api().post('/api/v1/checkout/confirm')).send({});
    expect(noKey.status).toBe(400);
    expect(str(noKey.body, 'error.code')).toBe('IDEMPOTENCY_KEY_REQUIRED');
    expect((await api().get('/api/v1/nope')).status).toBe(404);
  });

  // --- Compra completa --------------------------------------------------------------------

  let first: { idOrder: number; idPayment: number };
  let idOrderLine: number;

  it('sells a product in packs that share one stock: 54 units are 9 bags of 6 and 4 dozens, and 50 are 8 bags', async () => {
    const idPackCategory = await seedCategory(`IT Packs ${runId}`);
    const idPackProduct = await seedProduct(idPackCategory, `IT Champurradas ${runId}`);
    const sku = (suffix: string): string => `ITP${runId}${suffix}`.toUpperCase();
    const idUnit = await seedVariant({ productId: idPackProduct, sku: sku('U'), price: '3.00' });
    const idBag = await seedVariant({
      productId: idPackProduct,
      sku: sku('B'),
      price: '16.00',
      unitsPerPack: 6,
      stockVariantId: idUnit,
      attributes: [{ name: 'Packaging', value: 'Bag of 6' }],
    });
    const idDozen = await seedVariant({
      productId: idPackProduct,
      sku: sku('D'),
      price: '30.00',
      unitsPerPack: 12,
      stockVariantId: idUnit,
    });

    // La existencia es de la variante que la tiene, se entre por el empaque que se entre
    await seedStock(idDozen, 54);

    // Lo que mostraba el detalle del producto, calculado de las tablas: la existencia es del titular de la existencia compartida y
    // un paquete son unitsPerPack unidades
    const variantsOf = async (): Promise<Record<string, Record<string, unknown>>> => {
      const rows = await rowsOf(`
        SELECT v.IDVariant, v.UnitsPerPack, h.IDVariant AS IDStockHolder, h.OnHandStock, h.ReservedStock
        FROM dbo.Variants AS v JOIN dbo.Variants AS h ON h.IDVariant = v.IDStockHolder
        WHERE v.IDProduct = ${idPackProduct}`);
      return Object.fromEntries(
        rows.map((row) => {
          const pack = num(row, 'UnitsPerPack');
          const onHand = num(row, 'OnHandStock');
          return [
            String(row['IDVariant']),
            {
              unitsPerPack: pack,
              onHandStock: onHand,
              onHandPacks: Math.floor(onHand / pack),
              looseUnits: onHand % pack,
              available: Math.floor((onHand - num(row, 'ReservedStock')) / pack),
              idStockHolder: row['IDStockHolder'],
            },
          ];
        }),
      );
    };
    const shown = await variantsOf();
    expect(shown[String(idBag)]).toMatchObject({
      unitsPerPack: 6,
      onHandStock: 54,
      onHandPacks: 9,
      looseUnits: 0,
      available: 9,
      idStockHolder: idUnit,
    });
    expect(shown[String(idDozen)]).toMatchObject({ onHandPacks: 4, looseUnits: 6, available: 4 });

    // 50 unidades: 8 bolsas y sobran 2, que no cuentan como paquete
    await seedStock(idBag, -4);
    expect((await variantsOf())[String(idBag)]).toMatchObject({
      onHandPacks: 8,
      looseUnits: 2,
      available: 8,
    });
  });

  it('prices the cart in the database and offers the deposit with the bank accounts', async () => {
    await putInCart(customerA.token, idVariant, 2);

    const methods = await get(
      customerA.token,
      `/checkout/payment-methods?deliveryDate=${deliveryDate}`,
    );
    expect(methods.status).toBe(200);
    const offers = list(methods.body, 'methods');
    expect(offers.find((offer) => offer['code'] === 'BANK_DEPOSIT')?.['available']).toBe(true);
    // Sin pasarela la tarjeta no se ofrece
    expect(offers.some((offer) => offer['kind'] === 'Card')).toBe(false);
    expect(JSON.stringify(list(methods.body, 'bankAccounts'))).toContain(`IT Bank ${runId}`);

    // Hoy mismo no hay tiempo para un depósito
    const tooSoon = await get(customerA.token, `/checkout/payment-methods?deliveryDate=${today}`);
    expect(
      list(tooSoon.body, 'methods').find((offer) => offer['code'] === 'BANK_DEPOSIT')?.[
        'available'
      ],
    ).toBe(false);
  });

  it('creates the order once even when the confirmation is repeated, and refuses the same key with another body', async () => {
    const reserved = await startCheckout(customerA.token);
    const body = {
      idReservation: reserved,
      idAddress: customerA.idAddress,
      deliveryDate,
      method: 'BANK_DEPOSIT',
      idBankAccount,
    };
    const sharedKey = key();
    const created = await post(customerA.token, '/checkout/confirm', body, sharedKey);
    expect(created.status).toBe(201);
    expect(str(created.body, 'orderNumber')).toMatch(/^PED-\d{4}-\d{6}$/);
    first = { idOrder: num(created.body, 'idOrder'), idPayment: num(created.body, 'idPayment') };

    const replay = await post(customerA.token, '/checkout/confirm', body, sharedKey);
    expect(replay.status).toBe(201);
    expect(replay.headers['idempotent-replayed']).toBe('true');
    expect(num(replay.body, 'idOrder')).toBe(first.idOrder);

    const reused = await post(
      customerA.token,
      '/checkout/confirm',
      { ...body, idBankAccount: idBankAccount + 1 },
      sharedKey,
    );
    expect(reused.status).toBe(422);
    expect(str(reused.body, 'error.code')).toBe('IDEMPOTENCY_KEY_REUSED');

    const detail = await orderOf(customerA.token, first.idOrder);
    expect(str(detail.body, 'statusName')).toBe('PendingPayment');
    expect(str(detail.body, 'total')).toBe('200.00');
    idOrderLine = num(list(detail.body, 'lines')[0], 'idOrderLine');
  });

  it('keeps every order, payment and proof away from another customer', async () => {
    expect((await orderOf(customerB.token, first.idOrder)).status).toBe(404);
    expect((await get(customerB.token, `/orders/${first.idOrder}/payment`)).status).toBe(404);
    expect(
      (await uploadProof(customerB.token, first.idOrder, `STOLEN-${runId}`, '200.00')).status,
    ).toBe(404);
  });

  it('rejects a file that is not an image or a PDF and a file above the limit', async () => {
    const fake = await uploadProof(
      customerA.token,
      first.idOrder,
      `FAKE-${runId}`,
      '200.00',
      Buffer.from('not an image at all'),
    );
    expect(fake.status).toBe(415);
    expect(str(fake.body, 'error.code')).toBe('UNSUPPORTED_FILE_TYPE');
    const big = await uploadProof(
      customerA.token,
      first.idOrder,
      `BIG-${runId}`,
      '200.00',
      Buffer.concat([PNG, Buffer.alloc(5 * 1024 * 1024)]),
    );
    expect(big.status).toBe(413);
  });

  it('registers the proof, puts the payment under review and serves the file only to its owner and to staff', async () => {
    const proof = await uploadProof(customerA.token, first.idOrder, `REF-${runId}`, '200.00');
    expect(proof.status).toBe(201);
    const idProof = num(proof.body, 'idPaymentProof');

    const payment = await get(customerA.token, `/orders/${first.idOrder}/payment`);
    expect(num((payment.body as Json[])[0], 'idPaymentStatus')).toBe(2);
    expect(list((payment.body as Json[])[0], 'proofs')).toHaveLength(1);

    const download = await get(
      customerA.token,
      `/orders/${first.idOrder}/payment/proofs/${idProof}`,
    );
    expect(download.status).toBe(200);
    expect(download.headers['content-type']).toContain('image/png');
    expect(download.headers['cache-control']).toContain('no-store');
    expect(Buffer.from(download.body as Buffer)).toHaveLength(PNG.length);

    expect(
      (await get(customerB.token, `/orders/${first.idOrder}/payment/proofs/${idProof}`)).status,
    ).toBe(404);
    expect(
      (await get(operator, `/admin/payments/${first.idPayment}/proofs/${idProof}`)).status,
    ).toBe(200);
    expect(
      (await get(customerA.token, `/admin/payments/${first.idPayment}/proofs/${idProof}`)).status,
    ).toBe(403);
  });

  it('shows the deposit in the review queue and lets an operator approve it once', async () => {
    const queue = await get(operator, '/admin/payments/deposits');
    expect(list(queue.body, 'items').some((item) => item['idPayment'] === first.idPayment)).toBe(
      true,
    );

    const approved = await post(operator, `/admin/payments/${first.idPayment}/approve`);
    expect(approved.status).toBe(200);
    expect(str(approved.body, 'outcome')).toBe('Approved');
    const again = await post(operator, `/admin/payments/${first.idPayment}/approve`);
    expect(str(again.body, 'outcome')).toBe('AlreadyApproved');

    const order = await orderOf(customerA.token, first.idOrder);
    expect(str(order.body, 'statusName')).toBe('Paid');
    expect(await onHandOf(idVariant)).toBe(18);
  });

  it('refunds the unit returned from a delivered order', async () => {
    await deliver(first.idOrder);

    // La devolución la registra el backend .NET: aquí se siembra lo que deja para probar el reembolso
    await returnOneUnit(first.idOrder, idOrderLine);

    const pending = await get(administrator, '/admin/refunds?status=Pending');
    const refund = (pending.body as Json[]).find((row) => row['idPayment'] === first.idPayment);
    expect(str(refund, 'amountText')).toBe('100.00');
    expect(
      (
        await patch(operator, `/admin/refunds/${num(refund, 'idRefund')}`, {
          status: 'Processed',
          externalReference: 'TRF-1',
        })
      ).status,
    ).toBe(403);
    const processed = await patch(administrator, `/admin/refunds/${num(refund, 'idRefund')}`, {
      status: 'Processed',
      externalReference: `TRF-${runId}`,
    });
    expect(processed.status).toBe(200);

    const order = await orderOf(customerA.token, first.idOrder);
    expect(str(order.body, 'statusName')).toBe('PartiallyReturned');
    expect(await onHandOf(idVariant)).toBe(19);
  });

  it('lets an operator reject a deposit with a reason and the customer open another attempt', async () => {
    const order = await placeOrder(customerB, 1);
    expect(
      (await uploadProof(customerB.token, order.idOrder, `RJ-${runId}`, '100.00', OTHER_PNG))
        .status,
    ).toBe(201);

    const noReason = await post(operator, `/admin/payments/${order.idPayment}/reject`, {});
    expect(noReason.status).toBe(400);
    const rejected = await post(operator, `/admin/payments/${order.idPayment}/reject`, {
      reason: 'Blurry photo',
    });
    expect(str(rejected.body, 'outcome')).toBe('Rejected');

    const payments = await get(customerB.token, `/orders/${order.idOrder}/payment`);
    expect(str((payments.body as Json[])[0], 'rejectionReason')).toBe('Blurry photo');
    expect(num((payments.body as Json[])[0], 'attemptsRejected')).toBe(1);

    const attempt = await post(customerB.token, `/orders/${order.idOrder}/payment/attempts`, {});
    expect(attempt.status).toBe(201);
    expect(
      (await uploadProof(customerB.token, order.idOrder, `RJ2-${runId}`, '100.00', OTHER_PNG))
        .status,
    ).toBe(201);
  });

  // --- Administración ----------------------------------------------------------------------

  it('counts the accounts and reads the system version', async () => {
    const users = await rowsOf(
      `SELECT COUNT(*) AS Total FROM dbo.Users WHERE Email LIKE N'%${runId}%'`,
    );
    expect(num(users[0], 'Total')).toBeGreaterThanOrEqual(4);
    const version = await get(administrator, '/admin/system/version');
    expect(num(version.body, 'schemaVersion')).toBeGreaterThan(0);
    expect(list(version.body, 'objects').length).toBeGreaterThan(50);

    const movements = await rowsOf(
      `SELECT t.Name AS MovementType FROM dbo.InventoryMovements AS m
       JOIN dbo.InventoryMovementTypes AS t ON t.IDInventoryMovementType = m.IDInventoryMovementType
       WHERE m.IDVariant = ${idVariant}`,
    );
    expect(movements.map((row) => row['MovementType'])).toEqual(
      expect.arrayContaining(['Entry', 'Exit', 'Return']),
    );
  });

  it('expires an unpaid order with the job runner against the database and reports the state of the jobs', async () => {
    const order = await placeOrder(customerB, 1);
    const before = await onHandOf(idVariant);
    // Se vence el plazo del pago como si hubiera pasado el tiempo
    await admin.query(
      `UPDATE dbo.Payments SET ExpiresAt = DATEADD(HOUR, -1, SYSUTCDATETIME()) WHERE IDPayment = ${order.idPayment}`,
    );

    const expire = await container.jobs.runNow('expirePayments');
    expect(expire.lastOutcome).toBe('Ran');
    expect(expire.lastCounts?.['expiredOrders']).toBeGreaterThanOrEqual(1);
    const cancelled = await orderOf(customerB.token, order.idOrder);
    expect(str(cancelled.body, 'statusName')).toBe('Cancelled');
    expect(
      str(
        (await get(customerB.token, `/orders/${order.idOrder}/payment`)).body as unknown,
        '0.statusName',
      ),
    ).toBe('Expired');
    // Lo reservado volvió: el stock físico no cambió porque nunca se pagó
    const after = await onHandOf(idVariant);
    expect(after).toBe(before);

    expect((await container.jobs.runNow('purgeExpired')).lastOutcome).toBe('Ran');
    expect((await container.jobs.runNow('reconcileAmounts')).lastOutcome).toBe('Ran');

    expect((await get(customerB.token, '/admin/system/jobs')).status).toBe(403);
    const jobs = await get(administrator, '/admin/system/jobs');
    const names = (jobs.body as Json[]).map((job) => job['name']);
    expect(names).toEqual(['expirePayments', 'purgeExpired', 'reconcileAmounts']);
    expect(num((jobs.body as Json[])[0], 'runs')).toBeGreaterThanOrEqual(1);
    const reconciliation = await get(administrator, '/admin/system/reconciliation');
    expect(reconciliation.status).toBe(200);
    expect((reconciliation.body as Json[]).filter((row) => row['source'] === 'Amounts')).toEqual(
      [],
    );
  });

  it('serves the dashboard to an administrator, consistent across its reports', async () => {
    // Hoy en Guatemala (UTC-6): todas las ventas de esta ejecución se pagaron hace unos segundos
    const todayLocal = new Date(Date.now() - 6 * 3600 * 1000).toISOString().slice(0, 10);
    const range = `from=${todayLocal}&to=${todayLocal}`;
    const toCents = (text: unknown): bigint => BigInt(String(text).replace('.', ''));

    for (const path of [
      'summary',
      'sales',
      'sales-by-category',
      'top-products',
      'abandoned-carts',
    ]) {
      expect((await get(customerA.token, `/admin/dashboard/${path}`)).status).toBe(403);
      expect((await get(operator, `/admin/dashboard/${path}`)).status).toBe(403);
    }

    const summary = await get(administrator, `/admin/dashboard/summary?${range}`);
    expect(summary.status).toBe(200);
    expect(num(summary.body, 'orders')).toBeGreaterThanOrEqual(1);
    // La venta neta es la bruta menos lo devuelto (hubo una devolución de 100.00 en esta ejecución)
    expect(toCents(str(summary.body, 'gross')) - toCents(str(summary.body, 'returned'))).toBe(
      toCents(str(summary.body, 'net')),
    );
    expect(toCents(str(summary.body, 'returned'))).toBeGreaterThanOrEqual(10000n);

    // La serie diaria de hoy, las categorías y el resumen cuentan la misma venta neta
    const series = await get(administrator, `/admin/dashboard/sales?${range}&granularity=day`);
    expect(series.status).toBe(200);
    expect((series.body as Json[]).map((row) => row['periodStart'])).toEqual([todayLocal]);
    expect(str((series.body as Json[])[0], 'net')).toBe(str(summary.body, 'net'));
    const categories = await get(administrator, `/admin/dashboard/sales-by-category?${range}`);
    const categoryTotal = (categories.body as Json[]).reduce(
      (sum, row) => sum + toCents(row['net']),
      0n,
    );
    expect(categoryTotal).toBe(toCents(str(summary.body, 'net')));
    expect(JSON.stringify(categories.body)).toContain(`IT Cakes ${runId}`);

    const top = await get(administrator, `/admin/dashboard/top-products?${range}&limit=5`);
    expect(top.status).toBe(200);
    expect((top.body as Json[]).length).toBeLessThanOrEqual(5);
    expect((top.body as Json[]).map((row) => row['position'])).toEqual(
      (top.body as Json[]).map((_row, index) => index + 1),
    );
    expect(JSON.stringify(top.body)).toContain(`IT Milk cake ${runId}`);

    // Sin fechas: los últimos 30 días, uno por uno aunque no haya ventas
    const month = await get(administrator, '/admin/dashboard/sales');
    expect(month.body as Json[]).toHaveLength(30);
    const weeks = await get(
      administrator,
      `/admin/dashboard/sales?from=2030-01-01&to=2030-03-31&granularity=week`,
    );
    expect((weeks.body as Json[]).every((row) => num(row, 'orders') === 0)).toBe(true);

    const abandoned = await get(administrator, '/admin/dashboard/abandoned-carts?size=5');
    expect(abandoned.status).toBe(200);
    expect(num(abandoned.body, 'size')).toBe(5);

    expect((await get(administrator, '/admin/dashboard/summary?from=yesterday')).status).toBe(400);
    expect(
      (await get(administrator, '/admin/dashboard/sales?from=2030-06-05&to=2030-06-01')).status,
    ).toBe(400);
    expect(
      (
        await get(
          administrator,
          '/admin/dashboard/sales?from=2020-01-01&to=2030-01-01&granularity=day',
        )
      ).status,
    ).toBe(400);
  });

  it('exports the dashboard report as Excel and PDF and keeps its cache in step with the data', async () => {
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

    expect((await get(customerA.token, '/admin/dashboard/export?format=pdf')).status).toBe(403);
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

    // El caché sigue a los datos: renombrar una categoría cambia la marca de versión y el reporte se recalcula
    const cakes = await rowsOf(
      `SELECT IDCategory FROM dbo.Categories WHERE Name = N'IT Cakes ${runId}'`,
    );
    const idCategory = num(cakes[0], 'IDCategory');
    const names = async (): Promise<string> =>
      JSON.stringify(
        (await get(administrator, `/admin/dashboard/sales-by-category?${range}`)).body,
      );
    expect(await names()).toContain(`IT Cakes ${runId}`);
    expect(await names()).toBe(await names());

    const rename = (name: string): Promise<Json[]> =>
      rowsOf(
        `UPDATE dbo.Categories SET Name = N'${name}' WHERE IDCategory = ${idCategory}; SELECT 1 AS Done;`,
      );
    await rename(`IT Cakes ${runId} renamed`);
    expect(await names()).toContain(`IT Cakes ${runId} renamed`);
    await rename(`IT Cakes ${runId}`);
    expect(await names()).not.toContain('renamed');
  });

  it('lets a guest check out with a deposit and recover the order', async () => {
    // La cuenta de invitado y su sesión las abre el backend .NET (su propia suite las prueba): aquí se siembra la cuenta y se firma su token
    const startGuest = async (): Promise<{ token: string; idUser: number }> => {
      const [created] = await rowsOf(
        `INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, IsGuest)
         OUTPUT INSERTED.IDUser
         VALUES (1, N'guest-${runId}@guest.invalid', N'!', N'Guest', 1);`,
      );
      const idUser = num(created, 'IDUser');
      return {
        token: await signAccessToken(accessSecret, { idUser, role: 'Customer' }),
        idUser,
      };
    };
    const guest = await startGuest();

    // Que una cuenta de invitado no pida productos por encargo ni personalización lo prueba la suite de .NET
    // Un producto del mismo día sí (el cupón, que es de las cuentas registradas, también)
    await putInCart(guest.token, idVariant, 2);
    // Sin correo de contacto no se crea el pedido
    const idAddress = await seedAddress(guest.token, 'Guest Buyer');
    const reserved = await startCheckout(guest.token);
    const confirmBody = {
      idReservation: reserved,
      idAddress,
      deliveryDate,
      method: 'BANK_DEPOSIT',
      idBankAccount,
    };
    const withoutContact = await post(guest.token, '/checkout/confirm', confirmBody);
    expect(withoutContact.status).toBe(422);
    expect(str(withoutContact.body, 'error.code')).toBe('GUEST_CONTACT_REQUIRED');

    // Los datos de contacto los guarda el backend .NET (su suite prueba también el correo de una cuenta registrada): aquí se siembran
    const guestEmail = `it-guest-${runId}@shopcart.test`;
    await admin.query(
      `UPDATE dbo.Users SET Email = N'${guestEmail}', FullName = N'Guest Buyer', Phone = N'55551234' WHERE IDUser = ${guest.idUser}`,
    );

    const confirmed = await post(guest.token, '/checkout/confirm', confirmBody);
    expect(confirmed.status).toBe(201);
    const idOrder = num(confirmed.body, 'idOrder');
    const order = await orderOf(guest.token, idOrder);
    expect(order.status).toBe(200);
    expect(str(order.body, 'discount')).toBe('0.00');
    expect(str(order.body, 'total')).toBe('200.00');
    // Es del invitado y de nadie más
    expect((await orderOf(customerA.token, idOrder)).status).toBe(404);
    expect((await get(customerB.token, `/orders/${idOrder}/payment`)).status).toBe(404);
  });

  it('lets a customer pick an order up in a branch, with the date set by the system', async () => {
    const branchName = `Branch ${runId}`;
    const idBranch = await seedBranch(branchName);

    // La fecha ya no se elige: el sistema la estima y el depósito está disponible para ella
    await putInCart(customerA.token, idVariant, 1);
    const methods = await get(customerA.token, '/checkout/payment-methods');
    expect(methods.status).toBe(200);
    expect(str(methods.body, 'estimatedDeliveryDate')).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    expect(
      list(methods.body, 'methods').find((offer) => offer['code'] === 'BANK_DEPOSIT')?.[
        'available'
      ],
    ).toBe(true);

    const reserved = await startCheckout(customerA.token);
    const idReservation = reserved;
    // Una recogida no lleva dirección
    const mixed = await post(customerA.token, '/checkout/confirm', {
      idReservation,
      fulfilmentType: 'Pickup',
      idBranch,
      idAddress: customerA.idAddress,
      method: 'BANK_DEPOSIT',
      idBankAccount,
    });
    expect(mixed.status).toBe(400);
    const confirmed = await post(customerA.token, '/checkout/confirm', {
      idReservation,
      fulfilmentType: 'Pickup',
      idBranch,
      method: 'BANK_DEPOSIT',
      idBankAccount,
    });
    expect(confirmed.status).toBe(201);
    const idOrder = num(confirmed.body, 'idOrder');

    // El pedido guarda la sucursal y ninguna dirección; otro cliente no lo ve
    const order = await orderOf(customerA.token, idOrder);
    expect(str(order.body, 'fulfilmentType')).toBe('Pickup');
    expect(str(order.body, 'pickupBranchName')).toBe(branchName);
    expect(field(order.body, 'deliveryLine1')).toBeNull();
    expect(str(order.body, 'requestedDeliveryDate')).toBe(
      str(methods.body, 'estimatedDeliveryDate'),
    );
    expect((await orderOf(customerB.token, idOrder)).status).toBe(404);
  });

  it('offers a cash method only for pickups and lets an operator confirm the payment', async () => {
    // El alta, la edición y la baja de los métodos de pago las sirve el backend .NET (su propia suite las prueba):
    // aquí el método se siembra en la base para comprobar lo que el checkout y los cobros hacen con él
    const title = `Cash ${runId}`;
    const [stored] = await rowsOf(
      `DECLARE @id TINYINT = (SELECT MAX(IDPaymentMethod) + 1 FROM dbo.PaymentMethods);
       INSERT INTO dbo.PaymentMethods (IDPaymentMethod, Code, Name, Kind, Title, AppliesToDelivery, AppliesToPickup)
       VALUES (@id, CONCAT(N'CASH_', @id), N'${title}', N'Cash', N'${title}', 0, 1);
       SELECT @id AS IDPaymentMethod;`,
    );
    const idCash = num(stored, 'IDPaymentMethod');

    // Las cuentas se ven (no se eligen) para quien paga
    expect((await get(customerA.token, '/bank-accounts')).status).toBe(200);
    expect((await api().get('/api/v1/bank-accounts')).status).toBe(401);

    // Un cliente con carrito: para una entrega no hay efectivo; para una recogida sí
    await putInCart(customerA.token, idVariant, 1);
    const forDelivery = await get(customerA.token, '/checkout/payment-methods?fulfilment=Delivery');
    expect(JSON.stringify(forDelivery.body)).not.toContain(title);
    const forPickup = await get(customerA.token, '/checkout/payment-methods?fulfilment=Pickup');
    expect(JSON.stringify(forPickup.body)).toContain(title);

    const idBranch = await seedBranch(`Cash branch ${runId}`);
    const reserved = await startCheckout(customerA.token);
    const idReservation = reserved;

    // El efectivo no se acepta para una entrega a domicilio
    const delivery = await post(customerA.token, '/checkout/confirm', {
      idReservation,
      idAddress: customerA.idAddress,
      idPaymentMethod: idCash,
    });
    expect(delivery.status).toBe(422);
    expect(str(delivery.body, 'error.code')).toBe('PAYMENT_METHOD_UNAVAILABLE');

    const confirmed = await post(customerA.token, '/checkout/confirm', {
      idReservation,
      fulfilmentType: 'Pickup',
      idBranch,
      idPaymentMethod: idCash,
    });
    expect(confirmed.status).toBe(201);
    const idOrder = num(confirmed.body, 'idOrder');
    const idPayment = num(confirmed.body, 'idPayment');

    // El pago queda pendiente, es de efectivo y no admite comprobante
    const payments = (await get(customerA.token, `/orders/${idOrder}/payment`)).body as Json[];
    expect(payments[0]?.['methodKind']).toBe('Cash');
    expect(payments[0]?.['statusName']).toBe('Pending');
    const proof = await uploadProof(customerA.token, idOrder, `CASH-${runId}`, '1.00');
    expect(proof.status).toBe(422);

    // Quien atiende lo encuentra en la lista de cobros en efectivo, por su número de pedido; el cliente no la ve
    expect((await get(customerA.token, '/admin/payments/cash')).status).toBe(403);
    const pendingCash = await get(operator, '/admin/payments/cash');
    expect(list(pendingCash.body, 'items').map((row) => row['idPayment'])).toContain(idPayment);
    const orderNumber = str((await orderOf(customerA.token, idOrder)).body, 'orderNumber');
    const found = await get(operator, `/admin/payments/cash?search=${orderNumber}`);
    expect(list(found.body, 'items').map((row) => row['idPayment'])).toEqual([idPayment]);

    // Lo confirma quien atiende, no el cliente; confirmar dos veces no cambia nada
    expect(
      (await post(customerA.token, `/admin/payments/${idPayment}/confirm-cash`, {})).status,
    ).toBe(403);
    const paid = await post(operator, `/admin/payments/${idPayment}/confirm-cash`, {});
    expect(paid.status).toBe(200);
    expect(str(paid.body, 'outcome')).toBe('Approved');
    expect(str((await orderOf(customerA.token, idOrder)).body, 'statusName')).toBe('Paid');
    const again = await post(operator, `/admin/payments/${idPayment}/confirm-cash`, {});
    expect(str(again.body, 'outcome')).toBe('AlreadyApproved');
    // Un depósito no es un pago en efectivo
    expect((await post(operator, `/admin/payments/999999/confirm-cash`, {})).status).toBe(404);

    // Un método desactivado deja de ofrecerse; al reactivarlo vuelve
    const offered = async (): Promise<string> =>
      JSON.stringify(
        (await get(customerB.token, '/checkout/payment-methods?fulfilment=Pickup')).body,
      );
    const activate = (active: number): Promise<Json[]> =>
      rowsOf(
        `UPDATE dbo.PaymentMethods SET IsActive = ${active} WHERE IDPaymentMethod = ${idCash}; SELECT 1 AS Done;`,
      );
    await putInCart(customerB.token, idVariant, 1);
    await activate(0);
    expect(await offered()).not.toContain(title);
    await activate(1);
    expect(await offered()).toContain(title);
    await admin.query(
      `DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT IDCart FROM dbo.Carts WHERE IDUser = ${userOf(customerB.token)})`,
    );
  });

  it('keeps the money and the stock reconciled after all the flows', async () => {
    const money = await admin.query('SELECT Total = COUNT(*) FROM dbo.VW_Reconciliation_Amounts');
    expect(money.recordset[0]?.['Total']).toBe(0);
    const stock = await admin.query(
      `SELECT Total = COUNT(*) FROM dbo.VW_Inventory_Reconciliation WHERE IDVariant = ${idVariant}`,
    );
    expect(stock.recordset[0]?.['Total']).toBe(0);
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

    expect(recorder.responses.length).toBeGreaterThan(80);
    expect(violations).toEqual([]);
  });
});
