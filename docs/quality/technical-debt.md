# Technical debt review

Review of the system as it stands on 25 December 2026, after phase 5 of the refactor plan (PR 155), the revocable access tokens, the payment reads (PR 6.1), the proof upload (PR 6.2) and the payment review (PR 6.3). It lists the debt that exists today, the debt the next phases will create if nothing is done, and the improvements that follow from reading the code. Every item names the file or object it comes from, so it can be checked. Items marked **[inferred]** were reasoned from the code and not measured.

## 1. Where the system stands

| Area | State |
|---|---|
| .NET API | 12 bounded contexts, vertical slices, 1 354 tests. Catalogue, identity, cart, coupons, inventory, checkout, orders, returns, the payment reads, the deposit attempts, the proofs, the deposit review and the cash confirmation are served here |
| Express API | The dashboard export, the `admin/system` routes and the purge, reconciliation and proof sweep jobs |
| Database | SQL Server, 69 migrations, 37 procedures and 9 functions |
| Edge | nginx routes by path to Express or .NET; coarse `limit_req` per IP |
| Quality gates | 20 CI checks, tSQLt, procedure coverage 37 of 37, architecture tests, gitleaks, SonarCloud |
| Pipeline time | Under 5 minutes; the `dotnet` job takes about 4 |

The strangler approach works: each PR moved one slice, retired its procedures and kept the old ones as an oracle in `ReferenceProcedures`. What is left is mostly money (payments, refunds, ledger), the jobs that depend on it, and the places where the .NET side was built for one replica.

## 2. Debt that exists today

Severity: **H** will hurt in production or blocks a phase, **M** slows the team or hides risk, **L** tidy-up.

| Id | Debt | Sev | Evidence | Proposed fix |
|---|---|---|---|---|
| TD-02 | **One procedure that changes state is still called from C#.** Cancelling an order, and rejecting the last deposit attempt, run `SP_Orders_CancelPending`, which the expiry job shares. | M | `OrderWriter`, `ReviewWriter` | It moves with phase 6. |
| TD-03 | **Express still closes the refunds.** That write runs through a procedure; the other payment writes and all the reads are served by .NET. | H | `backend/src/modules/payments` | Phase 6. |
| TD-04 | **Rate limiting is per process.** `MemoryRateLimitStore` is a dictionary behind one `lock`. Two replicas double every limit, and a restart resets them. Already recorded as risk 10. | M | `WebKernel/RateLimiting/MemoryRateLimitStore.cs` | Phase 7: shared store (see section 5.2). |
| TD-06 | **Anonymous writes create rows.** Every new visitor token that sets a line creates a `Carts` row (and a `CartItems` row). Purge exists (`SP_Retention_Purge`) but there is no cap per IP on carts created, and no metric on the purge result. **[inferred]** from the code path. | M | `CartLinesWriter.CreateCart`, `R0344__SP_Retention_Purge.sql` | Cap creations per IP per hour; export the purge counters as metrics and alert on growth. |
| TD-10 | **Test data cleanup is by hand.** Test classes delete their own rows. A missed table leaves rows that break a later class; the classes share one database, so they cannot run in parallel. Loose requests share a host, so the full suite takes about 7 to 12 minutes on a developer machine; the tests still run one class at a time. | M | `[Collection(SharedDatabase.Name)]` in `dotnet/tests/ShopCart.Host.Tests` | A database per collection, or `Respawn` (plan, section 3.12), then allow collection parallelism. |
| TD-11 | **Secret scanner noise.** Two PRs in a row failed `secrets` on dummy literals in tests (a UUID, an idempotency key), and each fix grew the allowlist in `.gitleaks.toml`. | L | `.gitleaks.toml` | Build such values from a helper (`Guid.NewGuid()` at run time, or a prefix concatenated in code) so no literal is ever committed; keep the allowlist for historical commits only. |
| TD-12 | **A flaky Windows job.** `windows-smoke` failed once on a dashboard-pages test and passed on re-run. It has not been seen again. | L | PR 141 history | Find the timing dependency and replace it with a condition wait; a test that flakes twice is fixed or removed within a week. |
| TD-13 | **Raw SQL inside EF contexts.** The cart, coupons and inventory slices use `SqlQuery` and `ExecuteSql` for locking and set-based updates. It is the right call for `UPDLOCK`, but column aliases must match record property names by hand, and a rename compiles and fails at run time. | L | `CartDbContext`, `CartLinesWriter` | Keep raw SQL, but give each query a test that runs it once (most already do through the HTTP tests); add a naming analyser rule later. |
| TD-14 | **Repeated wiring.** `DatabaseSettings.ConnectionString(builder.Configuration)` appears eleven times in `Program.cs`; each module registers its own `DbContext`. | L | `Program.cs` | One `AddShopCartData(connectionString)` that registers the pool settings once. |
| TD-15 | **The roadmap in the repository is obsolete.** `ROADMAP.md` and `STATUS.md` still describe the deadlines of the original challenge (last update 9 November), and the plan that drives the work is local only. | M | `docs/progress/ROADMAP.md`, `docs/progress/STATUS.md`, `.git/info/exclude` | Replace both with the phases of section 7; keep the research notes local. |
| TD-18 | **Card payments are partly built.** The switch, the checkout, the signed webhook, the check on return, the reconciliation, the customer screens and the pause from the panel exist, and the card is off. The adapter has not been tried against the provider, so a live key is refused at start-up. | M | `Payments/Infrastructure/Cards`, ADR-0042 | Test keys of the provider, then SEC-08. |

## 3. Debt the next phases will create

Each item names the pending phase (numbering of the refactor plan) that should absorb it.

| Id | Future debt | Risk if ignored | Phase that settles it |
|---|---|---|---|
| FD-02 | **Money rules in procedures that nobody can step through.** Payment, refund and ledger rules live in SQL; the order totals are already C#. | Changes to refunds or payments are built on the hardest code to change. | **6 · Payments.** |
| FD-03 | **No outbox.** Payment confirmation and e-mail or panel notifications need to be atomic with the order. Without an outbox they become "commit, then call", which loses events on a crash. | Lost confirmations and double sends once payments are real. | **6.** It was planned for phase 5 and was not built, as nothing consumes events yet. Build it with the first consumer, before the first notification. |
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
| SEC-02 | No `Strict-Transport-Security` in `nginx.conf` or in the .NET application. TLS probably ends in front of the stack, so check where it is set. **[inferred]** | M | Add HSTS (`max-age=31536000; includeSubDomains`) at the TLS terminator; test it in the e2e suite. |
| SEC-04 | One shared HMAC secret signs tokens in Express and .NET until Express is gone. | L | Fine while both exist; once Express stops issuing or verifying, move to asymmetric keys (ES256) so only the identity slice holds the private key. |
| SEC-08 | Money endpoints (phase 6) will need replay protection on webhooks (signature, timestamp window, event-id table). The table exists in the purge job (`Webhooks`); the verification code is part of the pending work. | M | Treat as phase 6 acceptance criteria, with a test that replays a captured webhook. |

## 5. Concurrency, bottlenecks and parallelism

### 5.1 What the code already does well

- **Ordered locking.** `ReservationWriter` locks variants in ascending id order and takes the cart row first. The comment records the deadlock it fixed (60 crossed carts lost 44). The cart writer takes the same cart lock, so the reservation count is stable.
- **One conditional update** for "reserve everything or nothing", with a check constraint as a safety net.
- **Idempotency** with `UPDLOCK, HOLDLOCK` on the key row.
- **Execution strategy** around every transaction in the cart writer, so a transient fault retries the whole unit.
- A concurrency suite runs against a real database in CI.

### 5.2 Rate limiting that survives replicas (TD-04)

`MemoryRateLimitStore` takes one global `lock` for every request and walks the whole dictionary once per window. At low load that is invisible; under a flood it is a single point of contention in the hot path.

1. Short term: shard the dictionary (for example 16 `ConcurrentDictionary` buckets chosen by key hash) and use `Interlocked` on a per-window counter. Removes the global lock and the sweep stall.
2. Phase 7: a shared store. Options in order of effort: (a) a small SQL table with a conditional `UPDATE ... OUTPUT` (no new infrastructure, but it adds a database round trip to every request, so use it only for auth and checkout policies); (b) Redis with a Lua token bucket (the plan already allows an optional adapter); (c) leave the coarse limit in nginx and make the application limit a fairness tool, not a defence. Option (c) plus (a) for the few sensitive routes is the cheapest correct answer for a bakery.

### 5.3 Idempotency under load

Every idempotent request does at least two round trips (claim, then store the response) and holds an update lock on a key row. That is right for orders and payments. For the cart it is optional, so keep it optional. An abandoned `InProgress` row is already taken over after a fixed age (`SqlIdempotencyStore`), and the command timeout bounds the wait on the lock.

### 5.4 Hot-row contention for drops (FD-08)

All writers of one product's stock hit one `Variants` row (the stock holder), by design, because the packs share units. This is correct and simple, and it is limited to the throughput of one row lock: roughly the inverse of the transaction time.

- Keep the transaction as short as it is now: lock, one update, two inserts, commit. Do not add a call to another service inside it.
- `READ_COMMITTED_SNAPSHOT` is already on (`db:migrate` sets it and `db:verify` checks it), so readers of the catalogue do not wait for the writers.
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

1. **Isolated test data** (TD-10): data per collection or a reset between classes, so that a missed cleanup cannot break a later class. Parallel collections would shorten the suite further, but it is no longer the slowest step of a PR.
2. **A small load test** (k6 or `NBomber`, one scenario: 200 carts reserving 20 hot variants) with a pass threshold on errors and p95, now that the whole purchase path is in one backend.
3. **Metrics that matter**: reservation conflicts (409), deadlock retries, idempotency replays, purge counts, p95 per route.
4. **Build dummy secrets at run time** (TD-11) so the allowlist stops growing.
5. **Shard the in-memory limiter** (5.2, step 1).
6. **Catalogue cache and `ETag`** before the storefront phase.

## 7. Next steps

Phase 5 is complete (PR 155). The order below is the proposed one.

| Step | Work | Debt it closes |
|---|---|---|
| 1 | **Revocable access tokens** (ADR-0043), **done** | SEC-03, SEC-09 (closed) |
| 2 | **PR 6.1.** Payment reads in .NET: order payment, bank accounts, pending deposits, cash and refund lists, **done** | TD-03 (partly) |
| 3 | **PR 6.2.** Deposit attempt and proof upload, including the file storage that Express owned, **done**. The procedures of the three writes and of the download stay until PR 6.6 retires them | TD-03 (partly) |
| 4 | **PR 6.3.** Deposit review and cash confirmation with the ledger, in one transaction, **done**. The outbox is not built: it waits for its first consumer (FD-03) | TD-03, FD-02 (partly) |
| 5 | **PR 6.4.** Card switch, provider port, Recurrente and simulator adapters, checkout creation, **done**; the card stays off. The Recurrente adapter has not been tried against its sandbox | TD-18 (partly) |
| 6 | **PR 6.5a.** Signed webhook that confirms the charge, with the provider fee and the refund of a payment that arrives late, **done**. The shape of the events comes from the documentation of the provider and has not been seen in a real delivery | TD-18, SEC-08 (partly) |
| 6 | **PR 6.5b.** Check on return and reconciliation with the provider, **done**. A charge whose amount is not the amount of the payment is only logged, so the reconciliation logs it again in each pass for 48 hours: decide whether it opens a refund | TD-18 |
| 6 | **PR 6.5c.** Customer screens, and the card paused and resumed from the payment methods panel, **done**. The simulator never reports a charge as paid, and the unused `tools/recurrente-simulator` workspace and compose profile are removed. Pending: check the Recurrente adapter with test keys before live keys are accepted | TD-18 |
| 7 | **PR 6.6a.** Closing a refund in .NET, **done**: Express serves no route that changes state | FD-02 (partly) |
| 7 | **PR 6.6b.** Cancelling a pending order in C# and the expiry jobs in the .NET API, **done** | TD-02 (partly), TD-04 and FD-04 (partly) |
| 7 | **PR 6.6c.** Retire the payment, cancellation and expiry procedures | TD-02, FD-02 |
| 8 | **7 · Platform and scale.** Jobs as .NET hosted services, shared rate limit, object storage, retention | TD-04, TD-06, FD-04 |
| 9 | **8 · Closure.** Dashboard export and `admin/system` in .NET, Express and the Node runner removed | FD-05, FD-10, TD-14 |
| 10 | 9, 10, 11 (product and storefront), then 13 (ERP) | FD-06, FD-07, FD-08, FD-09 |

Card payments are wanted (ADR-0042). Before PR 6.4 a Recurrente sandbox with test keys is needed, and the processor of the account has to be confirmed, because it decides whether partial refunds are possible.

Independent of the phases, one documentation PR should replace the obsolete roadmap and status (TD-15).

## 8. How to keep this document honest

- Each item has an id; PRs that fix one mention it in the description.
- Measurements marked **[inferred]** must be turned into numbers or deleted at the next review.
- Review at the start of every phase: close what is done, re-rate what changed, add what the phase created.

## 9. Closed items

| Id | What was done | Where |
|---|---|---|
| TD-10 (speed) | The loose requests of the .NET suite share one host: the CI `dotnet` job went from 26–32 minutes to about 4. The data isolation half stays open. | PR 154 |
| TD-16 | The five dashboard reads are gone from Express and nginx sends their routes straight to .NET. The abandoned carts procedure, which only they called, went with them (`V0060`). | PR 155 |
| SEC-03, SEC-09 | A token version per account, checked on staff requests and on writes in both backends: deactivation, sign-out and refresh reuse stop the access tokens already issued. | ADR-0043, `V0061` |
| TD-17 | `SP_PaymentMethods_List` is retired and kept as the oracle of the parity test (`V0060`). | PR 155 |
| TD-01, FD-01 | The checkout, the order and the payment method list are served by .NET, so a cart has one writer and one reader, and the SQL copy of the pricing rules is gone. | PR 150, PR 152 |
| SEC-05 | nginx declares no `log_format`, and the default one does not print request headers such as `X-Cart-Token`. | `nginx.conf` |
| SEC-07 | NuGet audit runs on every restore, transitive packages included, and any warning fails the build. | `Directory.Build.props` |
| TD-05, SEC-01 | A visitor now counts against its own token **and** against its address, with three times the limit of one visitor so several people behind one network do not block each other. A client that sends a new token on every request reaches that ceiling and gets 429. | `RateLimitFilter`, `RateLimitTests` |
| TD-07 | `GET /health/ready` runs `SELECT 1` with a 2 s limit and answers 200 or 503 with no detail. `GET /health/live` no longer runs any check. | `DatabaseReadyCheck`, `HealthEndpointsTests` |
| TD-08 | The original finding was partly wrong: every context already used `EnableRetryOnFailure`, which retries deadlocks. What was missing and is now set: connection retry (3 tries, 3 s apart), a 15 s connect timeout, a 15 s command timeout, and a 503 with `Retry-After` and code `SERVICE_BUSY` when a deadlock, a lock timeout or a command timeout survives the retries. | `DatabaseSettings`, `DatabaseBusyExceptionHandler` |
| TD-09 | `Max Pool Size` is set (default 50, `DB_MAX_POOL_SIZE`) and the budget is written down in the configuration reference. | `DatabaseSettings`, `docs/operations/configuration-reference.md` |
| SEC-06 | Two accounts sending the same `Idempotency-Key` each get their own answer. | `CartLinesTests` |
