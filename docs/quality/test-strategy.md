# Test strategy

| Type | What it covers |
|---|---|
| Unit | Money and rounding (shared half-even vectors), pricing, delivery window, webhook signature, file magic bytes; Vitest for Express and the frontend, xUnit for .NET |
| Architecture | Dependency rules of the .NET contexts and of the Express modules |
| **.NET acceptance (real SQL Server)** | Every migrated route through the real pipeline: the answer fulfils the OpenAPI schema, matches the procedure it replaced while that one is kept as a reference, and the application account has exactly the permissions it needs |
| **Concurrency** | .NET: last unit of stock, coupon limits, one payment resolved once, approval against expiry, job locks. SQL script: ledger entries, idempotency keys, the job lock and readers that do not wait for writers |
| **SQL unit (tSQLt)** | Functions, triggers, permissions, the remaining procedures and reconciliation ([sql-testing-tsqlt](sql-testing-tsqlt.md)) |
| Express integration | What Express still serves, against a real SQL Server, with every response checked against `openapi.yaml` |
| **IDOR** | Customer A asks for an order, cart, address or proof of B → 404, never 200 |
| **File security** | A renamed executable → 415; an oversized file → 413; a file already used → 422 |
| End to end (Playwright) | The whole stack in a real browser: catalogue, session, cart, staff screens, content security policy, dashboard |
| Reconciliation | `VW_Inventory_Reconciliation` and `VW_Reconciliation_Amounts` empty after the flows |

## Money guard rails

Property tests with `fast-check` (allocation sums, parts within one cent, `Base + Vat = Total`, round trips, refunds close exactly), golden values from the [worked example](../database/money-handling.md#worked-example-cent-by-cent), and half-even vectors shared by the SQL, TypeScript and C# tests.

## Where tests live

| Path | Content |
|---|---|
| `dotnet/tests` | Kernel, architecture and acceptance tests; `ShopCart.Host.Tests/ReferenceProcedures` keeps retired procedures for comparison |
| `backend/tests` | Unit and integration tests of Express, and the contract checker (`support/contract.ts`) |
| `frontend/tests` | Vitest and Playwright |
| `db/tests` | tSQLt classes, concurrency, benchmark and coverage scripts |
| `tools/scripts/tests` | Spelling, README and figure checks |

## Telemetry used by tests and operations

Both backends log JSON with redaction and carry the `requestId` into `AuditLog.IDCorrelation`.
