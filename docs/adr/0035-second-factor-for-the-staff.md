# ADR-0035: Second factor for the staff

- **Status:** Accepted
- **Date:** 2026-12-19

## Context

Operators and administrators sign in with a password alone. The threat model ([G-3](../security/threat-model.md)) rates the takeover of one of those accounts as the highest open risk: an administrator can change prices and coupons, divert bank deposits to another account and read the audit log. Customers keep a password only; the shop does not ask them for more.

## Decision

- **Who:** accounts with the role Operator or Administrator. Customers and guests never get a second step.
- **How:** a time-based one-time password (TOTP, RFC 6238) with the values every authenticator app understands: HMAC-SHA1, steps of 30 seconds and six digits. The code of the previous and of the next step are accepted, for a clock that is off by up to 30 seconds.
- **Required by default.** A staff account with no second factor does not get a session after its password: it is asked to set the factor up first. The setting `STAFF_SECOND_FACTOR=off` removes that obligation for development and tests; an account that already set it up needs it either way.
- **Two steps in the sign-in.** `POST /auth/login` answers `202` with a challenge instead of a session when a step is missing. The challenge is `idUser.expiry` signed with a key derived from `MFA_ENCRYPTION_KEY`, valid for five minutes, and it only works on the three second-factor routes. Nothing is stored for it.
- **A code is used once.** The last accepted time step is stored and a step is accepted only if it is later; one statement decides, so two requests with the same code cannot both win.
- **A wrong code is a failed attempt of the account**, the same counter as a wrong password. Whoever holds the password cannot try codes without the account locking.
- **The secret is stored encrypted** (AES-256-GCM, a new nonce each time) with a key kept only in the environment. A database dump alone does not give the secrets.
- **A confirmed factor is never replaced** by someone who only knows the password: starting a setup on an account that already has one answers `409`.
- **Recovery codes:** ten codes of ten characters, shown once when the setup is confirmed, stored only as keyed digests and spent once each. The setup, the recovery codes, the audit entry and the session open in one transaction.
- **No admin reset in this change.** If someone loses the phone and the codes, the person who runs the database removes the rows ([runbook](../operations/runbook.md#reset-the-second-factor-of-an-account)). A reset by an administrator is a control of its own and gets its own decision.

## Consequences

- The password alone no longer opens a staff session, which closes the gap G-3 for the web application.
- Losing `MFA_ENCRYPTION_KEY` makes every stored secret unreadable: all staff would set the factor up again.
- The end-to-end browser suite signs in as the administrator with a password, so the stack that runs it sets `STAFF_SECOND_FACTOR=off`; the .NET tests cover the required mode.
- The setup screen shows the secret and an `otpauth` link instead of a QR code, to avoid a new dependency; a QR code can come later.
- The audit log accepts only four actions, so the setup is recorded as a `Create` of `UserSecondFactor`.

## Alternatives considered

- **Passkeys (WebAuthn):** the strongest option and phishing resistant, but it needs a relying-party setup, a library and a recovery story for each device. TOTP with recovery codes is enough for the first step and does not close the door on passkeys.
- **Codes by email or SMS:** they depend on a mail adapter that does not exist yet and are weaker than an authenticator app.
- **Optional for each person:** simpler and breaks nothing, but an administrator who never turns it on is exactly the risk this removes.
- **A third-party TOTP package:** the algorithm is a few lines and has the published test vectors in the tests, so the dependency was not worth it.

## Links

- [Threat model](../security/threat-model.md), gap G-3
- [ASVS level 2 checklist](../security/asvs-l2-checklist.md)
- [ADR-0026](0026-refresh-token-in-an-httponly-cookie.md)
