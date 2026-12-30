# Database: programmable objects

**Responsibility:** Re-runnable R#### scripts for functions, views, procedures and triggers.

**May contain:** CREATE OR ALTER scripts with a version header.

**Must not contain:** Changes without bumping the header version.

**Governing ADR:** [0012](../../docs/adr/0012-versioning-of-sql-objects-and-expand-contract.md)

**Status:** empty since `V0078`: the last functions, views and procedures were retired, and the views the application reads are created by migrations.
