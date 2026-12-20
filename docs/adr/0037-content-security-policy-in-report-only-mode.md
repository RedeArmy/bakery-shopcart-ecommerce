# ADR-0037: Content-Security-Policy in report-only mode

- **Status:** Accepted; the report-only mode was superseded by [ADR-0041](0041-content-security-policy-enforced.md), which enforces the policy
- **Date:** 2026-12-19

## Context

The storefront has no `Content-Security-Policy`, so one mistake that lets a script run in a page (a stored product name, an image address, a future dependency) would run with the session of whoever is looking at it. The threat model ([G-06](../security/threat-model.md), row X.1) rates it high. React escapes what it renders and the code has no `dangerouslySetInnerHTML`, so the policy is a second line, not the first. Turning on an enforced policy without seeing what it breaks risks a blank shop, so the policy starts in report-only mode: the browser blocks nothing and reports what it would have blocked.

## Decision

- **Where:** the edge nginx sends the header on every response, next to the other security headers. It is the one place all the HTML passes through.
- **Header:** `Content-Security-Policy-Report-Only`, never the enforcing name in this change. A test in `tools/scripts` fails if the enforcing header appears or if the policy loses a key directive or gains `unsafe-inline`, `unsafe-eval` or a wildcard script source.
- **Policy:**
  - `default-src 'self'`
  - `script-src 'self'`: only the application bundle. No inline script, no other origin.
  - `style-src 'self'`: the CSS is a file. The styles React sets from code go through the CSS object model, which this directive does not govern.
  - `img-src 'self' https: data: blob:`: product photos are addresses typed by an administrator, so any HTTPS origin; payment proof previews are `blob:`.
  - `font-src 'self' data:`: the typefaces are bundled; Vite inlines the small ones as `data:`.
  - `connect-src 'self'`: the API is on the same origin.
  - `object-src 'none'`, `base-uri 'self'`, `form-action 'self'`, `frame-ancestors 'none'`.
- **Reports:** `report-uri /api/v1/platform/csp-reports` for every browser and `report-to csp` with a `Reporting-Endpoints` header for the ones that use the Reporting API.
- **Destination:** `POST /api/v1/platform/csp-reports` in the .NET backend. It is public (the browser sends no credentials), so it has its own edge zone (60 per minute per address, a burst of 10 and 16 KiB) and an application limit of the same size. It accepts `application/csp-report`, `application/reports+json` and `application/json` and answers `204`.
- **What is logged:** one warning per violation, from known fields only. Addresses lose their query and fragment (a token can travel in either), a `data:` or `blob:` address keeps only its scheme, control characters become `?`, every value is cut at 200 characters and a directive or disposition that is not a plain word is logged as `unknown`. A request is read for at most ten reports.
- **Also in this change:** `Permissions-Policy` with the features the shop never uses (`camera`, `microphone`, `geolocation`, `payment`, `usb`).
- **The suite checks the policy against the application.** Browser tests visit the public pages and every section of the staff panel and fail on a single `securitypolicyviolation` event, so the policy and the code cannot drift apart.
- **What running it found:** the first run of those tests reported `script-src` blocking `eval` on the home, sign-in and registration pages. Zod compiles object schemas with `new Function` and probes first whether the browser allows it; under an enforced policy the probe fails and Zod falls back to the slower path, so the shop would have worked but reported on every load. The application now sets `jitless` for Zod before any schema exists (`frontend/src/shared/lib/zod-config.ts`) and a unit test keeps it that way. No `unsafe-eval` is needed.
- **To enforce it**, change the header name to `Content-Security-Policy` once the production logs show no legitimate violation for a period of normal use, and then drop `report-only` from the test. The runbook has the procedure.
- **HSTS is not set here.** TLS ends in front of this nginx, and the header is ignored over plain HTTP. It belongs to the TLS terminator; the runbook gives the value.

## Consequences

- An injected script would still run until the policy is enforced, but it would be reported, which turns an invisible weakness into a log line.
- The report route is a public endpoint that writes to the log. The limits and the cleaning keep it from flooding or forging the log, and an attacker who can post there learns nothing.
- Browsers extensions inject scripts and styles that do violate the policy, so some reports are noise. They are recognised by their `blocked` address (`chrome-extension:`, `moz-extension:`) and ignored when deciding to enforce.
- Product photos may come from any HTTPS origin until the shop hosts its own, which keeps `img-src` wider than the other directives.

## Alternatives considered

- **Enforce at once:** the same protection sooner, with a real risk of breaking a page that nobody has seen under the policy.
- **A `<meta>` tag in `index.html`:** it cannot report and does not support `frame-ancestors`.
- **Nonces or hashes for inline scripts:** there are no inline scripts, so a plain `'self'` is stricter and simpler.
- **A third-party report collector:** adds a dependency and sends URLs of the shop to a service, for what a log line already gives.

## Links

- [Threat model](../security/threat-model.md), gap G-06
- [ASVS level 2 checklist](../security/asvs-l2-checklist.md)
- [Runbook: reading and enforcing the content policy](../operations/runbook.md#reading-and-enforcing-the-content-policy)
