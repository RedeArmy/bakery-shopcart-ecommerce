# Threat model

What can go wrong in ShopCart, who could make it go wrong, what already stops it and what is still open. It describes the system **as it is today**, with two backends behind one nginx: the .NET backend serves identity, catalogue, branches, addresses, payment methods and bank accounts, and Express still serves the cart, checkout, coupons, inventory, orders, the payments and the dashboard. Card payments and the webhook of the card provider are designed ([ADR-0017](../adr/0017-own-recurrente-adapter.md)) but **not built yet**; the threats that depend on them are marked *Planned*.

It is reviewed when a phase of the move to .NET closes and whenever a new flow handles money or personal data. The checklist that goes with it is [asvs-l2-checklist](asvs-l2-checklist.md); the older, shorter description of the controls is [05-security](../architecture/05-security.md).

## Method

Each critical flow is walked with STRIDE (spoofing, tampering, repudiation, information disclosure, denial of service, elevation of privilege). A threat is listed only if it is plausible for this shop. Each one gets:

- **Status**: *Covered* (a control exists and a test or a configuration proves it), *Partial* (a control exists but has a known hole) or *Open* (nothing stops it yet).
- **Risk**: high, medium or low, from how easy it is and how much it costs (money, personal data, the shop stopping).
- **Gap id** (`G-n`) for everything not covered. The gaps are collected at the end with an owner phase.

## Assets

| Asset | Why it matters |
|---|---|
| Money records: orders, payments, the financial ledger, refunds | A wrong or forged entry is a financial loss and cannot be quietly corrected: the ledger is append-only |
| Customer data: email, name, phone, addresses, order history | Personal data; a leak harms the customers and the shop |
| Payment proofs (bank deposit images and PDFs) | They show bank references and account data |
| Staff and administrator accounts | They can change prices, coupons, bank accounts and refund orders |
| Signing secret of the access token and the pepper of the refresh token | Whoever holds the first can mint any identity; the second protects stored refresh hashes |
| Recurrente keys and the webhook secret (once card payments exist) | They decide which card payments the shop believes |
| Stock and capacity | Overselling a cake the bakery cannot bake is a business failure |
| Availability of the shop on a delivery day | Orders are taken ahead of a date |

## Actors

| Actor | Capability assumed |
|---|---|
| Anonymous visitor | Reads the catalogue, creates a guest session, registers, tries to sign in |
| Customer or guest | Owns a cart, addresses and orders; may try another customer's ids |
| Malicious customer | Tampers with prices, quantities, coupons and the order of requests; races requests |
| Staff (operator) | Reviews deposits, manages orders; account may be phished |
| Administrator | Manages the catalogue, accounts, coupons and bank accounts |
| External attacker | Scans, brute-forces, replays, floods; has no account |
| Compromised dependency or container image | Runs code inside the backend |
| Curious or careless insider | Has repository or log access |

## Trust boundaries and data flows

```
 browser ──HTTPS──> TLS terminator (outside the repository)
                       │ HTTP
                       ▼
                     nginx :8080  (edge rate limit, security headers, 6 MB body limit)
                  ┌────┴─────────────────┐
                  ▼                      ▼
        .NET backend (dotnet_upstream)   Express backend
                  │                      │   ▲ webhook from Recurrente (planned)
                  └──────────┬───────────┘   │
                             ▼               │
                       SQL Server  ◄── private volume or bucket for payment proofs
```

1. **Browser to edge.** Everything the browser sends is untrusted. TLS ends in front of nginx; this repository does not configure it, so HSTS and certificate handling belong to the deployment (G-06). The edge does enforce a content policy and sends a `Permissions-Policy`.
2. **nginx to the backends.** nginx replaces `X-Forwarded-For` with the address it sees, so the client cannot forge it. Both backends trust exactly one hop. The backends are not published on their own ports. On the deployment without nginx the API is reachable by anyone, and believes the client address only from a request that carries the secret of the proxy ([ADR-0048](../adr/0048-the-api-behind-a-proxy-that-is-not-nginx.md)).
3. **Backend to database.** The backends connect as `shopcart_app`, with the roles `shopcart_reader` and `shopcart_writer`. The writer role cannot write what the schema forbids: views with `WITH CHECK OPTION` restrict what a registration or a guest account can insert.
4. **Recurrente to Express (planned).** An outside system will call in; the only authentication will be the Svix signature.
5. **Files.** Proofs are written to a private volume or, when configured, to a private bucket of an outside provider ([ADR-0046](../adr/0046-payment-proofs-in-s3-compatible-storage.md)), never to a static directory. The bucket keys reach every file of that project, so they are secrets of the deployment and nothing else is kept there.

## Flow 1 · Sign-in, sessions and guest accounts

Served by .NET. Staff accounts get a second step after the password. Access token: JWT HS256, 15 minutes. Refresh token: opaque, 7 days, stored as a hash with a pepper, rotated on every use, family revoked on reuse, in an `HttpOnly`, `SameSite=Strict` cookie scoped to `/api/v1/auth`, `Secure` when the public URL is HTTPS.

| # | Threat | Control | Status | Risk |
|---|---|---|---|---|
| 1.1 | **S** Guessing a password online | Lockout in the database after 5 failures with growing waits (2 to 60 minutes), edge limit of 10 requests a minute per address, application limit of 5 a minute | Covered | Medium |
| 1.2 | **S** Credential stuffing spread over many addresses and many emails | Registration refuses passwords known from breaches ([ADR-0040](../adr/0040-breached-password-check.md)); the lockout is per account, so each account is protected; nothing detects one address trying many accounts beyond the limits | Partial (G-09) | Medium |
| 1.3 | **I** Telling whether an email has an account | Sign-in answers the same for an unknown email and a wrong password, and spends the same time on a decoy hash. Registration does say the email exists | Partial (G-08) | Low |
| 1.4 | **S** Stolen refresh token | Rotation on every use and revocation of the whole family on reuse; the cookie is not readable by scripts and is not sent cross-site | Covered | Medium |
| 1.5 | **S** Forged access token | HS256 only (the algorithm in the header is checked, `none` is refused), issuer checked, no clock skew. One shared symmetric secret signs and verifies. Every token carries a `kid` and a second key, only for verifying, allows a rotation without signing anyone out ([ADR-0036](../adr/0036-access-token-key-rotation.md)) | Covered | Medium |
| 1.6 | **E** Access token still works after deactivation or sign-out | The staff requests and every write check that the account is active and that the token has its current version ([ADR-0043](../adr/0043-revocable-access-tokens.md)). The reads of a customer are not checked and last until the token expires (15 minutes) | Covered | Low |
| 1.7 | **E** Staff account taken over by phishing or a reused password | Staff accounts need a second factor (a one-time code from an authenticator app) after the password, set up at the first sign-in ([ADR-0035](../adr/0035-second-factor-for-the-staff.md)). A code is used once, a wrong one counts as a failed attempt, and the secret is stored encrypted. It does not stop a phishing page that relays the code in real time; passkeys would | Covered | Medium |
| 1.8 | **T** Cross-site request forgery on the refresh endpoint | `SameSite=Strict`, cookie path limited to `/api/v1/auth`, and the access token travels in a header, not a cookie | Covered | Low |
| 1.9 | **S** Weak stored passwords after a database leak | Argon2id with a per-password salt; the old Express hashes are read and verified | Covered | Medium |
| 1.10 | **I** Guest account used to read another person's data | A guest is a customer-role account with no password that can be signed into; ownership checks use the id from the token, never from the request | Covered | Medium |
| 1.11 | **R** An administrator denies changing an account | Account status changes are audited with the actor and the previous and new value | Covered | Low |
| 1.12 | **D** Argon2 used to exhaust the server | The hash is memory-hard on purpose; the auth limits cap the rate per address and per account | Partial (G-09) | Medium |

Recovery, verification, notices and photos ([ADR-0050](../adr/0050-notices-through-an-outbox.md) to [0052](../adr/0052-product-photos.md)), added on 1 January 2027:

| Threat | What answers it | State | Risk |
|---|---|---|---|
| **S** A reset link is guessed, reused or read from a log | 32 random bytes, stored as a hash, used once, one hour, in the fragment of the URL | Done | Low |
| **D** A mailbox is flooded by asking for links | One link of each kind every five minutes per account, and the rate limit of sign-in | Done | Low |
| **E** Whoever controls the application sets the password of any account | Nothing below the application: its account may now update `PasswordHash`. The change is audited and the owner is told by mail | Accepted with TD-42 | Medium |
| **T** An upload that is not an image | Only JPEG and WebP by their first bytes, a server name, a size limit, administrator only, `nosniff` and the content policy | Done | Low |

## Flow 2 · Cart, checkout and placing an order

Served by Express. The prices, the VAT, the coupon discount and the stock decision are made inside stored procedures, in one transaction.

| # | Threat | Control | Status | Risk |
|---|---|---|---|---|
| 2.1 | **T** The client sends its own price or discount | The client sends variant ids and quantities only; the server prices from the database and the amounts are decimal strings | Covered | High |
| 2.2 | **T** Reading or changing another customer's cart, order or address (IDOR) | `IDUser` always comes from the token; another customer's resource answers 404, the same as a missing one; IDOR tests exist for the cart, orders, addresses and proofs | Covered | High |
| 2.3 | **T** Overselling by racing two checkouts | Stock is an expiring reservation updated with a conditional statement; the concurrency test runs 50 simultaneous requests | Covered | High |
| 2.4 | **T** Using a coupon twice or above its limit | Conditional update of the usage counter and a per-customer lock; the cart says why a coupon stopped applying | Covered | Medium |
| 2.5 | **T** Replaying a checkout (double click, retry) | Idempotency key at the middleware and unique indexes below it | Covered | High |
| 2.6 | **D** Filling stock with reservations that are never paid | Reservations expire and are released by a job; one reservation per cart | Partial (G-10) | Medium |
| 2.7 | **D** Flooding the API | Edge limit per address (300 a minute), application limits per address and per account | Partial (G-07) | Medium |
| 2.8 | **I** Tracking an order that is not yours | Public tracking needs the order number **and** the email | Covered | Low |

## Flow 3 · Payments

Built: bank deposit with a proof reviewed by staff, and cash on pickup. Planned: card through the hosted Recurrente checkout, where the server never receives a card number.

| # | Threat | Control | Status | Risk |
|---|---|---|---|---|
| 3.1 | **S** A forged "payment succeeded" webhook | Not built. The design requires the Svix signature (HMAC-SHA256 over id, timestamp and body) checked in constant time against the raw body, before any state change | Planned (G-14) | High |
| 3.2 | **T** Replaying a real webhook | Not built. The design requires a five-minute timestamp tolerance and storing the event id so a repeat changes nothing | Planned (G-14) | Medium |
| 3.3 | **T** Paying less than the total, or paying twice | The amount is compared with the order total on the server; a payment moves through a state machine and the ledger only appends | Covered | High |
| 3.4 | **T** Uploading a malicious file as a proof | Size limit, real type from the first bytes, a random storage name, a private volume or bucket, download only through the API with `nosniff` and `CSP: sandbox` (the panel shows the download from a `blob:` address, where the checked type is the protection); files that no payment uses are swept (ADR-0018) | Covered | Medium |
| 3.5 | **T** Reusing the same proof or bank reference on two orders | SHA-256 of the file and a unique live bank reference | Covered | Medium |
| 3.6 | **I** Reading another customer's proof | Owner, operator or administrator only; others get 404 | Covered | High |
| 3.7 | **R** Staff approves a deposit and later denies it | The deposit stores the reviewer and the time of the review, and a rejection stores its reason. The review does not write to the audit log, so it has no previous and new value | Partial (G-16) | Medium |
| 3.8 | **E** An operator refunds or changes a bank account | Roles are checked on every route; bank accounts are administrator only | Covered | Medium |
| 3.9 | **I** Keys or tokens in logs | The Express logger redacts the Recurrente keys, the signature header, tokens and passwords; gitleaks runs in CI. The .NET console goes through the same list, plus the second-factor and configuration secrets, and fails closed ([ADR-0038](../adr/0038-log-redaction-in-the-dotnet-backend.md)) | Covered | Low |

## Flow 4 · Administration

| # | Threat | Control | Status | Risk |
|---|---|---|---|---|
| 4.1 | **E** A customer calls an administrator route | Role policy on every administrator route, 403 for a wrong role, 401 for no token | Covered | High |
| 4.2 | **T** An administrator changes a bank account to divert deposits | Administrator only and audited with the previous and new value; there is no second approval and no alert on the change | Partial (G-04) | High |
| 4.3 | **R** Audit entries altered afterwards | The write role has `DENY UPDATE, DELETE` on the audit table (V0025); nothing signs the log or ships it elsewhere, so someone with database access can still change it | Partial (G-05) | Medium |
| 4.4 | **I** The audit log and the dashboard leaking personal data to an operator | Both are administrator only and the audit query is rate limited | Covered | Low |

## Cross-cutting threats

| # | Threat | Control | Status | Risk |
|---|---|---|---|---|
| X.1 | **T** Script injection into the storefront (stored or reflected) | React escapes output; the API returns JSON only; no `dangerouslySetInnerHTML` in the code. The edge enforces a `Content-Security-Policy` without inline or evaluated scripts, reports violations, and every browser test fails on one ([ADR-0041](../adr/0041-content-security-policy-enforced.md)) | Covered | Low |
| X.2 | **T** SQL injection | Typed parameters only (stored procedures, EF Core with interpolated parameters); the application login has no right to run dynamic SQL | Covered | High |
| X.3 | **T** Clickjacking and MIME sniffing | `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy` | Covered | Low |
| X.4 | **I** Downgrade to plain HTTP | Needs HSTS, which belongs to the TLS terminator. The deployment on free tiers sends it; the local stack has no TLS | Partial (G-06) | Medium |
| X.5 | **T** Vulnerable or malicious dependency or image | Dependabot for npm, GitHub Actions and Docker; `npm audit`, the NuGet audit at restore and SonarCloud in CI; every image built is scanned and fails on a high or critical finding with a fix, also weekly ([ADR-0039](../adr/0039-vulnerability-scans-in-ci.md)). The third-party images used as they are (SQL Server among them) are not scanned | Covered | Low |
| X.6 | **I** Secrets in the repository | `.env.example` has no real values; gitleaks in CI | Covered | High |
| X.7 | **D** Several replicas sharing no rate-limit state | The .NET limiter and the Express one keep counts in memory per instance; the lockout is in the database and does work across replicas | Partial (G-07) | Medium |
| X.8 | **R** No way to see an attack happening | Request logs with a trace id exist; there are no alerts and no security events (failed sign-ins, lockouts, refresh reuse) as metrics | Open (G-12) | Medium |
| X.9 | **E** Container breakout or a root process | Non-root users, multi-stage images, health checks; no read-only filesystem and no dropped capabilities | Partial (G-13) | Low |

## Gaps and where they are closed

| Id | Gap | Planned in | Notes |
|---|---|---|---|
| G-01 | ~~One symmetric secret signs and verifies the access token; no `kid`~~ | Closed in phase 3 | `kid` and a previous key that only verifies ([ADR-0036](../adr/0036-access-token-key-rotation.md)). The symmetric key and the unchecked audience stay: the only verifiers are the two backends of one deployment |
| G-02 | ~~A deactivated account keeps its access token for up to 15 minutes~~ | Closed before phase 6 | A token version per account, checked on staff requests and writes ([ADR-0043](../adr/0043-revocable-access-tokens.md)) |
| G-03 | ~~No second factor for staff and administrators~~ | Closed in phase 3 | TOTP with recovery codes ([ADR-0035](../adr/0035-second-factor-for-the-staff.md)); passkeys remain an option, and a reset of a lost factor by an administrator is a separate decision |
| G-04 | Changing a bank account has no second approval | Phase 3 or 6 | Every administrator is told by mail since 1 January 2027; a second approval is still missing |
| G-05 | The audit log is not shipped outside the database | Phase 7 | Append-only copy to storage the application cannot rewrite |
| G-06 | HSTS and certificate handling are not configured here (the Content-Security-Policy is enforced since [ADR-0041](../adr/0041-content-security-policy-enforced.md)) | Deployment | HSTS at the TLS terminator ([runbook](../operations/runbook.md#reading-and-enforcing-the-content-policy)) |
| G-07 | Rate-limit counters are per instance | Phase 7 | Shared store when there are replicas |
| G-08 | Registration reveals that an email exists | Phase 3 | Accept and answer the same, and tell the owner by email; needs the mail adapter, so it may wait |
| G-09 | Nothing detects one address trying many accounts, or a flood of expensive hashes | Phase 7 | Counter per address across accounts and an alert |
| G-10 | Unpaid reservations can hold stock until they expire | Phase 4 | Per-customer cap on active reservations |
| G-11 | ~~No vulnerability scan for NuGet packages or for the images~~ | Closed in phase 3 | NuGet audit at restore and Trivy on the five images of the repository ([ADR-0039](../adr/0039-vulnerability-scans-in-ci.md)) |
| G-12 | No security events as metrics, no alerts | Phase 7 | Counters for failed sign-ins, lockouts, refresh reuse and webhook rejections |
| G-13 | Containers do not drop capabilities or use a read-only filesystem | Phase 7 | Compose and image settings |
| G-14 | Card payments and the webhook are not built | Phase 6 | Build with the signature, tolerance and event-id rules of 3.1 and 3.2 and add the tests first |
| G-15 | ~~The .NET logger has no list of fields to redact~~ | Closed in phase 3 | The list of Express plus the second-factor and configuration secrets, applied to the whole console ([ADR-0038](../adr/0038-log-redaction-in-the-dotnet-backend.md)) |
| G-16 | Approving or rejecting a deposit is not in the audit log | Phase 6 | Write an audit entry with the actor, the decision and the amount when payments move to .NET |
| G-17 | ~~There is no check of new passwords against a list of breached ones~~ | Closed in phase 3 | Registration asks Have I Been Pwned with a prefix of the digest and fails open ([ADR-0040](../adr/0040-breached-password-check.md)) |

## What is deliberately not modelled

- Physical access to the host, the cloud account and the TLS terminator: they are outside this repository.
- Fraud with stolen cards: the hosted checkout of Recurrente owns it, and the server never sees a card.
- A malicious administrator with full database access: the audit and the append-only ledger make it visible afterwards, but nothing here stops it.
