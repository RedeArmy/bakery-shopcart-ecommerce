# Technical debt review

Audit of the system as it stands on 26 December 2026, at `2d9f817`: phase 6 (payments) closed, one strategy per payment kind, and the bank accounts screen. It lists the debt that exists today, the debt the next phases will create if nothing is done, the debt already worked, and what follows from reading the code on security, concurrency, parallelism, complexity and edge cases. Every item names the file or object it comes from.

**How far this goes.** The findings come from reading the code, its tests and its configuration, plus the dependency audits and the size of the built frontend. No load test, penetration test or profiler was run. Items marked **[not reproduced]** follow from the code and have not been provoked against a running system.

## 1. Where the system stands

| Area | State |
|---|---|
| .NET API | Every write and every payment route. 1 363 tests |
| Express API | The dashboard export, the `admin/system` routes and the purge, reconciliation and proof sweep jobs |
| Frontend | React, 728 tests. Main bundle 461 kB (146 kB gzip), dashboard page 446 kB (129 kB gzip) in its own chunk |
| Database | SQL Server, 70 migrations, 19 procedures, 9 functions |
| Jobs | Expiry of unpaid orders and reservations and card reconciliation in .NET; purge, amount reconciliation and proof sweep in Node |
| Quality gates | CI checks on every pull request, tSQLt, architecture tests, gitleaks, SonarCloud |
| Dependencies | `npm audit --omit=dev` reports one moderate finding (`semver`, TD-28). NuGet audit fails the build on any warning |

The money moved to .NET with its locks intact and with a unique index behind each rule that matters. What is left is small and specific: a few races around sessions and jobs, round trips inside transactions, and the last Node process.

## 2. Debt that exists today

Severity: **H** will hurt in production or blocks a phase, **M** slows the team or hides risk, **L** tidy-up. Nothing is rated H.

| Id | Debt | Sev | Evidence | Proposed fix |
|---|---|---|---|---|
| TD-19 | **Two tabs can sign a person out.** The browser renews one at a time inside a tab only. Two tabs that renew with the same refresh cookie make the second look like a reuse: the whole family is revoked and the token version goes up. **[not reproduced]** | M | `frontend/src/shared/auth/session.ts` (`inFlight`), `SessionStore.RotateAsync` | Serialise the renewal across tabs with the Web Locks API (`navigator.locks`), and add a test with two clients on one cookie. A grace window on the server is the second option and weakens reuse detection. |
| TD-20 | **Card reconciliation is not ready for two replicas or for a bad charge.** It takes no job lock, so each replica asks the provider about the same charges. One exception ends the whole pass. Up to 50 calls run one after another, each with a 10 s timeout. No money is moved twice, because confirming locks the payment. | M | `CardReconciliation`, `CardPaymentCheck` | `RunExclusivelyAsync` as the other jobs do, a `try` per charge, and bounded parallelism (section 6.2). |
| TD-21 | **A deposit does not say which account received it.** The screens send no account, so `IDBankAccount` is null. The slip number is then unique across every bank: two customers of different banks with the same number collide, and the second is refused. The reviewer has to search every account. | M | `useConfirmOrder`, `UX_PaymentDeposits_Reference`, `DepositWriter.RegisterLockedAsync` | Ask for the account in the proof form (a list of the active ones) and store it with the slip. |
| TD-22 | **The deposit date is not checked.** Any date that parses is accepted, in the future or years back. A person still reviews it. | L | `UploadProofEndpoint`, `payments/model/schemas.ts` | Refuse a date after today (Guatemala time) or before the order, in both places. |
| TD-23 | **The list of banks lives only in the screen.** The API accepts any bank name. An account removed earlier still counts as a repeat, and the message does not say to reactivate it. | L | `features/bank-accounts/model/banks.ts`, `UQ_BankAccounts_Number` | Validate the name on the server (or a `Banks` table if the list must be edited); say "reactivate it" when the repeat is inactive. |
| TD-24 | **A retry repeats the previous account even when it was removed.** The answer is 404 although other accounts are active. Only orders that stored an account are affected (API clients, not the screens). **[not reproduced]** | L | `DepositWriter.AttemptLockedAsync`, `payment-status.tsx` | If the repeated account is inactive and none was asked for, leave the account empty. |
| TD-25 | **Round trips grow with the cart while locks are held.** Order lines are inserted one by one; reserving locks and updates each stock holder in turn. | L | `OrderPlacer.InsertLinesAsync`, `ReservationWriter` | One `INSERT ... SELECT` for the lines. For the holders keep the ascending lock order and measure before batching. |
| TD-26 | **Lists and search cost the whole set.** Order and catalogue lists count and page in two queries; the staff search reads every order twice with `CHARINDEX`; the catalogue search uses `Contains` and loads the category tree on each filtered request. | L | `ListOrders`, `SearchProductsHandler` | `COUNT(*) OVER()` for one pass, a cached category tree, and full-text or a prefix search when the tables grow. |
| TD-27 | **An upload holds the file several times.** The form buffer, a `MemoryStream` and `ToArray` copy up to 5 MB each, and the file is hashed twice. | L | `UploadProof`, `IdempotencyFilter.HashFormAsync` | Stream to disk and hash while copying; reuse the hash. |
| TD-28 | **A moderate advisory in the Node tree.** `semver` has a denial of service in range parsing. | L | `npm audit --omit=dev` | `npm audit fix` and run the suites. |
| TD-04 | **Rate limiting is per process.** A dictionary behind one `lock`, swept in O(n) inside it. Two replicas double every limit and a restart resets them. | M | `MemoryRateLimitStore` | Phase 7 (section 6.3). |
| TD-06 | **Anonymous writes create rows.** Each new visitor token that sets a line creates a cart. The purge exists but has no metric, and it still runs in Node. | M | `CartLinesWriter.CreateCart`, `SP_Retention_Purge` | Cap creations per address per hour; publish the purge counters. |
| TD-10 | **The .NET tests share one database** and clean up by hand, so they cannot run in parallel and a missed table breaks a later class. | M | `[Collection(SharedDatabase.Name)]` | A database per collection or `Respawn`, then parallel collections. |
| TD-18 | **The card has never met the provider.** Built end to end and off; the shape of the webhook comes from documentation, so a live key is refused at start-up. | M | `Payments/Infrastructure/Cards`, ADR-0042 | Test keys, then SEC-08. |
| TD-11 | **Secret scanner noise** from dummy literals in tests, answered by a growing allowlist. | L | `.gitleaks.toml` | Build such values at run time. |
| TD-12 | **A flaky Windows job** seen once. | L | PR 141 | Replace the timing dependency with a condition wait if it returns. |
| TD-13 | **Raw SQL with column aliases matched by hand.** A rename compiles and fails at run time. | L | Cart, payments and identity contexts | Keep the SQL; make sure each query runs in one test. |
| TD-14 | **Repeated wiring.** The connection string is resolved eleven times in `Program.cs`. | L | `Program.cs` | One registration method for data access. |

## 3. Debt the next phases will create

| Id | Future debt | Risk if ignored | Phase that settles it |
|---|---|---|---|
| FD-03 | **No outbox.** Notifications need to be atomic with the change that causes them. | Lost or double messages once there is a consumer. | Build it with the first consumer. |
| FD-04 | **Three jobs still run in Node:** purge, amount reconciliation and proof sweep. | They stop the day Express is switched off; carts, keys and proof files with bank data pile up. | **7**, before **8**. |
| FD-05 | **Retiring procedures retires their tests.** | Edge cases that only tSQLt covered disappear without notice. | A test file is deleted only when its equivalent passes. |
| FD-10 | **Invariants held by the database.** Closing the move removes the last programs. | A rule enforced today by a procedure is silently lost. | **8.** List each one and give it a constraint, an index or a tested rule. |
| FD-11 | **Two replicas need more than the job lock:** the rate limit (TD-04), the reconciliation (TD-20) and the proof volume, which is local to one host. | A second instance behaves differently from the first. | **7.** Object storage for proofs, shared limit. |
| FD-06 | **Pickup slots add a second counter** next to stock. | Deadlocks or overbooked slots. | **9.** One documented lock order: slot, then stock in ascending id. |
| FD-07 | **A public storefront changes the traffic.** Every catalogue request reaches SQL today and nothing sends an `ETag` or a cache header for it. | Anonymous reads compete with checkout. | **10.** Short cache with `ETag`, CDN for images. |
| FD-08 | **Drops concentrate writers on few `Variants` rows.** | One row lock serialises everyone. | **11.** Load test first; stock buckets only if it shows the need. |
| FD-09 | **The ERP will write stock.** | Drift if it bypasses reservations. | **13.** One inventory ledger service. |
| FD-12 | **A second card provider** needs the changes listed in ADR-0044: the provider of each payment is stored, but the settings and the pause are one for the deployment. | A rushed second adapter that breaks the first. | Only once one is chosen. |

## 4. Security

**Sound, keep it so**

- HMAC-SHA256 only, key rotation, zero clock skew; a token version per account checked on staff requests and on writes.
- Refresh tokens stored as hashes, rotated, with reuse detection; progressive lock of an account in one statement.
- Roles at the route and ownership inside the query, so another person's object answers as missing.
- Webhook signature, proofs validated by content, stored under a server name, never overwritten.
- Idempotency keyed by account or visitor with a request hash; the audit log does not keep account numbers.

**Open**

| Id | Finding | Sev | Fix |
|---|---|---|---|
| SEC-02 | Neither nginx nor the .NET API sends `Strict-Transport-Security`. | M | Set it where TLS ends and test it. |
| SEC-08 | Webhook replay protection has to be proven against a real delivery. | M | Acceptance criterion of TD-18, with a captured event replayed. |
| SEC-10 | Argon2id takes 19 MiB per hash and nothing caps how many run at once; only the rate limit stands between a login flood and the memory of the process. | L | A `SemaphoreSlim` sized to the cores. |
| SEC-04 | One HMAC secret is shared by both backends. | L | Asymmetric keys once Express stops verifying. |

## 5. Edge cases

| Case | What happens today | Verdict |
|---|---|---|
| The last account is removed while the customer is in checkout | Refused with `DEPOSIT_UNAVAILABLE_NO_ACCOUNT`; the screen asks for the methods again | Handled, tried on screen |
| The last account is removed between the check and the insert | An order with no account; the payment screen asks to get in touch | Accepted: the check takes no lock |
| Card off, home delivery, no active account | There is no way to pay | Accepted; the panel warns |
| Double click or ten simultaneous confirmations | One order | Handled, tested |
| Two operators approve the same deposit | The second is a no-op | Handled |
| Money arrives after the order expired, or with another amount | A refund is opened; the payment is not approved | Handled |
| A coupon covers the whole cart | No order is created | Handled, tested |
| Slip with the same number at two banks | The second is refused | TD-21 |
| Deposit dated next month | Accepted | TD-22 |
| Retry after the stored account was removed | 404 | TD-24 |
| Two tabs renew the session at once | Both signed out **[not reproduced]** | TD-19 |
| A charge makes the confirmation throw | The rest of that pass is skipped; the random order lets others through later | TD-20 |
| More than 100 unpaid orders due at once | The second query gets `TOP (0)`: orders left without a new attempt wait until the backlog clears, 100 a minute | Accept, or give each query its own batch |
| Very large backlog of expired reservations | Released in one transaction with no batch limit | Batch it before drops (FD-08) |

## 6. Concurrency, parallelism and complexity

### 6.1 What the code already does well

- Stock holders are locked in ascending id order, the cart row first; one conditional update decides "all or nothing", with a check constraint behind it.
- Unique indexes back one open attempt and one approved payment per order, one active reservation per cart and one stock exit per order.
- No transaction stays open while the card provider answers.
- Jobs cancel one order per transaction and check again under the lock.
- `READ_COMMITTED_SNAPSHOT` is on, so reads do not wait for writers.

### 6.2 Parallelism

- **Reconciliation** is the one place that waits on the network in a loop. `Parallel.ForEachAsync` with four at a time and one scope each takes the worst case from about 500 s to about 130 s.
- **Do not parallelise inside one `DbContext`**, nor the writes of a transaction.
- **Independent reads** (order detail, dashboard) can use one context each with `Task.WhenAll`; there is none today. Measure first: it spends more pool connections per request.
- **Expiry** can stay sequential: it is bounded and nobody waits for it.

### 6.3 Rate limiting across replicas

Keep the coarse limit in nginx. In the process, replace the global lock by a `ConcurrentDictionary` with `Interlocked` counters. For the few sensitive routes (sign-in, checkout, upload) use a shared counter when there is a second replica: a SQL row updated in one statement needs no new infrastructure.

### 6.4 Time and space

| Operation | Today | Better | Worth it |
|---|---|---|---|
| Place an order | `n` line inserts and the cart read twice with a coupon, under locks | Constant round trips | Yes, cheap |
| Reserve stock | `2h` round trips for `h` holders, under locks | One ordered statement | Measure first |
| Catalogue list | Two aggregations over every match, O(N log N); `%text%` scan | One pass, cache, `ETag` | Before phase 10 |
| Staff order search | Two full scans | `COUNT(*) OVER()` halves it | When orders grow |
| Deep pages (`OFFSET`) | O(skip) | Seek by the last id instead | Not yet |
| Rate limit sweep | O(k) keys under a global lock | No sweep in the request path | Phase 7 |
| Proof upload | About three copies of 5 MB per request | Streaming, constant buffer | With object storage |
| Release reservations | One unbounded transaction | Fixed batches | Before phase 11 |
| Main bundle | 146 kB gzip in one chunk | Split by route what a visitor does not need | Low |

## 7. Next steps

| Step | Work | Closes |
|---|---|---|
| 1 | Session renewal across tabs | TD-19 |
| 2 | Account chosen with the proof, date checked, bank list on the server | TD-21, TD-22, TD-23, TD-24 |
| 3 | Reconciliation with lock, per-charge error and bounded parallelism | TD-20 |
| 4 | Small wins: lines in one insert, HSTS, `semver` | TD-25, SEC-02, TD-28 |
| 5 | **7 · Platform and scale**: the three Node jobs, shared limit, object storage, retention | TD-04, TD-06, FD-04, FD-11 |
| 6 | **8 · Closure**: export and `admin/system` in .NET, Express removed | FD-05, FD-10, TD-14 |
| 7 | A load test (200 carts over 20 hot variants) before phases 10 and 11 | FD-07, FD-08 |

Steps 1 to 4 are small and independent of each other. The order of the phases is the one in the [roadmap](../progress/ROADMAP.md).

## 8. How to keep this document honest

- Each item has an id; the pull request that fixes one names it.
- An item marked **[not reproduced]** is reproduced by a test before it is fixed, or removed.
- Review at the start of every phase: close what is done, re-rate what changed, add what the phase created.

## 9. Debt already worked

| Id | What was done | Where |
|---|---|---|
| TD-01, FD-01 | Checkout, order and payment method list served by .NET: a cart has one writer and one reader, and the SQL copy of the pricing rules is gone. | PR 150, PR 152 |
| TD-02 | No C# code calls a procedure that changes state: releasing a reservation, cancelling and expiring are C#. | PR 155, PR 165 |
| TD-03 | Every payment write and read served by .NET: proofs, review, cash, refunds and expiry. | PR 158 to PR 165 |
| FD-02 | The money rules left SQL; 18 procedures retired. | PR 165, `V0070` |
| TD-05, SEC-01 | A visitor counts against its token and against its address. | `RateLimitFilter` |
| TD-07 | `GET /health/ready` checks the database; `live` checks nothing. | `DatabaseReadyCheck` |
| TD-08 | Connection retry, timeouts and a 503 with `Retry-After` when the database is busy (deadlock retries already existed). | `DatabaseSettings`, `DatabaseBusyExceptionHandler` |
| TD-09 | `Max Pool Size` set and documented. | `DatabaseSettings` |
| TD-10 (speed) | The loose requests of the suite share one host: the CI job went from about 30 minutes to about 4. Isolation stays open. | PR 154 |
| TD-15 | Roadmap, status and design documents brought in line with the code. | PR 166, PR 168 |
| TD-16, TD-17 | Unreachable Express reads and a procedure only tests called were removed. | PR 155, `V0060` |
| SEC-03, SEC-09 | A token version per account revokes access tokens before they expire. | ADR-0043, `V0061` |
| SEC-05 | The nginx log format does not print the cart token. | `nginx.conf` |
| SEC-06 | Two accounts with the same idempotency key get their own answers. | `CartLinesTests` |
| SEC-07 | NuGet audit on every restore; any warning fails the build. | `Directory.Build.props` |

Worked without an id, after the phases:

| Change | Where |
|---|---|
| One strategy per payment kind, in the checkout and the screens | PR 167, ADR-0044 |
| Screen to administer the bank accounts, with the bank chosen from a list; a repeat explains itself | PR 169 |
| The deposit is not offered without an active account | PR 169 |
| A rejected request renews its idempotency key in every form, so the corrected one is not answered 422 | PR 170 |
| The checkout asks for the payment methods again after a refusal | PR 171 |
