# Technical debt review

<!-- cspell:ignore navideno navideño libsodium DIACO -->

Audit of the system as it stands on 26 December 2026, at `2d9f817`: phase 6 (payments) closed, one strategy per payment kind, and the bank accounts screen; updated on 28 December 2026 with phase 7: every background job in .NET, the rate limit shared between replicas and the cap on visitor carts, on 29 December 2026 with the purges limited to expired rows and a native password hash, and on 30 December 2026 with Express and the procedures gone and the review of the invariants they held (FD-10, section 10) and of SEC-13, TD-13 and TD-14, on 1 January 2027 with the third wave (outbox and mail, account recovery, product photos and shop settings); and audited again on 30 December 2026, at `1a7aa6b`, with a different question: what stands between this code and a shop that takes real money. It lists the debt that exists today, the debt the next phases will create if nothing is done, the debt already worked, and what follows from reading the code on security, concurrency, parallelism, complexity and edge cases. Every item names the file or object it comes from.

**How far this goes.** The findings come from reading the code, its tests and its configuration, plus the dependency audits and the size of the built frontend. No penetration test or profiler was run. One load test was run, on the sign-in alone (28 December 2026, the figures are in [PR 180](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/180)) and repeated after the change of hashing library ([PR 185](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/185)). Items marked **[not reproduced]** follow from the code and have not been provoked against a running system.

The audit for production read the deployment files, the public surfaces (sign-in, sessions, tracking, webhook, proofs, checkout) and searched the code for what a shop needs and this one lacks. It did not re-read every line, run a penetration test, measure the frontend in a browser or give legal advice. Two findings were provoked: SEC-14 with a temporary test and TD-36 with a temporary nginx. Both were fixed the same day (section 9).

## 1. Where the system stands

Figures measured again on 1 January 2027.

| Area | State |
|---|---|
| .NET API | The whole API. 1 571 tests |
| Frontend | React, 766 tests. Main bundle 462 kB (147 kB gzip), dashboard page 446 kB (129 kB gzip) in its own chunk |
| Database | SQL Server, 82 migrations, 15 views, 10 triggers, no stored procedure or function; 104 tSQLt tests |
| Jobs | All of them in .NET, like the migration runner |
| Quality gates | CI checks on every pull request, tSQLt, architecture tests, gitleaks, SonarCloud |
| Dependencies | `npm audit` reports no finding, development tools included; CI checks only production (`--omit=dev`). NuGet audit fails the build on any warning |

The money moved to .NET with its locks intact and with a unique index behind each rule that matters. The code of the shop is in good shape; what is missing is around it. **It is not ready for production.** It runs well on one machine for a demonstration.

| Dimension | State | What decides it |
|---|---|---|
| Money and stock integrity | Strong | Constraints, locks, idempotency, concurrency tests. Unpaid cash orders are limited, not eliminated (SEC-18) |
| Code, tests and pipeline | Strong | Modular .NET, architecture tests, 17 checks on every pull request |
| Application security | Good | SEC-18 and SEC-19 |
| Deployment and operations | Not started | No TLS, no production environment, no automated backup, no alert (TD-37 to TD-40) |
| Customer journey | Built, not proven | Mail, recovery and photos exist but no mail has left through a real provider (TD-54) |
| Legal and fiscal | Started | Draft policies accepted at checkout (TD-44); no electronic invoice (TD-45) |
| Findability and accessibility | Weak | One title for every page, no sitemap, no accessibility check (TD-50) |

## 2. Debt that exists today

Severity: **H** will hurt in production or blocks a phase, **M** slows the team or hides risk, **L** tidy-up. The rows rated H block a public launch.

| Id | Debt | Sev | Evidence | Proposed fix |
|---|---|---|---|---|
| TD-26 | **The catalogue costs the whole set.** It counts and pages in two queries, `%text%` scans and the category tree is loaded on each filtered request. Measured: 11 to 14 ms with 120 products, 44 to 71 ms with 5 000. | L | `SearchProductsHandler` | Nothing while the catalogue is in the hundreds. Past that: one pass, and full-text or a prefix search. |
| TD-18 | **The card has never met the provider.** Built end to end and off; the shape of the webhook comes from documentation, so a live key is refused at start-up. | M | `Payments/Infrastructure/Cards`, ADR-0042 | Test keys, then SEC-08. |
| TD-12 | **A flaky Windows job** seen once. | L | PR 141 | Replace the timing dependency with a condition wait if it returns. |
| TD-31 | **The history of schema changes is never deleted**, and `RetentionDdlHistoryDays` is still seeded but no longer read. It grows only with deployments. | L | `DdlHistory`, `S0006` | Leave it, or have the migration runner purge it, never the application. |
| TD-37 | **It has never been deployed.** There is a guide for free tiers, the API image is published from `main` and the API can stand behind Vercel ([ADR-0048](../adr/0048-the-api-behind-a-proxy-that-is-not-nginx.md)), but none of it has run on those services: no domain, no staging, and the free plan of Vercel forbids commercial use. | H | [guide](../operations/deployment-free-tier.md) | Deploy it, go through the checks of the guide and correct what they find; a plan that allows selling before it sells. |
| TD-39 | **No backup has been taken and no restore rehearsed.** There are procedures for the free tiers and `--copy-proofs` ([ADR-0049](../adr/0049-watching-and-backing-up-a-deployment-on-free-tiers.md)), but the copies run by hand, the export of the database was never tried and the drill needs a deployment. | H | [runbook](../operations/runbook.md#backups-of-a-deployment-on-free-tiers) | With TD-37: do the drill, write down its time and schedule the copies. |
| TD-40 | **Little would be noticed.** The browser reports its errors to the log of the API and the `uptime` workflow checks the web hourly and the API daily, but nothing is deployed to check, nobody reads the log by itself and there is no alert on errors, job runs or storage. | H | `uptime.yml`, `ReportClientErrorEndpoint` | With TD-37: set `SHOP_URL` and raise alerts from the logs and metrics in the platform. |
| TD-53 | **The free database cannot stay on all month.** It has 100 000 vCore seconds, about 55 hours at half a vCore, and pauses after 15 idle minutes. Any request to the API wakes it and its jobs query the database, so a few visits spread over the day, a bot or an open `/health/ready` use it up; then the shop is down until the next month. | H | `RecurringJob`, `EdgeMiddleware`, [ADR-0049](../adr/0049-watching-and-backing-up-a-deployment-on-free-tiers.md) | Measure the use in the first week. Before selling: a paid database, or jobs that run on a schedule instead of on every start. |
| TD-54 | **No mail has gone out through a real provider**, and no photo to a real bucket. Both adapters are tested against a folder and a local directory; the SMTP connection and the S3 upload of the photos have never been tried. | H | `SmtpMailSender`, `S3ImageStore` | With TD-37: send one of each kind and upload a photo; choose the sending domain. |
| TD-44 | **The policies are drafts.** The pages are published and accepted at registration and checkout, but they lack the business data and no one who knows the consumer law has reviewed them. Whether the terms must be registered with DIACO is unanswered. | H | `features/legal/model/documents.ts` | Fill the placeholders, have the text reviewed, ask DIACO, and change the version in both places. |
| TD-45 | **No invoice.** The shop computes VAT and issues no electronic invoice (FEL), and asks for no tax number. **To confirm with an accountant** before launch. | H | `Orders`, checkout | A certifier behind a port, fed by the outbox; a manual process while there are few orders, if the accountant accepts it. |
| TD-46 | **A day has no capacity and no day is closed.** Holidays, Sundays or a full oven are accepted like any date. | M | `DeliveryWindow`, `OrderPlacer` | Closed days and a limit per day now; slots in phase 9 (FD-06). |
| TD-48 | **Delivery has one price for the whole country**: any department is accepted at the same cost. | M | `OrderPlacer`, `CreateAddress` | Zones with their price and lead time, and refuse what the shop cannot reach. |
| TD-50 | **Weak for search engines and for assistive technology.** Every page has the same title, there is no sitemap or structured data, the catalogue is rendered in the browser and nothing checks accessibility. | M | `frontend/index.html`, `tests/e2e` | Title and description per page, sitemap, product structured data, axe in the browser tests; server rendering with phase 10. |
| TD-51 | **Documents describe a system that is gone.** The system overview, the HLD, the threat model and the runbook still speak of Express; the ASVS list has HSTS and retention as open; G-13, G-14 and G-16 of the threat model are done. | M | `docs/architecture`, `docs/security`, runbook | One pass, before an outsider or a new operator relies on them. |

## 3. Debt the next phases will create

| Id | Future debt | Risk if ignored | Phase that settles it |
|---|---|---|---|
| FD-11 | **Two replicas need more than the job lock:** the proof volume is local to one host, unless the proofs go to a bucket ([ADR-0046](../adr/0046-payment-proofs-in-s3-compatible-storage.md)). | A second instance on another host does not see the proofs. | **7.** Set `PAYMENT_PROOFS_S3_*` in that deployment. |
| FD-06 | **Pickup slots add a second counter** next to stock. | Deadlocks or overbooked slots. | **9.** One documented lock order: slot, then stock in ascending id. |
| FD-07 | **A public storefront changes the traffic.** Every catalogue request reaches SQL today and nothing sends an `ETag` or a cache header for it. | Anonymous reads compete with checkout. | **10.** Short cache with `ETag`, CDN for images. |
| FD-08 | **Drops concentrate writers on few `Variants` rows.** | One row lock serialises everyone. | **11.** Load test first; stock buckets only if it shows the need. |
| FD-09 | **The ERP will write stock.** | Drift if it bypasses reservations. | **13.** One inventory ledger service. |
| FD-12 | **A second card provider** needs the changes listed in ADR-0044: the provider of each payment is stored, but the settings and the pause are one for the deployment. | A rushed second adapter that breaks the first. | Only once one is chosen. |
| FD-14 | **Server rendering changes the session and the content policy.** | A token in server memory shared between visitors, or a policy loosened to make it work. | **10.** Decide it in an ADR before the first line. |
| FD-15 | **One database server is the whole shop.** | A failure of the host is an outage until the last backup is restored. | With TD-37: Azure SQL is a managed database; the recovery time is accepted once the drill of TD-39 measures it. |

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
| SEC-18 | **One cash order can still hold all the stock of a product for up to 60 days.** The limits of SEC-14 count orders, not units, and an address is not verified: one network address can try 10 cash orders a day with invented e-mails. The screen never sends a date, so only a direct call reaches the far end of the window. | M | Cap the units of an unpaid order, require a verified e-mail or have the staff confirm large and distant orders. |
| SEC-19 | Through `VW_Customer_Erasure` (V0085) it may also change the name, email and phone of registered customers. Since the password recovery the application account may update `PasswordHash`, so whoever controls the application can take over any account, staff included. It could not set a password before. | M | Nothing below the application without a separate account for identity; keep the change audited and notified. |
| SEC-17 | Base images are taken by tag (`10.0`, `2022-latest`), not by digest, although the ASVS list says pinned. | L | Pin by digest and let Dependabot raise them. |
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
| A cash order is dated years ahead | Refused: at most 60 days after the earliest date | Handled, tested |
| A third unpaid cash order of one person | Refused; another payment method is still offered | Handled, tested |
| An order is dated on a day the bakery is closed | Accepted | TD-46 |
| The host restarts | The containers stay stopped until someone starts them **[not reproduced]** | TD-37 |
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

## 7. Road to production

Each wave ends with something that can be checked. The sizes are pull requests, an estimate and not a measurement.

| Wave | Work | Closes | Done when | PRs |
|---|---|---|---|---|
| 1 | **Close the holes** (done) | SEC-14, SEC-15 and TD-36 | A distant or repeated cash order is refused, each client behind the terminator has its own limit, and GitHub refuses a pushed secret | Done |
| 2 | **Put it somewhere** (built; deployment postponed) | TD-37, TD-39, TD-40, TD-53, FD-11, FD-15 | A staging site on HTTPS, deployed by CI, survives a restart; a restore was rehearsed; an alert arrived | 1 to 2 left |
| 3 | **Able to sell** (built) | TD-41, FD-03, TD-42, TD-43, TD-47 | A customer receives the confirmation and recovers a password; the owner uploads a photo and changes the payment deadlines | Done; TD-54 left |
| 4 | **Legal** (TD-49 done, TD-44 in draft) | TD-44, TD-45 | Texts reviewed and completed; the accountant agrees with the invoicing | 1 to 2 |
| 5 | **Gate** | TD-51, FD-07, FD-08 | Load test (200 carts over 20 hot variants) on staging, an automated security scan, the browser suite against staging, a week of real orders by invitation | 1 to 2 |

After the launch, in this order: capacity and pickup slots (TD-46, FD-06), delivery zones (TD-48), search and accessibility (TD-50, phase 10), the card (TD-18, SEC-08), drops and the ERP (phases 11 and 13). Cash and deposit are enough to open; the card does not block the launch.

### Decisions only the owner can take

| Decision | Blocks |
|---|---|
| Where it runs and what it may cost a month | Wave 2 |
| Database: Express, Standard or managed | Wave 2 |
| Object storage provider | FD-11, TD-54 |
| Mail provider and the domain it sends from | TD-54 |
| Invoicing: certifier or manual process, after asking the accountant | Wave 4 |
| Area of delivery and days closed | TD-46, TD-48 |

### What would make it a professional shop

Beyond the launch, in order of value for a bakery: real photography of every product; allergens, ingredients and how to keep each one; the date and the slot chosen before the cart, with what is sold out visible; a gift message and a different recipient; order again from the history; notices by WhatsApp, which is where the shop already talks to people; a daily production list for the kitchen; funnel analytics that respect consent; reviews from real buyers.

## 8. How to keep this document honest

- Each item has an id; the pull request that fixes one names it.
- An item marked **[not reproduced]** is reproduced by a test before it is fixed, or removed.
- Review at the start of every phase: close what is done, re-rate what changed, add what the phase created.

## 9. Debt already worked

| Id | What was done | Where |
|---|---|---|
| TD-47 | The payment deadlines and the order limits are changed from the panel, audited; the application account writes only those seven keys, through a view. Delivery is free, so there is no shipping cost to change. | `ShopSettings`, `V0079` |
| TD-41, FD-03, FD-13 | Every notice is recorded with the change that causes it and sent afterwards by a job, so no request waits for the mail server. | `V0080`, `OutboxDispatcher`, [ADR-0050](../adr/0050-notices-through-an-outbox.md) |
| TD-42 | Recovery and change of password and verification of the address, by single-use links. G-08 stays open. | `AccountRecoveryTests`, `V0081`, [ADR-0051](../adr/0051-password-recovery-and-email-verification.md) |
| TD-43 | Photos are uploaded from the panel in three sizes, to a volume or a bucket, and shown in the catalogue. | `ProductPhotoTests`, `V0082`, [ADR-0052](../adr/0052-product-photos.md) |
| TD-49 | A customer downloads their data and erases the account from its page; guest accounts that never bought are purged. | `PersonalDataTests`, `PurgeJobTests`, `V0084`, `V0085`, [ADR-0054](../adr/0054-personal-data-and-terms.md) |
| SEC-16 | Every administrator is told by mail when a bank account that customers pay into is added or changed; it needs a mail server (TD-54). | `BankAccountWriter` |
| SEC-14 | An order is taken at most 60 days after the earliest date (`MaxDeliveryDaysAhead`), one person, by e-mail, has at most two unpaid cash orders (`MaxOpenCashOrders`), and one network address tries at most 10 cash orders a day (`CASH_ORDERS_PER_ADDRESS_PER_DAY`). What it leaves open is SEC-18. | `OrderPlacer`, `CashOrderCap`, `CheckoutConfirmTests` |
| SEC-15 | GitHub's secret scanning, push protection and Dependabot alerts are on, with no open alert when they were turned on (30 December 2026). The pull requests that Dependabot can open for security updates stay off. | Repository settings, outside the code |
| TD-36 | nginx trusts the address and the protocol that a TLS terminator sends only when `TRUSTED_PROXY_CONF` names it. Checked with a temporary nginx: behind a trusted proxy ten clients had their own limits; without one, the header of the client is ignored. It takes effect once the deployment names its terminator (TD-37). | `nginx.conf`, `trusted-proxy.example.conf` |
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
| TD-38 | The edition of the SQL Server container is set by `MSSQL_PID`, `Developer` for development; production uses Azure SQL, and a self-hosted one must choose Express or Standard. | `docker-compose.yml`, [ADR-0049](../adr/0049-watching-and-backing-up-a-deployment-on-free-tiers.md) |
| TD-52 | The migrator no longer stops a new SQL Server. While it waited for the first start to change the default collation, it copied the error log into a table variable; that lives in `tempdb`, whose system tables the change is rebuilding, and the two deadlocked: the server chose the change as victim (error 1205) and shut down (error 3434). It now reads the log as it arrives and creates nothing in `tempdb`. It could happen to any first installation, not only to the tests. Measured on 31 December 2026 on new containers: the old query asked without a pause stopped 7 of 25 servers and the new one none of 18; the real migrator stopped 3 of 10 before and none of 20 after. Another client that creates temporary objects during that step could still cause it. | `SqlServer.ReadStartupAsync`, `MigratorCliTests` |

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
