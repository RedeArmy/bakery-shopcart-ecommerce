# ADR-0038: Log redaction in the .NET backend

- **Status:** Accepted
- **Date:** 2026-12-19

## Context

The Express logger has a list of fields it never writes: the authorization header, cookies, the Recurrente keys and signature, passwords and tokens. The .NET backend, which now serves authentication, had none ([G-15](../security/threat-model.md)). Its console receives lines from the application and from libraries (ASP.NET Core logs the request path and query string, EF Core logs failures, an exception message can carry a connection string), so a credential could reach the log through a path nobody wrote.

## Decision

- **One list, applied at the exit.** `LogRedactor` (`ShopCart.WebKernel/Logging`) holds the list of names and removes their values. The service's console runs through `RedactingConsoleFormatter`, which formats exactly like the simple .NET formatter (`info: Category[event]` and the message indented below, so nothing that reads the log changes) and passes the message and the exception through the redactor before writing. Whatever writes to the console is covered, including libraries.
- **What it removes**, keeping the name so the log still says that a value was there: `Authorization: [REDACTED]`.
  - Credential headers in `Name: value` form: `Authorization`, `Cookie`, `Set-Cookie`, `X-Secret-Key`, `X-Public-Key`, `Svix-Signature`.
  - `Bearer` and `Basic` credentials, and anything that has the shape of a signed token (`eyJ…`.`…`.`…`), wherever they appear.
  - `name=value`, `name: value` and `"name":"value"` for the names on the list, whatever their case or separators (`refresh_token`, `RefreshToken`, `refresh-token`): `password`, `passwordHash`, `refreshToken`, `accessToken`, `challengeToken`, `token`, `secret`, `secretKey`, `apiKey`, `recoveryCodes`, `connectionString` and the configuration keys (`JWT_ACCESS_SECRET`, `JWT_ACCESS_SECRET_PREVIOUS`, `JWT_REFRESH_PEPPER`, `MFA_ENCRYPTION_KEY`, `DB_APP_PASSWORD`, the Recurrente ones). A connection string loses its `Password=` and keeps the rest.
  - The value of a structured property whose name is on the list, even if the message text does not have the `name=value` form (`"Issued {Token}"`).
- **The list is the one of Express plus what only exists here**: the second-factor challenge and recovery codes and the configuration keys. A test checks that every name the Express logger redacts is on this list.
- **Failing closed.** A text the patterns cannot examine within 250 ms is replaced by `[REDACTED]` entirely: losing a message is better than leaking a credential.
- **EF Core sensitive data logging stays off**, and a test fails if any source file turns it on: it would write the value of every parameter, hashes and tokens included.
- **Not a substitute for not logging secrets.** Code must still avoid passing them to the logger. The redactor is the net under that rule, and it is worth the most for what nobody wrote: a library message, an exception text, a query string.

## Consequences

- A credential that reaches the .NET log is masked, and the masking is covered by tests for each form it can take.
- A value that happens to follow a name on the list (`token: expired`) is masked too. That is the safe side of a false positive, and the list is short and specific so it is rare (`code`, `status` and `tokenType` are not on it).
- Each log line costs a few regular expressions. The service logs one line per request at most and the expressions are linear with a timeout, which the volume does not notice.
- Anything that writes outside the console (an OpenTelemetry log exporter, if one is added) has to go through the same redactor; today there is none.

## Personal data in addresses (added 2026-12-29)

Order tracking (`GET /orders/track?orderNumber=&email=`) and the searches of the panel carry customer emails in the query string. The framework's `Request starting/finished` lines, the access and error logs of the edge and the access log of the frontend server all wrote them. The list above covers credentials, not personal data, so these are kept out at the source instead:

- `Microsoft.AspNetCore.Hosting.Diagnostics` is raised to `Warning` and `AccessLogMiddleware` writes one line per request with the route template, as Express did.
- Both nginx servers log the path and the referrer without their query strings, and keep only critical failures in the error log, whose format cannot be changed. The price is that upstream errors are read from the status and upstream fields of the access log.

Masking the `email` name in `LogRedactor` was discarded: it leaves `search=` and any future parameter exposed, and hides addresses in messages where they are wanted.

## Alternatives considered

- **`Microsoft.Extensions.Compliance.Redaction`:** the official approach, based on marking properties with attributes at the call site. It protects only what someone marked, which is the case that is already easy; the exposure here is what nobody marked.
- **Redacting where each message is built:** forgets the first library that logs something.
- **A custom `ILoggerProvider` that wraps the console:** it cannot change the line the console provider writes; replacing the formatter can.

## Links

- [Threat model](../security/threat-model.md), row 3.9 and gap G-15
- [ASVS level 2 checklist](../security/asvs-l2-checklist.md)
