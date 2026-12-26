# Card payments

The server never collects cards: the customer pays on the page of the provider ([ADR-0005](../adr/0005-server-never-takes-cards.md)). The design is [ADR-0042](../adr/0042-card-payments-behind-a-switch-and-a-provider-port.md) and the code is in `dotnet/src/Contexts/Payments/ShopCart.Payments/Infrastructure/Cards`.

**The Recurrente adapter has never been run against the provider.** What it sends and expects comes from the public documentation, summarised below. A live key is refused at start-up.

## What the public documentation says (verified)

| Topic | Detail |
|---|---|
| Base URL | `https://app.recurrente.com/api` |
| Authentication | Headers `X-PUBLIC-KEY` and `X-SECRET-KEY`. Credential check: `GET /api/test` |
| Create checkout | `POST /api/checkouts` with `items[{name, amount_in_cents, currency: "GTQ", quantity}]`, `success_url`, `cancel_url`. Responds with `checkout_url` |
| Query checkout | `GET /api/checkouts/:id` (with `X-SECRET-KEY`). Returns `status` (for example `paid`), `metadata`, `expires_at`, `payment`, `payment_method` |
| Sandbox vs production | Same URL; the key prefix decides (`pk_test_`/`sk_test_` or `pk_live_`/`sk_live_`). **Test keys do not send webhooks.** Test card `4242 4242 4242 4242` |
| Webhooks | Delivered through **Svix**: headers `svix-id`, `svix-timestamp`, `svix-signature` (`v1,<base64-hmac>`); a `whsec_…` secret per endpoint |
| Events | `payment_intent.succeeded`, `payment_intent.failed`, `bank_transfer_intent.*`, `subscription.*`, `setup_intent.*` |
| Webhook retries | Immediate, 1 min, 5 min, 30 min, 2 h, 6 h until a 2xx |
| `payment_intent.succeeded` payload | Includes `checkout.id`, `checkout.status`, `checkout.metadata`, `amount_in_cents`, `currency`, `fee`, `customer` |
| Refunds | `/api/refunds` exists |

## To check with test keys before live keys are accepted

1. The fields of the checkout creation and of its answer, including `expires_at`.
2. The shape and names of the events actually delivered, and whether test keys deliver any.
3. The refund call and whether partial refunds are possible with the processor of the account.
4. Whether the amount charged can differ from the amount of the checkout.

## What is built

| Piece | Behaviour |
|---|---|
| Switch | A card is offered only if the deployment enables it, the provider has complete credentials and the method is active in the panel. Turning it off stops new card payments only |
| Port | `ICardGateway` creates and reads checkouts; `ICardWebhook` verifies and translates events. Two adapters: Recurrente and a local simulator |
| Webhook | `POST /webhooks/recurrente`: verifies the Svix signature over the raw body with a five-minute tolerance, discards a repeated `svix-id`, reads the `intent.*` events and records the provider fee |
| Confirmation | Signed webhook; `POST /orders/{id}/payment/verify` when the customer returns; a reconciliation task every five minutes. Returning to the shop is never proof of payment |
| Late or different charge | A charge on a cancelled or expired order, or of another amount, never pays the order and opens a pending refund |
| Simulator | `CARD_PAYMENTS_PROVIDER=Simulator` sends the customer back to the order and never reports it as paid |

Settings are in the [configuration reference](../operations/configuration-reference.md).
