# 05 · Security

This page is the summary of the controls. For each critical flow, what is still open and the status against OWASP ASVS level 2, see the [threat model](../security/threat-model.md) and the [ASVS checklist](../security/asvs-l2-checklist.md).

## Authentication and sessions

- Passwords are hashed with **argon2id**. The staff also use a second factor ([ADR-0035](../adr/0035-second-factor-for-the-staff.md)), and a password known to be breached is refused ([ADR-0040](../adr/0040-breached-password-check.md)).
- The access token is a JWT valid for 15 minutes and can be revoked before that ([ADR-0043](../adr/0043-revocable-access-tokens.md)). The refresh token is opaque, valid for 7 days, stored only as a **SHA-256 hash**, rotated on every use, and reuse detection revokes the whole family (`FamilyId`). It travels in the `refreshToken` cookie, which is `HttpOnly`, `SameSite=Strict`, limited to `Path=/api/v1/auth` and `Secure` when the shop is served over https, so no script of the page can read it ([ADR-0026](../adr/0026-refresh-token-in-an-httponly-cookie.md)). `refresh` and `logout` use the `refreshToken` field of the body when a client sends one (clients that are not a browser) and the cookie otherwise; a rejected renewal clears the cookie.
- Account lockout: `FailedAttempts` and `LockedUntil` live in the database so it works across replicas.
- Users are deactivated, never deleted (`IsActive`).

## Authorisation and tenant isolation

- Roles: Customer, Operator, Administrator. Role checks run in the pipeline of each backend and ownership is part of the query that reads or locks the resource.
- The `IDUser` always comes from the verified token, never from the body, query or URL.
- A resource that belongs to another customer answers **404**, including payment proofs, so existence is not leaked. 401 means a missing or expired token; 403 means an insufficient role.
- IDOR tests: customer A requests an order, cart, address or proof of customer B and must never get 200.

## Transport and headers

Security headers, an enforced content security policy ([ADR-0041](../adr/0041-content-security-policy-enforced.md)), CORS with an allow-list, body size limits, layered rate limiting ([ADR-0010](../adr/0010-layered-rate-limiting.md)), account lockout. `trust proxy` is set only for nginx so `X-Forwarded-For` cannot be forged. nginx adds `nosniff`, `X-Frame-Options` and `Referrer-Policy`.

## Input validation and SQL injection

Every boundary validates its input. SQL takes typed parameters only, from EF Core or `executeProcedure`; nothing is concatenated. The application login executes the procedures and reads or writes only what a migration grants to `shopcart_reader` and `shopcart_writer`.

## Secrets

Secrets live only in environment variables. `.env.example` has no real values and `gitleaks` runs in CI. The Recurrente keys never appear in logs or responses; Both backends redact the Recurrente keys and signature, tokens and passwords ([ADR-0038](../adr/0038-log-redaction-in-the-dotnet-backend.md)).

## Payment proof uploads

| Control | Implementation |
|---|---|
| Size | `PAYMENT_PROOF_MAX_BYTES` (5 MB), one file; 413 when exceeded |
| Real type | First bytes: JPEG `FF D8 FF`, PNG `89 50 4E 47`, PDF `25 50 44 46`. The client content type is not trusted; 415 otherwise |
| Name | The storage key is a UUID. The original name is only metadata and is sanitised when shown |
| Location | Private named volume outside any static directory, owned by a non-root user |
| Reuse | SHA-256 of the file and a unique live bank reference |
| Download | Only through the authenticated API: the order owner or an Operator/Administrator. Others get 404 |
| Download headers | Stored `Content-Type`, `X-Content-Type-Options: nosniff`, `Cache-Control: private, no-store`, `Content-Security-Policy: sandbox`, sanitised `Content-Disposition` |
| Compensation | If the database fails after saving, the file is deleted; a job removes files without a row |

## Webhooks

The .NET backend reads the raw body. The Svix signature (HMAC-SHA256 over `id.timestamp.body`) is checked in constant time, accepting several signatures in the header, with a five-minute tolerance against replay. Messages are deduplicated by `svix-id` with a unique key. Authenticity comes from the signature, so the endpoint needs no JWT or idempotency key.

## Rate limiting

See [ADR-0010](../adr/0010-layered-rate-limiting.md) and the policy table in [API conventions](../api/conventions.md#rate-limiting).

## Container hardening

Multi-stage images, non-root users, `.dockerignore`, pinned image versions, `HEALTHCHECK`, graceful shutdown on `SIGTERM`.
