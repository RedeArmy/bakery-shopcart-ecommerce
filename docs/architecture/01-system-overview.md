# 01 · System overview

ShopCart is the shop of a bakery: catalogue, cart, coupons, checkout with a 15-minute hold of the stock, payment by bank deposit, cash on pickup or card (behind a switch), orders, returns, sales dashboard and audit log. It began as a challenge with a fixed brief ([acceptance criteria map](../quality/acceptance-criteria-map.md)) and is now a personal project.

## Shape

A React single-page application, an nginx edge, one backend in .NET 10 with EF Core and one SQL Server. The backend was moved from Express and stored procedures ([ADR-0032](../adr/0032-move-the-backend-to-dotnet-and-out-of-the-database.md)) and is a modular monolith with vertical slices ([ADR-0001](../adr/0001-modular-monolith-with-vertical-slices.md), [ADR-0033](../adr/0033-dotnet-backend-architecture.md)); [STATUS](../progress/STATUS.md) says where the project stands.

## Business concerns and their mechanism

| Concern | Mechanism |
|---|---|
| Never oversell the last unit | Locks on the stock rows in ascending order, plus `CHECK (ReservedStock <= OnHandStock)` |
| Respect the price the customer saw | Snapshot in `OrderLines` plus immutability triggers |
| No duplicate orders or charges | `Idempotency-Key` plus `UNIQUE` indexes; one open attempt and one approved payment per order; deduplicated webhooks |
| Sales and abandoned carts without manual reports | Views of the database and queries of the API |
| Traceability of changes | `AuditLog` written in the same transaction as the change, immutable |
| Inventory traceability | Ledger with resulting balance and a reconciliation view |
| Money that always adds up | Append-only money ledger, `VW_Reconciliation_Amounts` checked daily |

## Quality targets

| Attribute | Target |
|---|---|
| Performance | Lists and reports p95 under 1 s with the seed (about 60 products, 5 000 orders) |
| Concurrency | 0 oversales with 100 simultaneous buyers of 1 unit |
| Integrity | Every multi-table write is one transaction |
| Security | Short revocable access token, rotated refresh token, second factor for the staff, rate limiting, private proofs ([threat model](../security/threat-model.md)) |
| Portability | `npm run up` on a clean Windows or Linux machine without manual steps |
| Traceability | Audit log, inventory ledger, order and payment status history, schema versioning |

Capacity assumptions: about 3 000 active users a day, 400 orders a day (peak ×10), 30 checkouts a minute, 100 catalogue reads a second at peak, about 440 000 ledger rows a year. One SQL Server instance and two API replicas are enough; the difficulty is correctness under concurrency, not volume.

## Left out on purpose

Kubernetes, microservices, CQRS with buses, event sourcing and Flyway.
