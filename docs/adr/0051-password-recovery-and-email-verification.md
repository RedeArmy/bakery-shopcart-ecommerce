# ADR-0051: Password recovery and email verification by single-use links

- **Status:** Accepted
- **Date:** 2027-01-01

## Context

A forgotten password lost the account, there was no way to change it, and an address was never verified (TD-42).

## Decision

- A link carries 32 random bytes in the fragment of the URL, which the browser does not send to any server. Only their SHA-256 is stored, in `dbo.UserTokens`.
- The value is created when the mail is sent, so the outbox holds no secret.
- A reset link works once and for an hour, a verification link once and for two days, and one account gets at most one of each kind every five minutes.
- Asking for a reset answers the same whether or not the address has an account.
- Setting or changing a password closes every session, lifts the lock of the account and tells the owner. A reset also marks the address as verified.
- A wrong current password counts towards the same lock as signing in.
- The second factor of the staff is untouched: it is still asked at sign-in.
- Verification is recorded and shown, and nothing requires it yet.

## Consequences

- The application account may now update `PasswordHash` and `EmailVerifiedAt`. Whoever controls the application can take over any account, staff included; before, it could not set a password.
- Anyone with access to a mailbox can take over its account, as in most shops.
- Registration still says that an address has an account (G-08).

## Alternatives considered

- A signed token without a table: it could not be used only once.
- The token in the query string: it would reach the logs of the web server.
