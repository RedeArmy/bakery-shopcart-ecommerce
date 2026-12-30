# Technical debt review

<!-- cspell:ignore navideno navideño libsodium -->

Audit of the system as it stands on 26 December 2026, at `2d9f817`: phase 6 (payments) closed, one strategy per payment kind, and the bank accounts screen; updated on 28 December 2026 with phase 7: every background job in .NET, the rate limit shared between replicas and the cap on visitor carts, on 29 December 2026 with the purges limited to expired rows and a native password hash, and on 30 December 2026 with Express and the procedures gone and the review of the invariants they held (FD-10, section 10) and of SEC-13, TD-13 and TD-14. It lists the debt that exists today, the debt the next phases will create if nothing is done, the debt already worked, and what follows from reading the code on security, concurrency, parallelism, complexity and edge cases. Every item names the file or object it comes from.

**How far this goes.** The findings come from reading the code, its tests and its configuration, plus the dependency audits and the size of the built frontend. No penetration test or profiler was run. One load test was run, on the sign-in alone (28 December 2026, the figures are in [PR 180](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/180)) and repeated after the change of hashing library ([PR 185](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/185)). Items marked **[not reproduced]** follow from the code and have not been provoked against a running system.

## 1. Where the system stands

Figures measured again on 30 December 2026.

| Area | State |
|---|---|
| .NET API | The whole API. 1 530 tests |
| Frontend | React, 741 tests. Main bundle 462 kB (147 kB gzip), dashboard page 446 kB (129 kB gzip) in its own chunk |
| Database | SQL Server, 78 migrations, 12 views, 10 triggers, no stored procedure or function; 104 tSQLt tests |
| Jobs | All of them in .NET, like the migration runner |
| Quality gates | CI checks on every pull request, tSQLt, architecture tests, gitleaks, SonarCloud |
| Dependencies | `npm audit` reports no finding, development tools included; CI checks only production (`--omit=dev`). NuGet audit fails the build on any warning |

The money moved to .NET with its locks intact and with a unique index behind each rule that matters. What is left is small and specific: a card that has never met its provider and proofs kept on a local volume.

## 2. Debt that exists today

Severity: **H** will hurt in production or blocks a phase, **M** slows the team or hides risk, **L** tidy-up. Nothing is rated H.

| Id | Debt | Sev | Evidence | Proposed fix |
|---|---|---|---|---|
| TD-26 | **The catalogue costs the whole set.** It counts and pages in two queries, `%text%` scans and the category tree is loaded on each filtered request. Measured: 11 to 14 ms with 120 products, 44 to 71 ms with 5 000. | L | `SearchProductsHandler` | Nothing while the catalogue is in the hundreds. Past that: one pass, and full-text or a prefix search. |
| TD-18 | **The card has never met the provider.** Built end to end and off; the shape of the webhook comes from documentation, so a live key is refused at start-up. | M | `Payments/Infrastructure/Cards`, ADR-0042 | Test keys, then SEC-08. |
| TD-12 | **A flaky Windows job** seen once. | L | PR 141 | Replace the timing dependency with a condition wait if it returns. |
| TD-31 | **The history of schema changes is never deleted**, and `RetentionDdlHistoryDays` is still seeded but no longer read. It grows only with deployments. | L | `DdlHistory`, `S0006` | Leave it, or have the migration runner purge it, never the application. |

## 3. Debt the next phases will create

| Id | Future debt | Risk if ignored | Phase that settles it |
|---|---|---|---|
| FD-03 | **No outbox.** Notifications need to be atomic with the change that causes them. | Lost or double messages once there is a consumer. | Build it with the first consumer. |
| FD-11 | **Two replicas need more than the job lock:** the proof volume is local to one host. | A second instance on another host does not see the proofs. | **7.** Object storage for proofs. |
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
- The routes that protect against guessing keep one rate limit for every replica, keyed by a hash, so the table holds no address.
- The application account deletes the rows of the purged tables only once they have expired, through views.

**Open**

| Id | Finding | Sev | Fix |
|---|---|---|---|
| SEC-08 | Webhook replay protection has to be proven against a real delivery. | M | Acceptance criterion of TD-18, with a captured event replayed. |
| SEC-12 | The application account can change the counters of the shared rate limit, so whoever controls the application can reset its own limits. Accepted on 28 December 2026. | L | A separate account for the counters, if the application account is ever split. |
| SEC-13 | The application account can change the columns that decide the expiry and then delete through the view. Reproduced on 30 December 2026 with its roles: the cart of an account turned into an old visitor cart, a live reservation and a live idempotency key, each deleted; the direct delete is refused. The same account can already change prices and stock, so deleting adds little. | L | Accepted on 30 December 2026. If the account is ever split, triggers for the writer role would refuse to move those dates to the past or to clear `IDUser` and `IDOrder`. |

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
| More than 100 unpaid orders due at once | The second query gets `TOP (0)`: orders left without a new attempt wait until the backlog clears, 100 a minute | Accept, or give each query its own batch |
| Very large backlog of expired reservations | Released in one transaction with no batch limit | Batch it before drops (FD-08) |
| Many people behind one address open a first cart in the same hour | From the 61st on they are answered 429 until the hour ends | Accepted; raise `CART_CREATIONS_PER_HOUR` |
| A visitor without a cart asks for more units than there are, many times | Each attempt counts against the cap, although no cart is created | Accepted: the check runs before the stock is read |
| The shared counter does not answer | Each replica counts on its own, and the failure is logged | Accepted: signing in does not depend on it to be refused |

## 6. Concurrency, parallelism and complexity

### 6.1 What the code already does well

- Stock holders are locked in ascending id order, the cart row first; one conditional update decides "all or nothing", with a check constraint behind it.
- Unique indexes back one open attempt and one approved payment per order, one active reservation per cart and one stock exit per order.
- No transaction stays open while the card provider answers.
- Jobs cancel one order per transaction and check again under the lock.
- `READ_COMMITTED_SNAPSHOT` is on, so reads do not wait for writers.

### 6.2 Parallelism

- **Reconciliation** is the one place that waits on the network in a loop: it asks four charges at a time, one scope each, which takes the worst case from about 500 s to about 130 s.
- **Do not parallelise inside one `DbContext`**, nor the writes of a transaction.
- **Independent reads** (order detail, dashboard) can use one context each with `Task.WhenAll`; there is none today. Measure first: it spends more pool connections per request.
- **Expiry** can stay sequential: it is bounded and nobody waits for it.

### 6.3 Rate limiting across replicas

Done: the coarse limit stays in nginx, the in-process store is a `ConcurrentDictionary` and the sensitive routes share a SQL counter ([ADR-0010](../adr/0010-layered-rate-limiting.md)).

### 6.4 Time and space

| Operation | Today | Better | Worth it |
|---|---|---|---|
| Place an order | The cart is read twice with a coupon, under locks | Read once | No: the second read sees the uses counted by others |
| Reserve stock | Constant round trips; the locks are still taken one by one, in ascending order, inside one batch | Nothing to do | Done |
| Catalogue list | Two aggregations over every match, O(N log N); `%text%` scan | One pass, cache, `ETag` | Before phase 10 |
| Staff order search | One scan of every order | Full-text or a prefix search | When orders grow past the hundreds of thousands. An index did not help |
| Deep pages (`OFFSET`) | O(skip) | Seek by the last id instead | Not yet |
| Proof upload | Two copies of 5 MB per request | Streaming, constant buffer | With object storage |
| Release reservations | One unbounded transaction | Fixed batches | Before phase 11 |
| Main bundle | 146 kB gzip in one chunk | Split by route what a visitor does not need | Low |

## 7. Next steps

| Step | Work | Closes |
|---|---|---|
| 1 | **7 · Platform and scale**: object storage for the proofs, once a provider is chosen | FD-11 |
| 2 | A load test (200 carts over 20 hot variants) before phases 10 and 11 | FD-07, FD-08 |

The order of the phases is the one in the [roadmap](../progress/ROADMAP.md).

## 8. How to keep this document honest

- Each item has an id; the pull request that fixes one names it.
- An item marked **[not reproduced]** is reproduced by a test before it is fixed, or removed.
- Review at the start of every phase: close what is done, re-rate what changed, add what the phase created.

## 9. Debt already worked

| Id | What was done | Where |
|---|---|---|
| TD-11 | The unit tests generate their dummy secrets when they run, so the scanner has no list of exceptions. What it found in the history is ignored by exact fingerprint. | `.gitleaksignore`, `AdminListBranchesTests` |
| TD-27 | The upload reads the file into an array of its exact size: for 5 MB the endpoint allocates 5 MB instead of 10. The form is still kept in memory and hashed again; streaming waits for the object storage (FD-11). | `UploadProof` |
| TD-13 | Every place in `dotnet/src` that sends SQL written by hand runs in the Host tests (236 places, measured on 30 December 2026 by tracing the commands of a full run), so a renamed column fails a test. The measurement is not repeated by the CI. | Host tests |
| TD-14 | The connection string is resolved in one place, `ApplicationDatabase`, for the modules, the readiness check and the stores of the host. | `ApplicationDatabase`, `Program.cs` |
| TD-34 | The insert of the order lines returns what it wrote, and an order whose lines do not add up to its header is refused inside the transaction. | `OrderPlacer`, `CheckoutConfirmTests` |
| TD-35 | The limit of deposit attempts is tested for a new attempt, on both sides of the limit, and for a proof. | `PaymentWritesTests` |
| FD-05 | Every procedure and function is retired; there is no more SQL whose tests can be lost with it. | `V0078`, [PR 191](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/191) |
| FD-10 | The rules of the retired procedures were listed and matched with what holds them today. Two needed work (TD-34, TD-35), done the same day. | Section 10 |
| SEC-04 | Express is gone, so one backend signs and verifies the access tokens. | [PR 188](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/188) |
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
| TD-19 | Tabs renew the session in turns, so two of them no longer look like a reused token; a 429 or a 5xx during the renewal no longer forgets the session. Where the browser has no Web Locks (a page without HTTPS) tabs still renew on their own. | `shared/auth/session.ts` |
| TD-20 | Card reconciliation runs in one replica at a time, a charge that fails is logged without stopping the rest, and four are asked at once. A stray cancellation no longer stops the job. | `CardReconciliation` |
| TD-21 | The proof form asks which account received the deposit and the review shows its bank and number, so a slip number is unique per account. A deposit stored without account still blocks its number everywhere. | `DepositWriter`, `ProofForm` |
| TD-22 | A deposit is dated between the day of the order and today, in Guatemala; the server decides and the form says it first. | `DepositWriter`, `ProofForm` |
| TD-23 | The server accepts only the banks of the list, the same one the screen offers (a test compares them); an older name can be kept. A repeat of a removed account asks to reactivate it. | `BankAccountRules` |
| TD-24 | A new attempt repeats the previous account only while it is active; otherwise it is chosen with the proof. | `DepositWriter` |
| TD-28 | `semver` updated to a release without the advisory, and the development tools after it (`vite`, `cross-spawn`, `ws`, `dependency-cruiser` 18, `jsdom` 30). `jsdom` 31 waits: Vitest 5.1.2 cannot read its files. | `package-lock.json` |
| TD-25, TD-26 (staff search) | Order lines and reservations take a constant number of round trips, and the staff search counts and pages in one pass, comparing in upper case byte by byte. p50 on 50 000 orders: starting the checkout of 50 lines from about 240 to 90 ms, confirming it from about 300 to 145 ms, the search from about 150 to between 65 and 95 ms with one pass; the comparison then took its query from about 100 to between 34 and 54 ms in SQL Server. With eight buyers of 20 lines at once, starting went from about 590 to 225 ms. | `OrderPlacer`, `ReservationWriter`, `ListOrders` |
| SEC-02 | The edge sends `Strict-Transport-Security` when the TLS terminator in front says the request came over HTTPS. | `nginx.conf`, `csp.spec.ts` |
| SEC-10 | At most one Argon2id hash per processor runs at a time (19 MiB each); a sign-in or a registration that waits five seconds for its turn is answered 503 `SERVICE_BUSY` with `Retry-After`. | `HashingGate`, `HashingGateTests` |
| FD-04 | Every background job runs in .NET: the data purges, the sweep of orphan proofs and the reconciliation of amounts and inventory. `/admin/system/jobs` and the Express job runner are gone. | [PR 181](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/181), [PR 182](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/182), `V0072`, `V0073`, `V0074` |
| TD-04 | The sensitive routes are limited by one count in the database for every replica, and the in-memory store no longer takes a lock or sweeps on every caller. The other routes are still counted by each replica. | [PR 183](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/183), `V0075` |
| TD-06 | A visitor without a cart counts against its address, 60 times an hour across the replicas, before a row can be created. The cart purge publishes what it deletes and the refusals are counted, as metrics of the `ShopCart` meter. | [PR 184](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/184), `CartCreationCap` |
| TD-32 | The tests that expect a failed start run the entry point of the application. With `WebApplicationFactory` it was a race: in 67 of 600 failed starts the test got `ObjectDisposedException` instead of the validation error, and in none of 600 with the entry point. | [PR 185](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/185), `FailedStart`, `AccessKeyTests`, `AdminListBranchesTests` |
| SEC-11 | The application account no longer deletes from the six tables the purges clean: it deletes through views that hold only the expired rows, with the periods of `Configuration`, which it cannot write, and the clock of the database. Refresh tokens and webhooks are fully covered. For idempotency keys, carts and reservations the account can still change the columns that decide the expiry and delete afterwards, so it protects against a wrong statement and not against whoever controls the account. | [PR 185](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/185), `V0076`, `PurgeJobTests` |
| TD-29 | Argon2id runs in `libsodium` through `NSec.Cryptography` instead of the managed `Konscious`, with the same parameters and format; the hashes that Express stored still verify. On 4 CPUs a hash outside the application takes 28 ms instead of 89, and the production image answers about 45 to 53 sign-ins a second instead of 19 to 21 (one run of 25 seconds a level, load generator on the same machine, so indicative). A stored hash with more than one lane or a salt other than 16 bytes no longer verifies; neither backend ever wrote one. | [PR 185](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/185), `Argon2idPasswordHasher`, `SignInTests` |
| TD-33 | The retention rules are written once: the purge jobs delete what the `VW_Purge_*` views hold, and no longer read the periods from `Configuration` themselves. The cart purge locks by key the rows the view names and asks the view again with them locked. | `CartRetentionPurge`, `PurgeJobTests` |
| TD-30 | Every background job publishes its runs by outcome and how long they took, the items a run could not handle, and every purge what it removed. | `RecurringJob`, `ShopCartMetrics`, `JobMetricsTests` |
| TD-10 (isolation) | Each test class gets its own copy of the schema, restored from a template on one SQL Server, and the classes run in parallel: the whole suite went from 13 min 53 s to 10 min 36 s on 4 CPUs. The clean-ups by hand stay, now only between the tests of a class. | `DatabaseServer`, `ShopCartDatabaseFixture` |

Worked without an id, after the phases:

| Change | Where |
|---|---|
| The catalogue search ignores accents: `navideno` finds `navideño`, and `ñ` counts as `n` | `SearchProductsHandler` |
| One strategy per payment kind, in the checkout and the screens | PR 167, ADR-0044 |
| Screen to administer the bank accounts, with the bank chosen from a list; a repeat explains itself | PR 169 |
| The deposit is not offered without an active account | PR 169 |
| A rejected request renews its idempotency key in every form, so the corrected one is not answered 422 | PR 170 |
| The checkout asks for the payment methods again after a refusal | PR 171 |

## 10. Invariants of the retired procedures (FD-10)

Reviewed on 30 December 2026. The last version of the 132 programmable objects was recovered from the history of the repository, and their 317 `THROW` statements (212 different messages) were compared with the C# code, the constraints and the triggers.

| Rule of the procedures | What holds it today |
|---|---|
| Only an active administrator, or active staff, can make the change | `RunAsAdministratorAsync`, `RunAsStaffAsync`, the active role in the order writers and the staff check of the payment review, inside the transaction |
| Uniqueness, ranges and the arithmetic of each row | Unique indexes and check constraints |
| Order and payment transitions; append-only histories and frozen amounts | Triggers |
| Stock is never oversold | One conditional update in ascending order, `CK_Variants_ReservedVsOnHand` and the concurrency tests |
| The audit entry is written with the change | Every area that the procedures audited still records it, the reconciliation included |
| Token rotation, reuse detection and lock of an account | `SessionStore` |
| The card method cannot be edited or removed | Replaced on purpose: an administrator pauses it from the panel (ADR-0042) |
| The lines add up to the header of the order | The insert of the lines returns its sums and the order is refused if they differ (TD-34) |
| Limit of deposit attempts | `DepositWriter`, tested (TD-35) |

**Limits of the review.** It follows from reading the code and no rule was provoked against a running system. The messages that only describe the shape of a request (required fields, page sizes, allowed values) were not compared one by one: the handlers validate the contract. A message found word for word in C# was taken as kept, without checking every route that reaches it.
