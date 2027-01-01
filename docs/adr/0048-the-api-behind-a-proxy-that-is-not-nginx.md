# ADR-0048: The API can stand behind a proxy that is not nginx

- **Status:** Accepted
- **Date:** 2026-12-31
- **Extends:** [ADR-0010](0010-layered-rate-limiting.md), [ADR-0041](0041-content-security-policy-enforced.md)

## Context

Locally, nginx is the only way in: it serves one origin, sends the security headers, caps requests and bodies and tells the API who the client is. The first tests in production serve the web from Vercel, which forwards the API calls to a container in Azure Container Apps. There is no nginx, and the address of the API is public, so a request can arrive without passing through Vercel. Through Vercel, the address the platform of the API sees is one of Vercel, the same for every customer.

## Decision

One setting, `EDGE_PROXY_SECRET`, tells the API that the proxy in front is not nginx. Vercel adds the secret to what it forwards and replaces any value a visitor sends. With the setting, the API:

- answers only what carries the secret; anything else gets `403 DIRECT_ACCESS_REFUSED`, except the health probes;
- takes the address of the client from `X-Real-IP`, and only from a request that carries the secret;
- allows 300 requests a minute for each address, on top of the policy of each route, and bodies of 6 MB;
- sends the security headers of nginx, and `Cache-Control: no-store` so that no network in between keeps a response.

The web keeps one origin: `vercel.json` forwards `/api`, `/webhooks` and `/health` to `API_ORIGIN` and sends the same Content-Security-Policy as nginx, which a test compares. The image of the API is published to the container registry of GitHub from `main`, after every job passes.

Without the setting nothing changes behind nginx.

## Consequences

- The secret is a credential of the deployment, kept in Vercel and in Azure. Changing it refuses requests until both have the new value.
- The counts by address are in the memory of one instance, as the rest of the limiter: more replicas multiply the edge limit.
- That Vercel sends the address of the client in `X-Real-IP` comes from its documentation. It is checked by hand after a deployment ([guide](../operations/deployment-free-tier.md#check-the-deployment)).
- The policy of the web is written twice, in nginx and in `vercel.json`.
- With no instance running, no background job runs: an unpaid order expires when something wakes the API.

## Alternatives considered

- Trusting `X-Forwarded-For` from Vercel by its addresses: they are not fixed on the free plan.
- Restricting the entry of the container to Vercel by address: the same problem.
- Letting the browser call the API on its own origin: the session cookie is `SameSite=Strict` and the policy allows only the own origin.
- nginx in front of the API in Azure: it would not tell Vercel apart from anyone else either, and adds a container.

## Links

- [ADR-0032](0032-move-the-backend-to-dotnet-and-out-of-the-database.md)
