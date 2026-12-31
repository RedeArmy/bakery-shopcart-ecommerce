# ADR-0047: The migrator supports Azure SQL Database

- **Status:** Accepted
- **Date:** 2026-12-30
- **Extends:** [ADR-0045](0045-migration-runner-in-dotnet.md)

## Context

The first tests in production use the free offer of Azure SQL Database. It is a single database and not a server: a `CREATE DATABASE` that names no service objective does not choose the free offer, the error log that the migrator reads to know that a new server has finished its first start is not available, and `CREATE LOGIN` has no `CHECK_POLICY` option.

## Decision

The migrator asks the engine which it is (`SERVERPROPERTY('EngineEdition')`, 5 for Azure SQL Database) and changes three things there:

- The database must already exist. It is created in the portal, with the free offer and the collation of [ADR-0025](0025-database-collation.md); a missing one stops the run (`DATABASE_MISSING`).
- There is no wait for the first start of the server.
- The application account is a contained database user with its own password, not a login in `master`. It gets the same roles.

Everything else, the migrations included, is the same on both.

## Consequences

- No setting tells the two apart, so a deployment cannot choose the wrong path.
- The account travels with the database: a copy or a restore keeps it, with the password it had.
- The tests reach the Azure path by forcing it over a partially contained database of a local SQL Server. Nothing checks it against Azure itself: the first run there is the real test.
- A running API with its background jobs on keeps a serverless database awake, which spends the free allowance.

## Alternatives considered

- A setting that names the platform: one more value to get wrong, when the engine already says it.
- A login in `master`, as locally: it works in Azure without `CHECK_POLICY`, but leaves part of the account outside the database.
- Creating the database from the migrator with the free offer: the offer has its own options and limits of the subscription, which belong to whoever creates the resources.

## Links

- [ADR-0045](0045-migration-runner-in-dotnet.md)
