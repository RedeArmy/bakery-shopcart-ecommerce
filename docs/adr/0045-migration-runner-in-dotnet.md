# ADR-0045: The migration runner is a .NET console tool

- **Status:** Accepted
- **Date:** 2026-12-29
- **Supersedes:** [ADR-0003](0003-own-forward-only-migration-runner-in-node.md)

## Context

The backend moved to .NET ([ADR-0032](0032-move-the-backend-to-dotnet-and-out-of-the-database.md)) and Express was removed. The migration runner was the last Node program that the application needed in order to start, and it duplicated the password hashing of the backend. No programmable object is left in `db/objects` (`V0078`), so half of what the runner did had no use.

## Decision

Replace `db/runner` with `dotnet/tools/ShopCart.Migrator`, keeping the contract of the previous runner:

- The same commands (`migrate`, `verify`, `seed`), environment variables and exit codes.
- The same control tables and checksum rule (SHA-256 after removing the byte order mark and normalising line endings to LF), so existing databases keep a valid history without any step.
- One transaction per script, drift, missing-file and out-of-order detection, the application lock, the database options, the wait for the first start of the server and the application login.
- Passwords are hashed by the source file that the backend uses, linked into the project.

Repeatable objects (`R####`) are no longer supported: views and triggers are defined by forward-only migrations. The `Type = 'R'` rows of existing databases stay as history and are ignored.

## Consequences

- One language and one password hasher for everything that runs in production. `npm run db:migrate` now needs the .NET SDK on the host; the containers are unaffected.
- The runtime image is chiseled and has no shell, so `proofs-init` runs on the SQL Server image, which the stack already pulls.
- A change made by hand to a view or a trigger is no longer detected by `db:verify`, because nothing records its definition. Since `V0078` retired the last procedure and function, the previous runner compared nothing either.

## Alternatives considered

- DbUp: its journal records script names without checksums, so it does not detect an edited migration and it cannot adopt the existing history without a conversion.
- EF Core migrations: the SQL scripts own the schema (ADR-0032).
- Keeping the Node runner: it leaves Node in the path that starts the application.
