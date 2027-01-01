# ADR-0050: Notices go out through an outbox

- **Status:** Accepted
- **Date:** 2027-01-01

## Context

The shop never wrote to anyone (TD-41). A notice must exist when, and only when, the change that causes it is committed (FD-03), and a slow or failing mail server must not delay or break an order (FD-13). The deployment runs on free tiers, so there is no message broker.

## Decision

- Each notice is a row of `dbo.Outbox`, written in the transaction of the change. It holds what happened and the id of the order or account, never an address or a text.
- A job of the API sends what is pending every `JOB_MAIL_SECONDS`. It claims the rows before sending, so two replicas do not send the same one, and retries a failure up to five times, later each time.
- The text is composed when it is sent, with the data of that moment.
- Mail leaves over SMTP with STARTTLS, with the client of .NET, so any provider works and no package is added. Without `MAIL_SMTP_HOST` the notices are discarded and marked as such.
- Closed rows are deleted after thirty days through `VW_Purge_Outbox`.

## Consequences

- A mail can arrive twice if the process dies after sending and before recording it.
- Two quick changes of an order can send the current status twice.
- The job queries the database, which keeps a free database awake like the other jobs (TD-53).
- A notice that failed five times stays unsent until someone looks at the log.

## Alternatives considered

- Sending inside the request: an order would fail or wait because of the mail server.
- The API of a mail provider: better reports, but it ties the code to one provider and needs its key.
- A queue service: one more thing to run, for a few mails a day.
