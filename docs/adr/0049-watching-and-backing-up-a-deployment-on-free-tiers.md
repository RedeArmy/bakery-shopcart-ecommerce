# ADR-0049: Watching and backing up a deployment on free tiers

- **Status:** Accepted
- **Date:** 2026-12-31
- **Extends:** [ADR-0048](0048-the-api-behind-a-proxy-that-is-not-nginx.md)

## Context

The free database of Azure SQL has 100 000 vCore seconds a month and pauses after 15 minutes without use; that delay cannot be changed. The API sleeps without traffic, but whatever wakes it starts the background jobs, and they query the database. So anything that calls the API often, a monitor included, keeps the database awake and uses up the month. The same database keeps seven days of point-in-time restore and no long-term backup, and the free storage of the proofs keeps none.

Nobody would learn that a screen broke in a browser, that the shop does not answer or that the proofs were lost.

## Decision

- The browser sends the errors it could not handle to `POST /api/v1/platform/client-errors`, which writes one line to the log of the API. No third party and no account.
- A scheduled GitHub workflow checks the web every hour and the API with its database once a day. It runs only when the repository variable `SHOP_URL` is set; a failure reaches the owner as the e-mail of a failed workflow.
- The proofs are copied out of their storage with `--copy-proofs <folder>` of the API, which only adds files.
- The database relies on the point-in-time restore of Azure, plus an export kept by the owner.

## Consequences

- The API can be down for almost a day before the workflow notices, and for an hour in the case of the web.
- GitHub disables the scheduled workflows of a public repository after 60 days without activity.
- The copy of the proofs and the export run when the owner runs them: nothing schedules them, and they hold personal data.
- Alerts on errors, job runs and storage wait for the deployment, where the platform can raise them.

## Alternatives considered

- An uptime service every few minutes: it would use up the free database.
- An error tracking service in the browser: another account, another processor of personal data and another origin in the Content-Security-Policy.
- Storing the backups as artefacts of a workflow: the repository is public, and so are they for anyone signed in.

## Links

- [Runbook](../operations/runbook.md#watching-the-deployment)
