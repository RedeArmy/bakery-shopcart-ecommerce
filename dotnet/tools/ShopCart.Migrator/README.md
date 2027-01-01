# ShopCart.Migrator: the migration runner

**Responsibility:** Applies the SQL scripts of `db/` to the database, verifies that both match and creates the demo data.

**May contain:** The console tool and its Dockerfile.

**Must not contain:** Application code. The only file shared with the backend is the password hasher, linked into the project.

**Governing ADR:** [0045](../../../docs/adr/0045-migration-runner-in-dotnet.md)

## Commands

They run from the root of the repository, need the .NET SDK and read the root `.env`; a variable already set in the shell wins.

```bash
npm run db:migrate
```

```bash
npm run db:verify
```

```bash
npm run seed
```

`db:migrate` creates the database if it is missing, applies the database options, takes an application lock so two runs cannot overlap, creates the control tables and applies the pending `V` migrations and then the new or changed `S` seeds. Every script runs in its own transaction; a failed one is rolled back and logged with `IsSuccessful = 0`.

It also aligns the application login and, only when `SEED_DEMO_DATA` is `true`, creates the demo accounts and catalogue (see [test accounts](../../../docs/operations/test-accounts.md) and [demo data](../../../docs/operations/demo-data.md)). `seed` runs just that last step on a database that is already migrated and exits with 1 when the flag is off.

`READ_COMMITTED_SNAPSHOT`, Query Store and `PAGE_VERIFY CHECKSUM` are not migrations, because `ALTER DATABASE` cannot run inside the transaction of a script. Only what is missing is applied (enabling the snapshot option waits up to 30 seconds for the other sessions, once) and `db:verify` reports it.

Against Azure SQL Database it does not create the database, and the application account is a user of the database instead of a login ([ADR-0047](../../../docs/adr/0047-azure-sql-database-in-the-migrator.md), [runbook](../../../docs/operations/runbook.md#azure-sql-database)).

Exit codes: 0 correct, 1 a problem in the scripts or the database, 2 a failure of the tool itself.

## Rules it enforces

- An applied migration is immutable: a different checksum aborts the run (`MIGRATION_DRIFT`), as does a missing file or a new migration numbered below an applied one.
- Checksums are computed after removing the byte order mark and normalising line endings to LF, so Windows and Linux agree.
- Seeds run again only when their content changes, so they must be idempotent.
- A database with another collation is refused (`COLLATION_MISMATCH`, [ADR-0025](../../../docs/adr/0025-database-collation.md)).

Configuration variables are in the [configuration reference](../../../docs/operations/configuration-reference.md). Its tests are in `dotnet/tests/ShopCart.Migrator.Tests`; those of the commands start a real SQL Server in a container.
