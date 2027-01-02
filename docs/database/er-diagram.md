# Entity-relationship diagram

Conventions: plural `PascalCase` tables, `ID<Entity>` keys (the foreign key uses the same name as the key it references), constraints prefixed `PK_ FK_ UQ_ CK_ DF_ IX_ UX_`, timestamps `DATETIME2(3)` in UTC named `…At`, money `DECIMAL(18,2)`, quantities `INT`. Never `FLOAT`, `REAL` or `MONEY`.

```mermaid
erDiagram
  Roles ||--o{ Users : has
  Users ||--o{ RefreshTokens : issues
  Users ||--o{ Addresses : registers
  Users ||--o{ Carts : owns
  Users ||--o{ Orders : places
  Branches ||--o{ Orders : "is the pickup point of"
  Categories ||--o{ Products : groups
  Categories ||--o{ Categories : "parent of"
  Products ||--o{ ProductImages : shows
  Products ||--o{ Variants : "is sold as"
  Attributes ||--o{ VariantAttributes : defines
  Variants ||--o{ VariantAttributes : describes
  Variants ||--o{ InventoryMovements : ledger
  InventoryMovementTypes ||--o{ InventoryMovements : classifies
  Carts ||--o{ CartItems : contains
  Variants ||--o{ CartItems : references
  Orders ||--o{ Reservations : holds
  Reservations ||--o{ ReservationLines : details
  Variants ||--o{ ReservationLines : reserves
  Coupons ||--o{ CouponUsages : records
  Coupons }o--o| Categories : "applies to"
  Categories ||--o{ OrderLines : "category frozen on the line"
  Orders ||--o{ OrderLines : contains
  Orders ||--o{ OrderStatusHistory : history
  OrderStatuses ||--o{ Orders : status
  OrderStatuses ||--o{ OrderStatusTransitions : source
  Orders ||--o{ Payments : "is paid with"
  PaymentMethods ||--o{ Payments : method
  PaymentStatuses ||--o{ Payments : status
  Payments ||--o| PaymentDeposits : "deposit detail"
  BankAccounts ||--o{ PaymentDeposits : destination
  Payments ||--o{ PaymentProofs : supports
  Payments ||--o{ PaymentStatusHistory : history
  Payments ||--o{ Refunds : originates
  Orders ||--o{ Returns : originates
  Returns ||--o{ ReturnLines : details
  OrderLines ||--o{ ReturnLines : returns
  Orders ||--o{ FinancialMovements : "money ledger"
  Users ||--o{ AuditLog : actor
  Users ||--o{ UserTokens : "receives links"
  Users ||--o{ IdempotentRequests : sends
  SchemaVersion ||--o{ ObjectVersions : records
```

## Migration order

| Migration | Content |
|---|---|
| `V0001` | `Roles`, `Users`, `RefreshTokens` |
| `V0002` | `Categories`, `Products`, `ProductImages`, `Attributes`, `Variants`, `VariantAttributes`, `Addresses` |
| `V0003` | `InventoryMovementTypes`, `InventoryMovements` |
| `V0004` | `Carts`, `CartItems`, `Coupons` |
| `V0005` | `OrderStatuses`, `OrderStatusTransitions`, `Orders`, `OrderLines`, `OrderStatusHistory`, `CouponUsages` and the deferred foreign keys (`InventoryMovements.IDOrder`, `Carts.IDCoupon`) |
| `V0006` | `Reservations`, `ReservationLines` |
| `V0007` | `PaymentMethods`, `PaymentStatuses`, `PaymentStatusTransitions`, `BankAccounts`, `Payments`, `PaymentStatusHistory`, `PaymentDeposits`, `PaymentProofs`, `ReceivedWebhooks`, `Returns`, `ReturnLines`, `Refunds`, `FinancialMovements` |
| `V0008` | `IdempotentRequests`, `AuditLog`, `Configuration`, `DdlHistory` (`SchemaVersion` and `ObjectVersions` are created by the runner) |
| `V0009` | Triggers (immutability, valid transitions, frozen amounts, DDL capture) and permissions |
| `V0011` | `UX_Reservations_OneActivePerCart`: a cart holds at most one active reservation without an order |
| `V0015` | `Branches`; `Orders.FulfilmentType`, `IDBranch`, `PickupBranchName`, `PickupBranchAddress` and `CK_Orders_Fulfilment` (a delivery has an address, a pickup has a branch); the delivery address columns become nullable |
| `V0016` | `Orders.DeliveryNotes`: the customer's optional instructions for the delivery |
| `V0017` | `PaymentMethods.Kind`, `Title`, `Description`, `AppliesToDelivery`, `AppliesToPickup`, `IsActive`: the methods an administrator maintains; `PaymentDeposits.IDBankAccount` allows NULL (the accounts are shown, not chosen) |
| `R*` | Functions, views and procedures with a version header |
| `S*` | Idempotent seeds |
| `V0019` | `Variants`: `UnitsPerPack`, `IDStockVariant`, `IDStockHolder` (packagings share one stock in units) |
| `V0075` | `RateLimitWindows`: the rate limit counters that the replicas share |
| `V0080` | `Outbox`: the notices waiting to be sent |
| `V0081` | `UserTokens` and `Users.EmailVerifiedAt`: password recovery and email verification |
| `V0082` | `ProductImages.AltText` and `StorageKey` |

## Key tables

```sql
-- V0002 · Variants: stock, price (VAT included) and the anti-oversell safety net
CREATE TABLE dbo.Variants (
  IDVariant     INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Variants PRIMARY KEY,
  IDProduct     INT NOT NULL CONSTRAINT FK_Variants_Products REFERENCES dbo.Products(IDProduct),
  SKU           NVARCHAR(40) NOT NULL CONSTRAINT UQ_Variants_SKU UNIQUE,
  Price         DECIMAL(18,2) NOT NULL CONSTRAINT CK_Variants_Price CHECK (Price > 0),   -- incluye IVA
  OnHandStock   INT NOT NULL CONSTRAINT DF_Variants_OnHand DEFAULT 0 CONSTRAINT CK_Variants_OnHand CHECK (OnHandStock >= 0),
  ReservedStock INT NOT NULL CONSTRAINT DF_Variants_Reserved DEFAULT 0 CONSTRAINT CK_Variants_Reserved CHECK (ReservedStock >= 0),
  IsActive      BIT NOT NULL CONSTRAINT DF_Variants_IsActive DEFAULT 1,
  RowVer        ROWVERSION,
  CONSTRAINT CK_Variants_ReservedVsOnHand CHECK (ReservedStock <= OnHandStock)           -- red de seguridad anti-sobreventa
);

-- V0019 · Packagings: several variants of a product draw from one stock measured in units (ADR-0031)
ALTER TABLE dbo.Variants ADD
  UnitsPerPack   INT NOT NULL CONSTRAINT DF_Variants_UnitsPerPack DEFAULT 1 CONSTRAINT CK_Variants_UnitsPerPack CHECK (UnitsPerPack BETWEEN 1 AND 1000),
  IDStockVariant INT NULL CONSTRAINT FK_Variants_StockVariant REFERENCES dbo.Variants(IDVariant),   -- who holds the stock; NULL: this one holds its own
  IDStockHolder  AS COALESCE(IDStockVariant, IDVariant) PERSISTED;                                  -- the join of every stock procedure
```

```sql
-- V0005 · Orders: frozen amounts and their internal coherence
CREATE TABLE dbo.Orders (
  IDOrder        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
  OrderNumber    NVARCHAR(20) NOT NULL CONSTRAINT UQ_Orders_OrderNumber UNIQUE,         -- PED-2026-000123: referencia del depósito
  IDUser         INT NOT NULL CONSTRAINT FK_Orders_Users REFERENCES dbo.Users(IDUser),
  IDOrderStatus  TINYINT NOT NULL CONSTRAINT FK_Orders_OrderStatuses REFERENCES dbo.OrderStatuses(IDOrderStatus),
  IDCoupon       INT NULL CONSTRAINT FK_Orders_Coupons REFERENCES dbo.Coupons(IDCoupon),
  RequestedDeliveryDate DATE NOT NULL,
  Subtotal       DECIMAL(18,2) NOT NULL CHECK (Subtotal >= 0),
  Discount       DECIMAL(18,2) NOT NULL CHECK (Discount >= 0),
  Shipping       DECIMAL(18,2) NOT NULL CHECK (Shipping >= 0),
  Total          DECIMAL(18,2) NOT NULL CHECK (Total >= 0),
  TaxableBase    DECIMAL(18,2) NOT NULL,
  Vat            DECIMAL(18,2) NOT NULL,
  CreatedAt      DATETIME2(3) NOT NULL DEFAULT SYSUTCDATETIME(),
  PaidAt         DATETIME2(3) NULL,
  CONSTRAINT CK_Orders_Total CHECK (Total = (CASE WHEN Subtotal - Discount < 0 THEN 0 ELSE Subtotal - Discount END) + Shipping),
  CONSTRAINT CK_Orders_Vat CHECK (TaxableBase + Vat = Total),
  CONSTRAINT CK_Orders_PaidAt CHECK (IDOrderStatus IN (1, 6) OR PaidAt IS NOT NULL)
);
```

```sql
-- V0007 · Payments: one open attempt and one approved payment per order, enforced in data
CREATE UNIQUE INDEX UX_Payments_OneOpenAttempt ON dbo.Payments (IDOrder) WHERE IDPaymentStatus IN (1, 2);
CREATE UNIQUE INDEX UX_Payments_OneApproved ON dbo.Payments (IDOrder) WHERE IDPaymentStatus = 3;
CREATE UNIQUE INDEX UX_Payments_ExternalReference ON dbo.Payments (ExternalReference) WHERE ExternalReference IS NOT NULL;
```

The complete DDL is in `db/migrations/V0001` to `V0009`, translated from the design (§7.2) with the names of the [glossary](../glossary.md). Seed configuration settings: `ReservationMinutes=15`, `DepositReservationHours=24`, `MinDepositHours=2`, `RejectionGraceHours=12`, `MaxDepositAttempts=3`, `AbandonedCartHours=24`, `ShippingCost=25.00`, `FreeShippingFrom=300.00`, `VatRate=12`, `IdempotencyKeyHours=24`, `MaxDeliveryDaysAhead=60`, `MaxOpenCashOrders=2`, `MaxCashOrderUnits=20`, `MaxCashDaysAhead=15`, `ClosedWeekdays=0`, `MaxOrdersPerDay=0`.

## Immutability and permissions

- `AuditLog`, `FinancialMovements`, `InventoryMovements`, `OrderStatusHistory` and `PaymentStatusHistory` are insert-only (`INSTEAD OF UPDATE, DELETE` triggers that raise 50422).
- `TR_Orders_AmountsImmutable`, `TR_OrderLines_PricesImmutable` and `TR_Payments_AmountImmutable` block changes to amounts; only `ReturnedQuantity` can change on a line.
- The application login `shopcart_app` is a member of `shopcart_reader` and `shopcart_writer`, whose table and column grants are added by migrations. `PaymentProofs` and `ReceivedWebhooks` are insert-only for it through permissions.

## Reference and seed values

### Audit log

| Column | Allowed values | Enforced by |
|---|---|---|
| `Action` | `Create`, `Update`, `Deactivate`, `StatusChange` | `CHECK` constraint on `AuditLog` |
| `Module` | `Products`, `Prices`, `Stock`, `Coupons`, `Orders`, `Payments` | Written only by `SP_Audit_Record` |

`Create` covers the creation of a product, price, stock entry, coupon, order or payment; `Update` a change to an existing one; `Deactivate` a soft deletion (nothing audited is deleted); `StatusChange` a transition of an order or a payment. `PreviousValue` and `NewValue` are JSON.

### Demo coupons (seed `S####`)

| Code | Rule | What it demonstrates |
|---|---|---|
| `WELCOME10` | 10 % off the whole cart, minimum purchase Q100.00, one use per customer | Percentage coupon, minimum and per-customer limit |
| `CAKES25` | Q25.00 off, only for the Pasteles category | Fixed-amount coupon limited to a category |
| `SOLDOUT` | Valid dates, a total usage limit of one | `COUPON_EXHAUSTED` once an order holds the only use ([demo data](../operations/demo-data.md)) |
| `EXPIRED` | End date in the past | `COUPON_EXPIRED` |

The codes are British English and are seed data; the category name stays in Spanish because catalogue content is Spanish data. A coupon that does not reach its minimum answers `COUPON_MINIMUM_NOT_MET`.

## Performance indexes

`IX_Orders_Status_CreatedAt`, `IX_Orders_User`, `IX_Orders_PaidAt`, `IX_InventoryMovements_Variant_CreatedAt`, `IX_Reservations_Expiry`, `IX_Payments_Status_Expiry`, `IX_FinancialMovements_Order`, `IX_AuditLog_Module_CreatedAt`, `IX_IdempotentRequests_Expiry`, `IX_PaymentProofs_Hash`. Pagination uses `OFFSET … FETCH` with deterministic `ORDER BY`; reports aggregate in SQL. The seed has about 60 products, 5 000 orders and 20 000 movements, and the execution plans of the three main reports are documented.
