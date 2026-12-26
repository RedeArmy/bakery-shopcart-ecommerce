# Platform: jobs

**Responsibility:** Scheduled jobs that are still in Express (purges, reconciliation, orphan payment proofs); expiry runs in the .NET API. The ones that change the database are guarded by sp_getapplock; the sweep of proofs needs no lock, since removing a file twice is harmless.

**May contain:** Job definitions that call use cases.

**Must not contain:** Direct SQL.

**Governing ADR:** [0001](../../../../docs/adr/0001-modular-monolith-with-vertical-slices.md)
