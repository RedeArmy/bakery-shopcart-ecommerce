# Technical debt review

Review of the system as it stands on 21 December 2026, after the cart moved to .NET (PR 142). It lists the debt that exists today, the debt the next phases will create if nothing is done, and the improvements that follow from reading the code. Every item names the file or object it comes from, so it can be checked. Items marked **[inferred]** were reasoned from the code and not measured.

## 1. Where the system stands

| Area | State |
|---|---|
| .NET API | 11 bounded contexts (about 11 000 lines of code, about 10 500 of tests), vertical slices, 1 050 tests |
| Express API | 5 modules left: `checkout`, `orders`, `payments`, `dashboard`, `audit` (about 2 500 lines) |
| Database | SQL Server, 48 migrations, 48 procedures and 21 table functions still hold rules |
| Edge | nginx routes by path to Express or .NET; coarse `limit_req` per IP |
| Quality gates | 20 CI checks, tSQLt, procedure coverage 48 of 48, architecture tests, gitleaks, SonarCloud |

The strangler approach works: each PR moved one slice, retired its procedures and kept the old ones as an oracle in `ReferenceProcedures`. The debt below is mostly the cost of running two backends and two rule sets at the same time, plus a few places where the .NET side was built for one replica.

## 2. Debt that exists today

Severity: **H** will hurt in production or blocks a phase, **M** slows the team or hides risk, **L** tidy-up.

| Id | Debt | Sev | Evidence | Proposed fix |
|---|---|---|---|---|
| TD-01 | **Two sources of truth for the stock rules.** The "how many packs can this cart ask for" rule exists in C# (`CartStock`) and in SQL (`SP_Inventory_ReserveStock`). A change in one can drift from the other. Pricing has the same shape: `PricingService` in C# against `FU_Cart_Totals` and `SP_Cart_Get` in SQL, tied only by a parity test. | H | `Cart/Domain/CartStock.cs`, `R0111__SP_Inventory_ReserveStock.sql` | Phase 5 moves reservation and totals to .NET; delete the SQL copies in the same PR that moves them. Until then keep the parity test mandatory. |
| TD-02 | **Reserved stock is written only by a procedure, and the cart code calls it by `EXEC`.** Correct today (ownership chaining), but it is the last place where C# depends on a stored procedure to change state. | M | `CartLinesWriter.ReleaseReservation` | Phase 5: give `Reservations` and `ReservationLines` to the .NET role and write the stock inside the same EF transaction with the existing ordered locks. |
| TD-03 | **Express still owns the money path** (`checkout`, `orders`, `payments`). Order creation is a 315-line procedure (`SP_Orders_CreateOrder`) with its own `sp_getapplock`. This is the largest untested-by-unit-tests piece of logic in the system. | H | `backend/src/modules/checkout`, `R0300__SP_Orders_CreateOrder.sql` | Phases 5 and 6. Add golden cases before touching it. |
| TD-04 | **Rate limiting is per process.** `MemoryRateLimitStore` is a dictionary behind one `lock`. Two replicas double every limit, and a restart resets them. Already recorded as risk 10. | M | `WebKernel/RateLimiting/MemoryRateLimitStore.cs` | Phase 7: shared store (see section 5.2). |
| TD-05 | **The visitor limit key is a header the client chooses.** For the cart policy the key is `visitor:<X-Cart-Token>`, so sending a new token on every request gives a fresh bucket each time. nginx caps this at 300 requests per minute per IP, which bounds it, but the application limit is not doing its job for visitors. | M | `RateLimitFilter.ClientKey`, `CartModule.Policy` | Count the visitor bucket **and** the IP bucket (both must pass); keep the token only to make the visitor's own limit fairer. |
| TD-06 | **Anonymous writes create rows.** Every new visitor token that sets a line creates a `Carts` row (and a `CartItems` row). Purge exists (`SP_Retention_Purge`) but there is no cap per IP on carts created, and no metric on the purge result. **[inferred]** from the code path. | M | `CartLinesWriter.CreateCart`, `R0344__SP_Retention_Purge.sql` | Cap creations per IP per hour; export the purge counters as metrics and alert on growth. |
| TD-07 | **No readiness probe.** Only `/health/live` exists. A replica whose database is unreachable still receives traffic. | M | `Program.cs` (`MapHealthChecks("/health/live")` only) | Add `/health/ready` that opens a connection and runs `SELECT 1` with a 2 s timeout; point nginx and the orchestrator at it. |
| TD-08 | **No explicit database resilience settings.** No `CommandTimeout`, no connection retry, no `EnableRetryOnFailure` found in `dotnet/src`. A failover or a long lock wait shows up as a 500 after the driver default. | M | grep over `dotnet/src` | Set `Connect Retry Count`, a 15 s command timeout, and use the execution strategy everywhere (the cart writer already does). Map lock timeouts (error 1222) and deadlocks (1205) to a retry then a 503. |
| TD-09 | **One pool setting per process, three clients.** Express uses `max: 10`; .NET uses the driver default of 100 per connection string; the job runner and the migrator connect separately. Nothing states the total the server must accept. | M | `backend/src/platform/db/pool.ts` | Set `Max Pool Size` in the .NET string, write the budget (replicas times pool) next to the SQL Server limits in `docker/README.md`. |
| TD-10 | **Test data cleanup is by hand.** Each test class deletes its own rows with `DELETE ... WHERE Email = ...`. A missed table leaves rows that break a later class; the suite shares one database, so it cannot run in parallel. | M | `CouponAdministrationTests`, `CartLinesTests` (`Cleanup`) | Move to a per-class schema snapshot or `Respawn` (already in the plan, section 3.12), then allow collection parallelism. |
| TD-11 | **Secret scanner noise.** Two PRs in a row failed `secrets` on dummy literals in tests (a UUID, an idempotency key), and each fix grew the allowlist in `.gitleaks.toml`. | L | `.gitleaks.toml` | Build such values from a helper (`Guid.NewGuid()` at run time, or a prefix concatenated in code) so no literal is ever committed; keep the allowlist for historical commits only. |
| TD-12 | **A flaky Windows job.** `windows-smoke` failed once on a dashboard-pages test and passed on re-run. Flakiness teaches people to re-run instead of read. | L | PR 141 history | Find the timing dependency (probably a fixed wait) and replace it with a condition wait; quarantine rule: a test that flakes twice is fixed or removed within a week. |
| TD-13 | **Raw SQL inside EF contexts.** The cart, coupons and inventory slices use `SqlQuery` and `ExecuteSql` for locking and set-based updates. It is the right call for `UPDLOCK`, but column aliases must match record property names by hand, and a rename compiles and fails at run time. | L | `CartDbContext`, `CartLinesWriter` | Keep raw SQL, but give each query a test that runs it once (most already do through the HTTP tests); add a naming analyser rule later. |
| TD-14 | **Repeated wiring.** `AddX(_ => DatabaseSettings.ConnectionString(builder.Configuration))` is written nine times in `Program.cs`; each module registers its own `DbContext`. | L | `Program.cs` | One `AddShopCartData(connectionString)` that registers the pool settings once. |
| TD-15 | **Generated and local-only documents.** The refactor plan (`08`) is git-excluded, so the roadmap that drives the work is not in the repository and cannot be reviewed in a PR. | L | `.git/info/exclude` | Publish a trimmed roadmap in `docs/progress/ROADMAP.md`, keeping the research notes local. |

## 3. Debt the next phases will create

Each item names the pending phase (numbering of the refactor plan) that should absorb it.

| Id | Future debt | Risk if ignored | Phase that settles it |
|---|---|---|---|
| FD-01 | **Express and .NET both write orders.** While checkout is in Express and the cart is in .NET, a cart is read by .NET and consumed by an Express procedure. A schema change to `CartItems` must be released in both at once. | A migration breaks one side silently; the e2e suite is the only guard. | **5 · Orders and prices.** Move `PlaceOrder`, `CartTotals` and reservation together so the cart has a single writer and reader. |
| FD-02 | **Money rules in a procedure that nobody can step through.** Order totals, coupon uses and half-even rounding live in `SP_Orders_CreateOrder` and `FU_*`. The parity test compares results, not behaviour under error. | A refund or partial-return feature (needed by phase 6) is built on top of code that is hard to change. | **5** (pricing, coupons) then **6** (payments, refunds, ledger). |
| FD-03 | **No outbox.** Order placement, payment confirmation and e-mail or panel notifications will need to be atomic with the order. Without an outbox they become "commit, then call", which loses events on a crash. | Lost confirmations and double sends once payments are real. | **5** (the plan lists "outbox"). Build it before the first notification. |
| FD-04 | **Jobs run in Node.** The purge, expiry and release jobs live in `backend/src/platform/jobs` and rely on `sp_getapplock`. When Express goes away, so do they. | Reservations stop expiring on the day Express is switched off. | **7 · Platform and scale.** Move them to a hosted service in .NET with the same lock, before **8** removes Express. |
| FD-05 | **Retiring the procedures retires their tests.** tSQLt tests go with the procedures, and their cases move to xUnit. Each move so far lost cases (cart tests 100 → 8, 190 −6, 240 −2) that were rewritten as HTTP tests. | Edge cases that only a procedure test covered (for example error codes 50404 vs 50422) disappear without notice. | Keep the rule from the plan: a tSQLt file is deleted only when its equivalent passes, and list the cases moved in the PR. |
| FD-06 | **Pickup slots and capacity (phase 9) need a new lock.** Slot quotas are another counted resource next to stock; two counters in two transactions invite deadlocks. | Overselling slots, or a lock-order deadlock between stock and slot. | **9.** Reuse the "lock in ascending id order, one conditional update" pattern; document one global lock order (slot, then stock). |
| FD-07 | **Public storefront (phase 10) changes the traffic shape.** SSR or SSG puts bursts of anonymous reads on the catalogue. Today every catalogue request reaches SQL. | Catalogue reads compete with checkout for the same database. | **10.** Cache headers and a short in-process cache for the catalogue, `ETag` on lists, CDN in front of images (see section 7). |
| FD-08 | **Drops (phase 11) are the real load test.** A launch of limited stock concentrates writers on a few `Variants` rows. | `UPDLOCK` on one hot row serialises everyone; p99 explodes. | **11.** Design for it now: see section 5.4. |
| FD-09 | **ERP (phase 13).** Purchasing, recipes and production will read and write stock. If they write `OnHandStock` directly they bypass the reservation rules. | Stock drift and a broken `CK_Variants_ReservedVsOnHand`. | **13.** Route every stock change through one inventory ledger service; no direct column writes. |
| FD-10 | **The closure phase promises a lot.** "No `db/objects/`; the database holds no program" removes `CK_`-style safety nets written as triggers or procedures. | Invariants that SQL enforced for free must be re-created as constraints or code. | **8.** Before the cut-over, list every invariant enforced by a procedure, trigger or function, and for each decide: constraint, unique index, or C# rule with a test. |

## 4. Security review

Checked against the code. What is already good is listed first so it is not "fixed" by accident.

**Already sound**

- Access tokens: HMAC-SHA256 only (`ValidAlgorithms`), lifetime validated, zero clock skew, `kid` and key rotation (`AccessKeys`).
- Authorisation by role at the route (`RequireRoles`), and ownership checks in the data access (a cart is looked up with its owner).
- Reserved stock is not writable by the application login; the column permissions are covered by tests (`CartTests`, `DashboardReadPermissionTests`).
- Logs go through a redacting formatter; errors are Problem Details with no stack trace; secrets are rejected by gitleaks in CI.
- Idempotency is keyed by account or visitor, stores a request hash and refuses a key reused with a different body.
- Second factor for staff, breached-password check, CSP with a report endpoint.

**Findings**

| Id | Finding | Sev | Fix |
|---|---|---|---|
| SEC-01 | Visitor rate-limit bucket chosen by the client (TD-05). | M | Combine with the IP bucket. |
| SEC-02 | No `Strict-Transport-Security` found in `nginx.conf` or `Program.cs`. TLS probably ends in front of the stack, so check where it is set. **[inferred]** | M | Add HSTS (`max-age=31536000; includeSubDomains`) at the TLS terminator; test it in the e2e suite. |
| SEC-03 | Access tokens cannot be revoked before they expire (stateless HMAC). A stolen token works for its whole lifetime, even after sign-out or deactivation. | M | Keep the lifetime short (5 to 10 minutes), and check `IsActive` and a per-user `TokenVersion` on sensitive routes (orders, payments, staff writes), not on every read. |
| SEC-04 | One shared HMAC secret signs tokens in Express and .NET until Express is gone. | L | Fine while both exist; once Express stops issuing or verifying, move to asymmetric keys (ES256) so only the identity slice holds the private key. |
| SEC-05 | `X-Cart-Token` is a bearer secret for an anonymous cart. It travels in a header, which is fine, but it is also logged if a proxy logs headers. **[inferred]** | L | Confirm nginx `log_format` does not print it; add it to the redaction list. |
| SEC-06 | Idempotent replays return the stored response body. If the body contains personal data and the key scope is wrong, one user could read another's response. The scope is `U:` or `G:`, which is right; add a test where two accounts reuse the same key. | L | Add that test (cheap, high value). |
| SEC-07 | Dependency posture: NuGet audit is pinned and images are scanned. Dependabot groups minor and patch updates. | L | Add a weekly job that fails on a high-severity advisory in `npm audit` and `dotnet list package --vulnerable` (the `audit` check exists; confirm it covers .NET). |
| SEC-08 | Money endpoints (phase 6) will need replay protection on webhooks (signature, timestamp window, event-id table). The table exists in the purge job (`Webhooks`); the verification code is part of the pending work. | M | Treat as phase 6 acceptance criteria, with a test that replays a captured webhook. |
| SEC-09 | Staff endpoints have rate limits by account; deactivated accounts are rejected at sign-in. Confirm that a deactivated staff account's **existing** access token stops working (see SEC-03). | M | Same fix as SEC-03. |

## 5. Concurrency, bottlenecks and parallelism

### 5.1 What the code already does well

- **Ordered locking.** `SP_Inventory_ReserveStock` locks variants in ascending id order and takes the cart row first. The comment records the deadlock it fixed (60 crossed carts lost 44). The cart writer takes the same cart lock, so the reservation count is stable.
- **One conditional update** for "reserve everything or nothing", with a check constraint as a safety net.
- **Idempotency** with `UPDLOCK, HOLDLOCK` on the key row.
- **Execution strategy** around every transaction in the cart writer, so a transient fault retries the whole unit.
- A concurrency suite runs against a real database in CI.

### 5.2 Rate limiting that survives replicas (TD-04)

`MemoryRateLimitStore` takes one global `lock` for every request and walks the whole dictionary once per window. At low load that is invisible; under a flood it is a single point of contention in the hot path.

1. Short term: shard the dictionary (for example 16 `ConcurrentDictionary` buckets chosen by key hash) and use `Interlocked` on a per-window counter. Removes the global lock and the sweep stall.
2. Phase 7: a shared store. Options in order of effort: (a) a small SQL table with a conditional `UPDATE ... OUTPUT` (no new infrastructure, but it adds a database round trip to every request, so use it only for auth and checkout policies); (b) Redis with a Lua token bucket (the plan already allows an optional adapter); (c) leave the coarse limit in nginx and make the application limit a fairness tool, not a defence. Option (c) plus (a) for the few sensitive routes is the cheapest correct answer for a bakery.

### 5.3 Idempotency under load

Every idempotent request does at least two round trips (claim, then store the response) and holds an update lock on a key row. That is right for orders and payments. For the cart it is optional, so keep it optional. For the claim step, set a lock timeout (`SET LOCK_TIMEOUT 2000`) so a stuck `InProgress` row turns into a quick 409 instead of a hung request. Check that `ProcessingStartedAt` has a staleness window for a crashed process **[inferred: the column exists; confirm the rule in the store]**.

### 5.4 Hot-row contention for drops (FD-08)

All writers of one product's stock hit one `Variants` row (the stock holder), by design, because the packs share units. This is correct and simple, and it is limited to the throughput of one row lock: roughly the inverse of the transaction time.

- Keep the transaction as short as it is now: lock, one update, two inserts, commit. Do not add a call to another service inside it.
- Turn on `READ_COMMITTED_SNAPSHOT` (check the current setting first) so readers of the catalogue never wait for the writers.
- If a drop needs more than a few hundred reservations per second on one product, split the stock into N buckets (`StockBuckets` rows summing to the on-hand total), reserve from a bucket picked by cart id modulo N, and fall back to the other buckets when one is empty. Do it only when a load test shows the need.
- Pre-orders (phase 11) can avoid the hot row altogether: accept the order against a counter in memory or in a queue, then confirm in batches.

### 5.5 Where the time goes (reasoned, to be measured)

| Candidate | Why | What to do |
|---|---|---|
| Cart read (`GET /cart`) | Runs totals and availability per line, and recomputes pack availability per variant. | Measure p95; add `AsNoTracking`; make sure the query has an index on `CartItems(IDCart)` and `Variants(IDStockHolder)`. |
| Catalogue list | Reaches SQL on every request. | Short cache (30 to 60 seconds) with `ETag`; invalidate on admin write by version stamp. |
| Dashboard reports | Aggregates over orders, already limited at the edge (60 per minute). | Pre-aggregate daily totals in a table; read from a replica later. |
| Express and .NET double hop | Requests for the same page may cross both backends. | Disappears with phase 8. |
| Login | Argon2 is deliberately slow. | Keep it; cap concurrent hashes (a `SemaphoreSlim` sized to the cores) so a login flood cannot starve the CPU for everything else. |
| `Task.WhenAll` / `AsNoTracking` | Only one use of either in `dotnet/src`. | See 5.6. |

### 5.6 Parallelism in .NET

- **Do not parallelise inside one `DbContext`.** It is not thread safe, and one database connection runs one command at a time. The cart writer is correct to stay sequential.
- **Do parallelise independent reads** in the dashboard and in the order detail (summary, lines, payments, history): one `DbContext` per task, created from the factory, awaited with `Task.WhenAll`. Gains are the sum of the slowest query rather than all of them; keep it to three or four tasks so one request does not take a quarter of the pool.
- Use `AsNoTracking` on every read-only query and projection (`Select` into records) so change tracking costs nothing.
- Pass the request `CancellationToken` to every EF and `SqlClient` call, so an abandoned request stops its query. A handler already exists for client cancellation; check each new slice passes the token down.
- Move purges, expiry and the outbox dispatcher into `BackgroundService`s with `PeriodicTimer`, one lock owner at a time (`sp_getapplock` or a lease row), so two replicas never run the same job.
- Load-shedding: set `Kestrel` limits (`MaxConcurrentConnections`, request body size) and a concurrency limiter on the expensive routes, so overload returns 503 quickly.

## 6. Optimisations and improvements, in order of value

1. **Readiness probe, connection settings and lock-timeout mapping** (TD-07, TD-08, TD-09). A day of work, removes the most likely production surprises.
2. **Combine IP and visitor in the rate limit** (TD-05, SEC-01). A few lines and one test.
3. **Two-account idempotency test, token-version check on sensitive routes** (SEC-03, SEC-06).
4. **Respawn-style cleanup and parallel test collections** (TD-10). Cuts the suite time and ends manual `DELETE` blocks. The full suite takes long enough today that it runs in the background.
5. **Build dummy secrets at run time** (TD-11) so the allowlist stops growing.
6. **Shard the in-memory limiter** (5.2, step 1).
7. **Catalogue cache and `ETag`** before the storefront phase.
8. **Metrics that matter**: reservation conflicts (409), deadlock retries, idempotency replays, purge counts, p95 per route. The OpenTelemetry setup is there; add the few counters above and one dashboard.
9. **A small load test in CI** (k6 or `NBomber`, one scenario: 200 carts reserving 20 hot variants) with a pass threshold on errors and p95. The plan already asks for a drop test in phase 11; start it earlier with a small version.
10. **Publish the roadmap** (TD-15) and keep this file as the debt register: when an item is fixed, move it to a "closed" table with the PR number.

## 7. Proposed order of the pending phases

The refactor plan has the phases; this is the order that retires the most debt per step.

| Step | Phase | Why now | Debt it closes |
|---|---|---|---|
| 1 | Hardening PR (no phase) | Cheap, independent, protects every later step | TD-05, TD-07, TD-08, TD-09, TD-11, SEC-01, SEC-06 |
| 2 | **5 · Orders and prices** (`SP_Cart_Get`, `FU_Cart_Totals`, reservation, `PlaceOrder`) | The cart is already in .NET; the checkout is the next hop and the biggest remaining procedure | TD-01, TD-02, TD-03, FD-01, FD-02, FD-03 |
| 3 | **6 · Payments** | Needs the outbox and the money rules from step 2 | SEC-08, FD-02 |
| 4 | **7 · Platform and scale** | Jobs and the shared limiter must exist before Express goes | TD-04, TD-06, FD-04 |
| 5 | **8 · Closure** | Only now can procedures and Express be removed safely | FD-05, FD-10, TD-14 |
| 6 | 9, 10, 11 (product and storefront) | Each adds load and a counted resource; the earlier steps make them cheap | FD-06, FD-07, FD-08 |
| 7 | 13 (ERP) | Builds on one inventory ledger | FD-09 |

The single most valuable next phase is **5**. It removes the double rule set (TD-01), the last procedure call from C# (TD-02) and the largest block of unreviewed logic (TD-03), and it makes the outbox (FD-03) possible before any payment code is written.

## 8. How to keep this document honest

- Each item has an id; PRs that fix one mention it in the description.
- Measurements marked **[inferred]** must be turned into numbers or deleted at the next review.
- Review at the start of every phase: close what is done, re-rate what changed, add what the phase created.
