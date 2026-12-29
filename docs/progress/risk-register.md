# Risk register

Probability and impact: L low, M medium, H high.

| # | Risk | P | I | Mitigation | Owner |
|---|---|---|---|---|---|
| 2 | The Recurrente adapter has never been run against the provider | M | M | The card is off by default, only test keys are accepted, and a charge that does not match opens a refund instead of paying the order | Lead engineer |
| 4 | SQL Server consumes too much memory on small laptops | M | M | `MSSQL_MEMORY_LIMIT_MB` defaults to 2048; documented minimum of 4 GB for Docker Desktop | Lead engineer |
| 5 | Windows line endings change script bytes and break checksums | M | H | `.gitattributes` `eol=lf`, runner normalises CRLF to LF before hashing, Windows smoke job, `git add --renormalize` in the runbook | Lead engineer |
| 9 | Half-even rounding surprises customers or conflicts with future fiscal invoicing | L | M | Single function, ADR-0019, documented trade-off; revisit if FEL is added | Lead engineer |
| 10 | In-memory rate limiting doubles its limit across two replicas for the routes that are not sensitive | L | L | nginx coarse cap; the sensitive routes share one count in the database | Lead engineer |
