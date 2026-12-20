# ADR-0040: Refuse passwords that appear in known breaches

- **Status:** Accepted
- **Date:** 2026-12-20

## Context

Registration asked only for a length of 10 to 128 characters ([G-17](../security/threat-model.md)). A long password that is already in a breach list is the first one that credential stuffing tries, and the lockout does not help when the attacker knows it.

## Decision

- **Source: the Pwned Passwords range API of Have I Been Pwned.** The .NET API takes the SHA-1 digest of the new password, sends its first five characters and compares the rest of the returned list itself. Neither the password, the full digest nor the email leaves the service. `Add-Padding` asks for a padded answer, so the size of the response does not tell the prefix.
- **When:** at registration, after validation and after the duplicate email check. It is the only place where a password is chosen today; a future password change or reset must use the same class.
- **Answer:** `400` with `PASSWORD_BREACHED`, shown on the password field.
- **It fails open.** A timeout (2 seconds) or an error accepts the password and writes a warning. A third party being down must not stop sales.
- **Nothing of the digest is written.** The logging of that HTTP client is removed and its calls are left out of the traces, because the address carries the prefix.
- **Switch:** `BREACHED_PASSWORD_CHECK`, `on` by default; `off` makes no outbound call.
- SHA-1 is what the protocol uses and protects nothing here; passwords are still stored with Argon2id.

## Consequences

- The .NET API needs outbound HTTPS to `api.pwnedpasswords.com`.
- Under an outage, breached passwords get in; the warning in the log is the only trace.
- Existing accounts and the sign-in are not checked: nobody is locked out by this change.
- Automated tests never call the service; they replace it.

## Alternatives considered

- **A local list of the most common passwords:** sends nothing out, but covers a few thousand of the hundreds of millions, and has to be stored and refreshed.
- **Downloading the whole corpus:** tens of gigabytes for a small shop.
- **Failing closed:** turns someone else's outage into ours.

## Links

- [Threat model](../security/threat-model.md), gap G-17
- [Pwned Passwords range API](https://haveibeenpwned.com/API/v3#PwnedPasswords)
