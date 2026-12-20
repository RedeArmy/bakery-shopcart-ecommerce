# ADR-0041: Enforce the Content-Security-Policy

- **Status:** Accepted
- **Date:** 2026-12-20

## Context

[ADR-0037](0037-content-security-policy-in-report-only-mode.md) sent the policy as report-only, to be enforced once real use had been reviewed. The shop is not deployed yet, so there are no reports from visitors and waiting for them would leave the policy unenforced indefinitely. The evidence available is local: the end-to-end suite walks the storefront and the staff panel in a real browser and records every violation.

## Decision

- **Enforce it now**, with the same directives, keeping `report-uri` and `report-to`: an enforced policy still reports.
- **A switch without a code change.** The policy is written once in `nginx.conf`; the header name comes from `docker/nginx/csp-enforce.conf` or `csp-report-only.conf`, chosen by `CSP_MODE` (`enforce` by default). Changing it needs `docker compose up -d nginx`.
- **Every browser test fails on a violation**, through a shared fixture, so a change that the policy would block is found before it is merged. One test also proves that an inline script does not run.

## Consequences

- An injected script no longer runs.
- **The evidence is not real traffic.** Browsers, extensions and content that the tests do not reach (product images written by an administrator over plain `http:`, for example) can still meet the policy. After the first deployment, read the reports during the first week; if something legitimate is blocked, set `CSP_MODE=report-only` while it is fixed.
- HSTS still belongs to the TLS terminator.

## Alternatives considered

- **Keep report-only until the shop is deployed:** no protection meanwhile, and the first real visitors would be the ones to find out anyway.
- **Editing the header name by hand** (what ADR-0037 described): going back would need a commit and a build.

## Links

- [ADR-0037](0037-content-security-policy-in-report-only-mode.md)
- [Runbook](../operations/runbook.md#reading-and-enforcing-the-content-policy)
