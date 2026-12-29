# 03 · Backend low-level design

There are two backends while the move of [ADR-0032](../adr/0032-move-the-backend-to-dotnet-and-out-of-the-database.md) lasts. nginx sends each migrated route to the .NET one and the rest of `/api/` to Express. New work goes in .NET.

## .NET backend (`dotnet/`)

The layout, the commands and each context are described in the [.NET README](../../dotnet/README.md); the decisions are in [ADR-0033](../adr/0033-dotnet-backend-architecture.md) and [ADR-0034](../adr/0034-api-versioning-and-openapi-documents.md).

- **Vertical slices.** One folder per feature inside each bounded context. A slice never depends on another slice.
- **Shared kernels.** `SharedKernel` (money, results, clock), `PersistenceKernel` (transaction, audit entry, job lock, cancellation of a pending order) and `WebKernel` (authentication, errors, idempotency, rate limit, expiry job).
- **Data access.** EF Core with hand-written mappings, and `SqlQuery`/`ExecuteSql` where a lock or a set-based update is needed. There are no EF migrations: the `V*` scripts own the schema.
- **Permissions.** The application login is a member of `shopcart_reader` and `shopcart_writer`; a context reads and writes only what a migration grants.
- **Lock order.** The order, then its payments by key, then the variants in ascending order.

## Express backend (`backend/`)

What is left: the system version, job state and reconciliation routes, the dashboard export, the health checks and three jobs. It reaches the database only through `executeProcedure` with typed parameters ([ADR-0002](../adr/0002-critical-rules-in-stored-procedures-and-checks.md)); `dependency-cruiser` checks the layers (`npm run arch:check`).

```
backend/src/
├─ main.ts, composition-root.ts
├─ shared-kernel/   # Money, rounding, Result, AppError, Clock
├─ platform/        # config, db, http, idempotency, rate-limit, logging, jobs, storage, security
└─ modules/
   ├─ audit/        # system version, job state, reconciliation
   └─ dashboard/    # export to Excel and PDF
```

## Errors

The body is always `{ "error": { "code", "message", "details", "requestId" } }`, in both backends. Business errors raised by a procedure with `THROW` 50400, 50404, 50409 or 50422 map to 400, 404, 409 and 422; a deadlock (1205) is retried. An unknown failure is a 500 that does not leak its message.

## Jobs

| Job | Runs in | Frequency | Lock | What it does |
|---|---|---|---|---|
| `UnpaidOrderExpiry` | .NET | `JOB_EXPIRE_SECONDS` | `Job:ExpirePayments` | Cancels the orders whose payment elapsed, each in its own transaction |
| `AbandonedReservationExpiry` | .NET | `JOB_EXPIRE_SECONDS` | `Job:ReleaseReservations` | Releases the holds of carts that never confirmed |
| `CardReconciliation` | .NET | `CARD_RECONCILE_SECONDS` | `Job:ReconcileCards` | Asks the provider about card payments that are not confirmed, four at a time; the failure of one does not stop the rest |
| `RefreshTokenPurge`, `CartRetentionPurge`, `WebhookPurge` | .NET | `JOB_PURGE_HOURS` | `Job:PurgeRefreshTokens`, `Job:PurgeCarts`, `Job:PurgeWebhooks` | Delete what is past its retention, in batches |
| `IdempotencyPurge` | .NET | `JOB_PURGE_HOURS` | none | Deletes the expired idempotency keys |
| `reconcileAmounts` | Express | `JOB_RECONCILE_HOURS` | `Job:ReconcileAmounts` | `SP_Jobs_ReconcileAmounts`: any discrepancy writes an audit entry and logs an error |
| `OrphanProofSweep` | .NET | `JOB_PURGE_HOURS` | `Job:SweepProofs` | Removes stored proofs that no payment uses |

A locked job runs under a session `sp_getapplock` with no wait: a second replica skips its turn. It is a session lock, not a transaction lock, so that one failing order does not undo the rest; if the process dies, SQL Server releases it. `JOBS_ENABLED=false` turns the jobs off ([configuration reference](../operations/configuration-reference.md)). `GET /admin/system/jobs` lists only the Express job; the .NET jobs report what they did in the log.

## Idempotency

See [API conventions](../api/conventions.md#idempotency) and [ADR-0004](../adr/0004-idempotency-at-two-levels.md). Both backends use the same store.
