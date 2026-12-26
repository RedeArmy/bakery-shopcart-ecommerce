# Definition of done

A change is done when every applicable item below is true.

## For every change

- [ ] `npm run lint` passes (ESLint, Prettier, cspell en-GB, British spelling, README sync, SQL file names).
- [ ] `npm run typecheck`, `npm run api:check`, `npm test` and `npm run arch:check` pass; for .NET, `dotnet format --verify-no-changes` and `dotnet test`.
- [ ] British English everywhere except code comments, which are Spanish and explain the why.
- [ ] No secrets, no `.env`, no uploaded files in the commit; `gitleaks` is clean.
- [ ] Conventional Commit message in English; small, readable commits.
- [ ] Documents that the change makes false are updated; decisions logged, ADR written when architectural.

## Database

- [ ] No `FLOAT`, `REAL` or `MONEY`; amounts are `DECIMAL(18,2)`; calculations in `BIGINT` cents.
- [ ] Names follow `SP_`, `VW_`, `FU_`, `TR_` and `ID<Entity>`; constraints use the standard prefixes.
- [ ] Applied migrations untouched; changed objects raised their header version.
- [ ] Invariants have `CHECK`, `UNIQUE`/filtered indexes or triggers; multi-table work uses one transaction.
- [ ] Every remaining procedure has a tSQLt test; `npm run sql:coverage` passes.
- [ ] The database has no `tSQLt` schema; the application login reads and writes only what a migration grants to `shopcart_reader` and `shopcart_writer`.

## Backend (.NET)

- [ ] A slice never depends on another slice; domain projects reference no framework.
- [ ] A write runs in one transaction with its audit entry and takes its locks in the documented order.
- [ ] A new permission has its migration and a test that runs as the application account.
- [ ] The OpenAPI contract is updated first and the endpoint matches it.
- [ ] Mutating endpoints require `Idempotency-Key`; rate-limit policy applied.
- [ ] 401 for expired tokens, 403 for forbidden roles, 404 for foreign resources; an IDOR test exists.

## Backend (Express, while it lasts)

- [ ] No ORM, no SQL in TypeScript; only `executeProcedure` with typed parameters, called only from `infrastructure/`.
- [ ] Layers and module boundaries respected; controllers have no business logic.
- [ ] Errors use the standard shape with a British English `code`.

## Frontend

- [ ] Loading, empty and error states in every view; tables use server-side pagination, sorting and filters.
- [ ] Text only in i18n resources (Spanish), keys in British English; no amount calculations.
- [ ] Responsive on mobile; routes and menus follow the user role.

## Money and payments

- [ ] Amounts travel as decimal strings; half-even is used once per operation; allocations sum exactly.
- [ ] `VW_Reconciliation_Amounts` and `VW_Inventory_Reconciliation` return zero rows after the tests.
- [ ] With the card switch off, no card payment is offered, in the UI and in the backend.

## Before a release

- [ ] `npm run up` from scratch works on Windows and Linux without manual steps.
- [ ] Concurrency (stock, coupon, payment and expiry), idempotency and IDOR tests are green.
- [ ] Lists and reports answer in under one second with the seed.
- [ ] A migration that drops what the previous release calls says so in the [migration register](../database/migration-register.md).
