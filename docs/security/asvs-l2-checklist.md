# OWASP ASVS level 2 checklist

Where ShopCart stands against the OWASP Application Security Verification Standard, level 2 (the level for applications that handle personal data and money). It is the checklist that closes phase 3 of the move to .NET. The reasons behind each *Partial* and *Open* row are in the [threat model](threat-model.md), whose gap ids (`G-n`) appear here.

## How to read it

- It follows the **chapters of ASVS 5.0**. Inside each chapter the rows group the requirements by theme; they are **not numbered one by one**. Before the audit is called complete, each row must be mapped to the requirement ids of the exact version of the standard, and any requirement that no row covers must be added. Until then this is a status by theme, not a certification.
- **Met**: a control exists and a test, a configuration file or a CI job proves it. The evidence column says which.
- **Partial**: a control exists with a known hole.
- **Open**: nothing covers it yet.
- **N/A**: the requirement does not apply, with the reason.
- *Built* and *planned* are kept apart: a feature that does not exist yet is **Open**, not N/A.

## Summary

| Chapter | Met | Partial | Open | N/A |
|---|---|---|---|---|
| V1 Encoding and sanitisation | 3 | 0 | 0 | 0 |
| V2 Validation and business logic | 4 | 0 | 0 | 0 |
| V3 Web frontend security | 4 | 0 | 0 | 0 |
| V4 API and web service | 4 | 0 | 0 | 0 |
| V5 File handling | 4 | 0 | 0 | 0 |
| V6 Authentication | 5 | 1 | 0 | 0 |
| V7 Session management | 3 | 1 | 0 | 0 |
| V8 Authorisation | 4 | 0 | 0 | 0 |
| V9 Self-contained tokens | 3 | 1 | 0 | 0 |
| V10 OAuth and OIDC | 0 | 0 | 0 | 1 |
| V11 Cryptography | 3 | 0 | 0 | 0 |
| V12 Secure communication | 2 | 0 | 1 | 0 |
| V13 Configuration | 4 | 0 | 0 | 0 |
| V14 Data protection | 3 | 1 | 0 | 0 |
| V15 Secure coding and architecture | 3 | 1 | 0 | 0 |
| V16 Logging and error handling | 2 | 1 | 2 | 0 |
| V17 WebRTC | 0 | 0 | 0 | 1 |
| **Total** | **51** | **6** | **3** | **2** |

## V1 · Encoding and sanitisation

| Theme | Status | Evidence |
|---|---|---|
| SQL is never built from user input | Met | EF Core interpolated parameters; the application login cannot run dynamic SQL |
| Output is encoded for the place it lands | Met | React escapes by default and the code has no `dangerouslySetInnerHTML` or `innerHTML` |
| The API returns JSON with the right content type, never HTML built from input | Met | Contract tests against the OpenAPI document |

## V2 · Validation and business logic

| Theme | Status | Evidence |
|---|---|---|
| Every input is validated at the boundary, on the server | Met | Validators per slice; the OpenAPI contract tests |
| Business rules are enforced on the server and cannot be skipped by order of calls | Met | Order and payment state machines with transitions stored as data and enforced by foreign keys |
| Limits on quantities, amounts and sizes | Met | `CHECK` constraints, body limit of 6 MB at nginx, 5 MB per proof |
| Race conditions and double submission are handled | Met | Idempotency keys, unique indexes, conditional stock updates, the concurrency test of 50 simultaneous requests |

## V3 · Web frontend security

| Theme | Status | Evidence |
|---|---|---|
| Anti-clickjacking and MIME sniffing headers | Met | `X-Frame-Options: DENY` and `X-Content-Type-Options: nosniff` in nginx |
| Referrer and permissions headers | Met | `Referrer-Policy` and a `Permissions-Policy` that switches off the features the shop never uses (ADR-0037) |
| Content-Security-Policy | Met | Enforced at the edge, with reports to a limited endpoint; every browser test fails on a violation (ADR-0041) |
| Subresource integrity and third-party scripts | Met | The storefront loads no third-party script and the enforced `script-src 'self'` blocks any that appears (ADR-0041) |

## V4 · API and web service

| Theme | Status | Evidence |
|---|---|---|
| Every route requires authentication unless it is listed as public | Met | Authorisation is applied per route; tests call each route without a token |
| Only the methods and content types the contract allows | Met | The contract tests and the typed routes |
| Resource limits and rate limiting | Met | Edge, application and account limits ([ADR-0010](../adr/0010-layered-rate-limiting.md)); the counters are per instance (G-07) |
| Errors share one shape and do not leak internals | Met | One error body with a stable code; Problem Details in .NET with a trace id only |

## V5 · File handling

| Theme | Status | Evidence |
|---|---|---|
| Size and count limits | Met | One file, 5 MB, 413 when exceeded |
| The type is read from the content, not from the name or the client | Met | Magic bytes for JPEG, PNG and PDF |
| Files are stored outside the web root under a random name | Met | Private volume, UUID key |
| Downloads are authenticated and served safely | Met | Owner or staff only; `nosniff`, `CSP: sandbox`, `no-store`, sanitised file name |

## V6 · Authentication

| Theme | Status | Evidence |
|---|---|---|
| Passwords are stored with a memory-hard hash and a unique salt | Met | Argon2id, PHC format, the hashes of the previous backend still verify |
| Brute force is slowed and bounded | Met | Lockout in the database (5 failures, waits of 2 to 60 minutes) plus edge and application limits |
| Credential recovery and registration do not reveal accounts | Partial | Sign-in answers the same for an unknown email; registration answers 409 for an existing one (G-08) |
| Password policy and breached-password check | Met | Registration asks for 10 to 128 characters and refuses passwords found in breaches (ADR-0040); it accepts them if the service is down |
| No default or shared accounts in production | Met | Demo accounts come only from the demo seed, whose passwords are generated and never stored in the repository |
| Multi-factor authentication for privileged accounts | Met | Operators and administrators need a one-time code after the password, set up at the first sign-in (ADR-0035); `SecondFactorTests` prove the required mode. A code relayed by a phishing page is not stopped (passkeys would) |

## V7 · Session management

| Theme | Status | Evidence |
|---|---|---|
| The refresh token is random, stored hashed and rotated | Met | Opaque token, SHA-256 with a pepper, rotation on every use |
| Reuse of a token revokes the session family | Met | Family revoked on reuse |
| The cookie is `HttpOnly`, `Secure` and `SameSite` | Met | `HttpOnly`, `SameSite=Strict`, path limited to `/api/v1/auth`; `Secure` follows the public URL being HTTPS |
| A session ends when the account does | Met | Deactivation revokes the refresh tokens and moves the token version; staff requests and writes refuse the old access token ([ADR-0043](../adr/0043-revocable-access-tokens.md)) |

## V8 · Authorisation

| Theme | Status | Evidence |
|---|---|---|
| Access control is enforced on the server on every route | Met | Role policy per route; 401 without a token, 403 for a wrong role |
| Object-level access: a user reaches only their own data | Met | `IDUser` from the token, 404 for another customer's resource, IDOR tests for cart, orders, addresses and proofs |
| The least privilege for the database login | Met | Reader and writer roles; views with `WITH CHECK OPTION`; `DENY UPDATE, DELETE` on the audit table |
| Administrative functions are limited to administrators | Met | Bank accounts, payment methods, catalogue, accounts, audit and dashboard are administrator only |

## V9 · Self-contained tokens

| Theme | Status | Evidence |
|---|---|---|
| The algorithm is fixed and `none` is refused | Met | HS256 only, header checked |
| Issuer and expiry are validated | Met | Issuer checked, no clock skew, 15 minutes |
| The audience is validated | Partial | `ValidateAudience` is off by decision: with one issuer and one API it adds no protection (ADR-0036) |
| Keys can be rotated | Met | Every token carries a `kid` and `JWT_ACCESS_SECRET_PREVIOUS` keeps the old key verifying during a rotation (ADR-0036, runbook) |

## V10 · OAuth and OIDC

| Theme | Status | Evidence |
|---|---|---|
| OAuth and OIDC requirements | N/A | The shop does not use OAuth or OIDC. If sign-in with an external provider is added, this chapter applies |

## V11 · Cryptography

| Theme | Status | Evidence |
|---|---|---|
| Approved algorithms only | Met | Argon2id, HMAC-SHA256, SHA-256 |
| Secrets come from the environment and have enough length | Met | The backend refuses to start with an access secret or a refresh pepper shorter than the minimum |
| Comparisons of secrets are constant time | Met | Password verification and the webhook signature use constant-time comparison |

## V12 · Secure communication

| Theme | Status | Evidence |
|---|---|---|
| TLS on every external connection | Open | TLS ends outside this repository; nothing here proves it |
| HSTS | Met | Sent over HTTPS by nginx, by the API and by the static host of the deployment (`nginx.conf`, `vercel.json`) |
| Proxy headers cannot be forged | Met | nginx replaces `X-Forwarded-For`; the backend trusts one hop |

## V13 · Configuration

| Theme | Status | Evidence |
|---|---|---|
| No secrets in the repository | Met | `.env.example` without values, gitleaks in CI |
| Dependencies are tracked and updated | Met | Dependabot, `npm audit`, the NuGet audit at restore and a Trivy scan of the images built, also weekly (ADR-0039) |
| Hardened runtime | Met | Non-root users, pinned images, multi-stage builds, `server_tokens off` |
| Debug and documentation endpoints are off in production | Met | Swagger only outside production |

## V14 · Data protection

| Theme | Status | Evidence |
|---|---|---|
| Sensitive data is not sent in URLs | Met | Ids in paths only; credentials and personal data in bodies |
| Sensitive data is not cached | Met | `Cache-Control: private, no-store` on proofs; `no-cache` on the application shell |
| Personal data is minimised and has a retention rule | Partial | Guest accounts, carts, tokens and processed messages are purged ([ADR-0054](../adr/0054-personal-data-and-terms.md)); how long orders, proofs and the audit log must be kept is for an accountant to confirm |
| A way to export or delete a customer's data | Met | A registered customer downloads the data and erases the account; the record of the sale stays (ADR-0054) |

## V15 · Secure coding and architecture

| Theme | Status | Evidence |
|---|---|---|
| Documented architecture and trust boundaries | Met | This folder, the C4 diagrams and the ADRs |
| Dependencies between layers are controlled | Met | The architecture tests |
| Static analysis in CI | Met | SonarCloud with a quality gate, ESLint, the .NET analysers with warnings as errors |
| Threat model reviewed on a schedule | Partial | Written now; the review at each phase end is a rule here, not yet a checked step in the definition of done |

## V16 · Logging and error handling

| Theme | Status | Evidence |
|---|---|---|
| Security-relevant actions are audited | Met | Changes to accounts, branches, categories, products, bank accounts and payment methods, and the review of a deposit, record the actor and the values |
| Logs do not contain secrets | Met | The console redacts credentials, tokens and configuration secrets and fails closed and a test keeps EF Core sensitive data logging off (ADR-0038) |
| Log integrity | Partial | `DENY UPDATE, DELETE` for the application; no copy outside the database (G-05) |
| Failed sign-ins, lockouts and refresh reuse are visible | Open | Not exposed as events or metrics (G-12) |
| Alerts on suspicious activity | Open | None (G-12) |

## V17 · WebRTC

| Theme | Status | Evidence |
|---|---|---|
| WebRTC requirements | N/A | The shop uses no WebRTC |

## What closes phase 3

The phase ends when the open rows that belong to it are resolved or accepted in writing:

1. ~~The key rotation with `kid` (G-01).~~ Done in [ADR-0036](../adr/0036-access-token-key-rotation.md).
2. ~~A second factor for staff and administrators (G-03).~~ Done in [ADR-0035](../adr/0035-second-factor-for-the-staff.md).
3. ~~The Content-Security-Policy in report-only mode~~ Done in [ADR-0037](../adr/0037-content-security-policy-in-report-only-mode.md); enforced since [ADR-0041](../adr/0041-content-security-policy-enforced.md). HSTS is sent over HTTPS (G-06 closed).
4. ~~A redaction list in the .NET logger (G-15).~~ Done in [ADR-0038](../adr/0038-log-redaction-in-the-dotnet-backend.md). The breached-password check (G-17) is done in [ADR-0040](../adr/0040-breached-password-check.md). Vulnerability scans in CI (G-11) are done in [ADR-0039](../adr/0039-vulnerability-scans-in-ci.md).
5. The mapping of each row to the requirement ids of the exact ASVS version, and a count that matches the summary table.

The rows owned by phases 4 to 7 (G-05, G-07, G-09, G-10, G-12, G-13) stay open on this list with their phase; they are not a reason to hold phase 3.
