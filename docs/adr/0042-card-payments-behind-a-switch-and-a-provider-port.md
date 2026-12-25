# ADR-0042: Card payments behind a switch and a provider port

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

Card payments are wanted. [ADR-0005](0005-server-never-takes-cards.md) and [ADR-0017](0017-own-recurrente-adapter.md) planned them with the hosted checkout of Recurrente, written for Express, and neither was built. The .NET checkout hides the card method with a constant (`CheckoutRules.CardAvailable`). The shop must be able to turn the card off and, later, to use another provider.

The provider's documentation, read on 25 December 2026 and not yet tried with test keys, differs from what ADR-0017 and the design assumed:

- Only the `X-SECRET-KEY` header authenticates; no public key is used.
- A sandbox does send webhooks, to the endpoints registered with its test key.
- The current events are `intent.succeeded`, `intent.failed` and the rest of the `intent.*` family. An older account also receives the legacy family for the same payment.
- Creating a checkout accepts an `Idempotency-Key` (24 hours) and an `expires_at`. No endpoint expires a checkout.
- Partial refunds work only with some processors (CyberSource) and with cash; the others refund the whole balance.
- An unverified account has a cumulative processing cap of Q500.

## Decision

We will keep the hosted checkout (the server never receives a card number) and build it in .NET, inside phase 6.

**Switch.** A card payment is offered only when all of these hold:

1. `Payments:Card:Enabled` is `true`. It is `false` unless the deployment sets it.
2. `Payments:Card:Provider` names a registered provider whose credentials are complete. The host refuses to start when the switch is on and they are not.
3. The card payment method is active in the panel, so an administrator can pause it without a deployment.

Turning the card off stops **new** card payments only. Webhooks and reconciliation keep working for the payments already open.

**Provider port.** The card code talks to an `ICardGateway`: create and read a checkout, verify a webhook and turn it into our own event, refund, and state whether partial refunds are possible. Each payment records its provider, and each provider has its own webhook route (`/webhooks/{provider}`), so changing the active provider leaves earlier payments with the one that created them. We will write two adapters, Recurrente and a local simulator; another real provider is added when it is chosen.

**Recurrente adapter.** It subscribes to the `intent.*` family only, sends an `Idempotency-Key` with every creation and refund, sets `expires_at` to the end of the reservation, verifies the Svix signature over the raw body with a five-minute tolerance, discards a repeated `svix-id` and finds the payment by the checkout identifier. A browser returning to the shop is never taken as proof of payment.

**Order of work.** The deposit review and the ledger move first (PR 6.3), because a confirmed card payment uses them. Then the port, the switch, the adapters and the checkout creation with the card still off (PR 6.4), then the webhook, the check on return, the reconciliation and the screens (PR 6.5), and then the refunds (PR 6.6).

## Consequences

- The card can be switched off without removing code, and a fresh installation works with no provider account.
- `Payments` needs a provider column, and `ReceivedWebhooks` must accept each new provider through a migration.
- A partial return paid by card may have to be refunded outside the system, depending on the processor. The refund screen must say so.
- A checkout can still be paid after its order was cancelled, so the orphan payment and its pending refund remain necessary.
- `RECURRENTE_PUBLIC_KEY` is dropped, and `PAYMENTS_CARD_ENABLED`, which defaults to `true` in Express today, is replaced by a switch that defaults to off.
- Before PR 6.4 a sandbox account with test keys is needed, and the processor of the account has to be confirmed.

## Alternatives considered

- **Only the switch of the panel:** it cannot keep the card off where no credentials exist, and an administrator could offer a method that cannot charge.
- **A feature flag service:** another dependency for a single switch.
- **Calling Recurrente directly from the payment code:** adding or changing the provider would touch the money rules.
- **A second real provider now:** no provider has been chosen, so its adapter would rest on guesses.

## Links

- [ADR-0005](0005-server-never-takes-cards.md), which stands; [ADR-0017](0017-own-recurrente-adapter.md), which this updates
- [Threat model](../security/threat-model.md)
- [Recurrente webhooks](https://docs.recurrente.com/guides-english/getting-started/webhooks)
