# Database performance

The brief asks that the main lists and reports answer in under one second with the seed data. This page records what was measured, what was changed because of it, what was tried and rejected, and how to repeat the measurement.

> **The benchmark is gone.** `npm run sql:bench` measured stored procedures, and the product calls none: `V0078` retired the last ones. What follows is the record of what was measured and learnt. A query that EF Core builds is measured by a .NET test, as the inventory ledger below.

## Method

The benchmark created a separate database, `ShopCart_Bench`, migrated it with the runner and loaded volume into it. It then ran each list and report twice (the first run compiles), counts the **logical reads** of the second one with `SET STATISTICS IO` and checks them against a limit. Reads are the stable number: they do not depend on the machine. Time is checked too, against the one second of the brief.

| Table | Rows loaded |
|---|---|
| Orders / OrderLines | 50,000 / 75,000 (88 % delivered, 7 % pending payment, 5 % cancelled, over one year) |
| Carts / CartItems | 20,300 guest carts, 20,300 lines |
| RefreshTokens | 200,000 in 8,000 families |
| AuditLog | 200,000 |
| InventoryMovements | 60,000 for one variant |
| Payments (approved deposits) | 20,000 |
| Users | 3,000 customers |

The volume is ten times the one the seed data of the delivery will have (about 5,000 orders), on purpose: a defect that is invisible at 5,000 rows shows at 50,000.

## What was found and fixed

Measured on 30 October 2026, SQL Server 2022 in Docker on a developer laptop. "Before" is the code of `main` at commit `4832e8f`.

The payment list procedures named below were retired by V0070: their rows record what was measured, and the benchmark no longer guards those reads.

| Operation | Before | After |
|---|---|---|
| `SP_Orders_List`, a customer's own orders | 375 reads when a customer built the cached plan, **231,226** when the staff did; 11 ms or **164 ms** | 486 reads, about 1.3 ms |
| `SP_Orders_List`, staff, first page | 135,519 to **483,437** reads; 252 ms | 767 reads, about 18 to 32 ms |
| `SP_Dashboard_AbandonedCarts` | **162,724** reads | 529 reads |
| `SP_Dashboard_Summary` | 42,814 reads | 264 reads |
| `SP_Audit_Query`, history of one order | 2,770 reads; 134 ms | 30 reads; 12 ms |
| `SP_Audit_Query`, no filters, 200,000 rows | **3,268 ms** (over the one second of the brief) | 38 ms |
| `SP_Inventory_GetLedger`, a variant with 60,000 movements | 713 ms | 29 ms |
| `SP_Payments_ListPendingDeposits`, history of 20,000 approved deposits | 281 ms | 26 ms |
| `SP_Users_List`, 3,000 accounts | 6,393 reads; 15.4 ms | 100 reads; 8.7 ms |
| `SP_Payments_ListPendingDeposits` and `SP_Payments_ListCash`, searching by text in the history of 50,000 orders (8 November 2026) | 104,647 and 180,192 reads with the first plan, which looked up the order of each payment one by one | 3,569 and 3,390 reads with `HASH JOIN` and `RECOMPILE`; the text-free queue is 995 reads |

`SP_Audit_Query`, `SP_Users_List` and `SP_Products_Search` were retired by V0024, and `SP_Inventory_GetLedger` by V0041, when the .NET backend took over those reads; their measurements stay here as the record of what was learnt. The reads that replace them are EF Core queries over the same indexes.

### The inventory ledger in the .NET backend

The benchmark measured SQL that lived in the database, so it could not measure a query that EF Core builds. The ledger is measured by `InventoryLedgerVolumeTests` in `dotnet/tests/ShopCart.Host.Tests`, which runs with the rest of the .NET suite, also in CI: it loads 60,000 movements of one variant, calls the endpoint and the retired procedure on the same data, and fails if .NET reads more pages than the procedure did or takes one second or longer in the database.

Measured on 20 December 2026, SQL Server 2022 in Docker on a developer laptop. The times are of the statements, one run each, so they vary more than the reads.

| Page of the ledger | Retired procedure | .NET |
|---|---|---|
| First page | 392 reads, 8 ms | 390 reads, 6 ms |
| A range of ten days | 544 reads, 6 ms | 542 reads, 24 ms |
| Page 1000 | 598 reads, 8 ms | 596 reads, 9 ms |

The first version of the .NET query joined each movement to its type and its author before skipping rows, and page 1000 cost 1,982 reads. The query now pages the identifiers first, as the procedure did.

The causes, in order of impact:

1. **`COUNT(*) OVER ()` is a spool.** Seven paged lists computed the total with it. Without a partition and an order, SQL Server writes every row to a worktable in `tempdb` and reads it back: 100,778 logical reads in a `Worktable` against 1,288 in the table itself. The total is now a separate `COUNT(*)` and the page is built from the identifiers, so the joins and subqueries run only for the 20 rows shown.
2. **One cached plan for two audiences.** `WHERE (@AsStaff = 1 OR o.IDUser = @IDActor)` makes the first caller decide the plan for everybody. If the staff came first, every customer scanned the whole table to find their orders; if a customer came first, the staff searched for a customer that did not exist. `SP_Orders_List` now has a path per audience: the customer's has a stable plan on `IX_Orders_User` and pays no compilation; the staff's uses `RECOMPILE` and, because a `CHARINDEX(@Search, ...)` predicate is not folded even when `@Search` is null, a separate branch for the usual case of no search text. A text search forces `HASH JOIN` because it always has to scan.
3. **A non-sargable predicate and a lookup per cart.** The abandoned carts were selected with `DATEADD(HOUR, hours, LastActivityAt) <= @Now`, which cannot use an index, and valued with a `CROSS APPLY` that searched `CartItems` and `Variants` once per cart. The threshold is now a value (`FU_Carts_AbandonmentCutoff`) compared with `LastActivityAt` through `IX_Carts_LastActivity`, and the value is a set aggregation. The summary only counts them, so it no longer values them.
4. **Missing indexes** (V0012): the audit log by entity, the reservations that can expire, carts by last activity, token families by expiry, accounts by creation date, webhooks and DDL history by date. `ReturnLines` is looked up by `IDOrderLine` in the sold-lines view while its key starts with `IDReturn`; the benchmark has no returns, so it was not measured and no index was added without evidence.

## Many buyers at once

`npm run load:checkout` sends 200 guests, each with its own address, to browse and then to buy one unit of a few variants at the same moment. It checks that what is left of each variant is exactly what was there minus what was taken, and it fails on any server error. Run it only against a throwaway stack; `docker-compose.load.yml` publishes the API without nginx:

```bash
export LOAD_EDGE_SECRET="$(openssl rand -hex 32)" SEED_DEMO_DATA=true
docker compose -p shopcart-load -f docker-compose.yml -f docker-compose.load.yml up -d --build --wait dotnet-api
npm run load:checkout
docker compose -p shopcart-load -f docker-compose.yml -f docker-compose.load.yml down -v
```

Measured on 2 January 2027 on one developer machine, with the database and the API in containers, 200 buyers over 11 variants:

| | Before | After |
|---|---|---|
| Orders created | 47 of 200 | 200 of 200 |
| Failed requests | 153 (`500` and `SERVICE_BUSY`) | 0 |
| Buying phase | 232 s | 23 s |
| Reserving the stock, p95 | 195 s | 6 s |
| Deadlocks | hundreds | 0 |

The cause was not the stock of one variant but the plan of two updates. With small tables SQL Server scanned `Variants` and `Reservations`, asked for update locks on the rows of other carts and the purchases waited for each other in a circle, although the explicit locks were taken in ascending order. Both updates now go to their rows by index, and `CheckoutConfirmTests` holds the rows of another cart to prove that a reservation does not wait for them.

The figures of a single machine do not say what a deployment will bear: the run has to be repeated on staging.

## What was tried and rejected

A change that cannot be shown to help is not shipped.

| Change | Result | Decision |
|---|---|---|
| Same rewrite on `SP_Products_Search` | Reads fell from 10,852 to 358, but time rose from 49 to 54 ms (and from 26 to 42 ms with filters): the total needs the products and variants aggregated twice, and `RECOMPILE` adds compilation | Left as it was |
| Same rewrite on the coupon list | Tiny table, no gain | Left as it was (now served by .NET) |
| `RECOMPILE` on `SP_Payments_ListPendingDeposits` | The queue under review, the operators' frequent query, went from 25 to 70 ms because compiling eight tables costs more than running the query | Removed; the history still went from 281 to 26 ms |
| Constant UTC offset instead of `AT TIME ZONE` per row in `FU_Dashboard_SalesByPeriod` | In isolation 403 ms became 19 ms, but inside the function the plan got worse: 2,208 ms of CPU | Reverted |

## Known limits

- **`SP_Dashboard_SalesByPeriod` is linear in the paid orders.** It converts the time zone of each order (`AT TIME ZONE`, about 9 microseconds per row): 0.65 to 1.2 seconds with 44,000 paid orders in a year, about 70 ms with the 5,000 of the seed data. It stays under the second of the brief up to about 60,000 paid orders in the range. The next step, when the volume asks for it, is a stored local date per order, filled by `SP_Payments_ConfirmPayment`, which `AT TIME ZONE` cannot give as a computed column. The benchmark gives this report and `TopProducts` three seconds at ten times the seed volume.
- **Searching orders by text** (`CHARINDEX`) reads the whole table by nature: about 3,100 reads and 320 ms with 50,000 orders. A full-text index is the answer if the staff search becomes the bottleneck.
- The ledgers (`AuditLog`, `InventoryMovements`, `FinancialMovements`, the status histories) are append-only by design and are not purged. Archiving them is a business decision.

## Read isolation

`READ_COMMITTED_SNAPSHOT` is on. Readers see the last committed version of a row instead of waiting for the writer that holds it. The code already documented the consequence of not having it: a deadlock between a reader and the order insert in `SP_Orders_CreateOrder`. The runner applies it when it prepares the database (`ALTER DATABASE` cannot run inside the transaction of a migration), waits up to 30 seconds for the other sessions the first time, and `npm run db:verify` fails if a database lacks it. Query Store and `PAGE_VERIFY CHECKSUM` are applied the same way.

Every procedure that decides on data it just read takes `UPDLOCK` on it, and a locking hint reads the latest committed version even under snapshot isolation, so the guarantees did not change. The concurrency suite (`npm run sql:concurrency`) passed five consecutive runs with the option on, and a new scenario proves that a reader answers while a writer holds the row. With the option off that scenario fails: the reader waits.
