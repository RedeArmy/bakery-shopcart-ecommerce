# Platform: jobs

**Responsibility:** The scheduled job that is still in Express (the reconciliation of amounts and inventory), guarded by sp_getapplock; expiry, purges and the sweep of payment proofs run in the .NET API.

**May contain:** Job definitions that call use cases.

**Must not contain:** Direct SQL.

**Governing ADR:** [0001](../../../../docs/adr/0001-modular-monolith-with-vertical-slices.md)
