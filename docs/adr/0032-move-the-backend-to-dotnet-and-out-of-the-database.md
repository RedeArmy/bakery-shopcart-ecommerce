# ADR-0032: Move the backend to .NET and out of the database

- **Status:** Accepted
- **Date:** 2026-12-15
- **Supersedes:** [ADR-0002](0002-critical-rules-in-stored-procedures-and-checks.md), once the last module has moved; the two coexist while the migration runs.

## Context

The business rules live in 100 stored procedures (about 6,000 lines of T-SQL), 23 functions, 7 views and a trigger, checked by 697 tSQLt tests. The Express backend is a thin shell that maps parameters to `EXEC`. That layout was chosen to meet the constraints of the original challenge, which no longer apply: the project is now a personal development.

Measured consequences:

- the domain folders of the backend hold only a README; the rules are repeated in SQL, TypeScript and the frontend;
- a rule change costs a procedure version, a migration, tSQLt tests and an integration test (`SP_Orders_CreateOrder` has gone through four versions);
- errors travel as text inside `THROW` messages and the backend parses the code out of them;
- tSQLt needs a SQL Server container and cannot be debugged from an IDE, so it dominates the development cycle;
- nothing traces a request through the database, and several pieces assume a single instance (in-memory rate limiting, in-process jobs, proofs on local disk).

The owner wants a system that is easy to maintain and update, with the backend outside the database.

## Decision

Rewrite the backend in **.NET (the current LTS) with Entity Framework Core**, module by module, and leave **no business logic in the database**:

| Leaves the database | Goes to |
|---|---|
| Stored procedures | Use cases and repositories in C# |
| Functions (money, pricing, allowed actions) | The domain model |
| Triggers | State machines in the aggregates; valid transitions through a composite foreign key to the transitions table; append-only tables protected by `DENY UPDATE, DELETE` |
| Views | Query projections in the application |
| tSQLt | Integration tests |

What stays: tables, primary and foreign keys, `UNIQUE` and filtered indexes, simple `CHECK` constraints, defaults, `ROWVERSION`, reference seed data and per-table permissions. They describe the data model; they are not programs.

The frontend stays in TypeScript. The SQL migrations `V0001` onwards and the seeds stay exactly as they are; new tables arrive as new forward-only migrations. The Node migration runner keeps working until the Express backend is switched off, then a .NET tool with the same control tables replaces it.

The migration is a strangler: nginx routes by path prefix to the Express or the .NET backend, both on the same database. A module's procedures are retired when that module moves.

## Consequences

- The database no longer guarantees atomicity through procedures. Contended counters (stock, slot capacity) use a single conditional `UPDATE` and check the affected rows, transactions declare their isolation level, and idempotency keeps its unique index. Concurrency tests are mandatory.
- The application login needs DML rights per table instead of `EXECUTE` only, so permissions become per table and append-only tables are denied updates and deletes.
- Two runtimes live side by side during the migration, with one more job in the continuous integration.
- The black-box suites that already exist (the HTTP integration flows, the end-to-end tests and the OpenAPI contract checks) run unchanged against the new backend and are the regression net.
- The money rounding rule of [ADR-0019](0019-half-even-rounding-and-integer-arithmetic.md) is kept and now has a third implementation that shares its test vectors with the SQL function and the TypeScript oracle.

## Alternatives considered

- Keep the stored procedures: leaves every problem above in place.
- TypeScript with a query builder (Kysely): cheaper, but the library is pre-1.0 and the owner prefers the .NET ecosystem for long-term maintenance.
- A hybrid with a .NET domain called from Express: two runtimes with an artificial boundary and nothing gained.

## Links

- [ADR-0033](0033-dotnet-backend-architecture.md)
- [ADR-0034](0034-api-versioning-and-openapi-documents.md)
