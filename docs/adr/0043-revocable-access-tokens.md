# ADR-0043: Revocable access tokens

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

The access token is stateless (HMAC, 15 minutes by default), so a token that was stolen, or that belongs to an account that was just deactivated or signed out, keeps working until it expires. The payment routes of phase 6 are about to move, and staff can see other people's data with such a token.

## Decision

- Each account has a token version (`Users.TokenVersion`), carried by the access token in the `ver` claim. A token without the claim counts as version 0.
- The version goes up when the account is deactivated, when a session signs out and when a rotated refresh token is presented again.
- Both backends check, in one place each, that the account exists, is active and has that version: on **every request of the staff** and on **every write** (any method other than `GET`, `HEAD` or `OPTIONS`) with a token. The reads of a customer stay without a database lookup.
- The check is one read by primary key and is not cached, so a revocation counts from the next request and works with several replicas.
- .NET reads the two columns directly; Express goes through `SP_Users_GetTokenState`, which leaves with Express.

## Consequences

- A deactivated or signed-out account can no longer write or use the staff panel with an old token.
- A customer's old token can still read that customer's own data until it expires.
- Signing out on one device stops the access tokens of the others too. They get one `401`, renew with their refresh token (the frontend already does this) and carry on.
- Every staff request and every write costs one more round trip to the database.
- A token now needs an existing account: tests that forge tokens must create the account.
- A deactivated or unknown account now gets `401 TOKEN_INVALID` before the business rules answer (it used to get `422` or `404`). The rule that the actor must be an administrator stays for an account that loses the role.
- Deploy the database migration before the new backends.

## Alternatives considered

- **A shorter lifetime only:** narrows the window without closing it, and renews more often.
- **Checking every request:** also covers the customer reads, at a cost on the busiest routes (cart and orders).
- **A list of revoked tokens:** needs a shared store that the deployment does not have yet.
- **A version per session instead of per account:** a sign-out would not disturb the other devices, at the cost of a session identifier in the token and a lookup in the refresh tokens.

## Links

- [ADR-0026](0026-refresh-token-in-an-httponly-cookie.md), [ADR-0036](0036-access-token-key-rotation.md)
- [Threat model](../security/threat-model.md), gap G-02
