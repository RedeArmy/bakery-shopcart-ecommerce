# ADR-0044: One strategy per payment kind

- **Status:** Accepted
- **Date:** 2026-12-26

## Context

The checkout and four screens compared the payment kind with the strings `Deposit`, `Cash` and `Card`. A kind that none of them knew did not fail: the checkout gave it the deadline of the card and the payment screen treated it as a deposit. New ways to pay are expected, although no second provider has been chosen.

## Decision

We will keep what changes with the kind of a payment in one place on each side.

- **Checkout (.NET).** `IPaymentKindRule` says whether the deployment offers the kind, why a customer cannot choose it, when the payment expires and whether it records a deposit. There is one class per kind, and a kind without one is an error.
- **Screens (React).** `payment-kinds.tsx` maps each kind of the API contract to its checkout text, its panel, its status texts and its notice. The map is typed by the contract, so a new kind does not compile until it has an entry. A kind that an old page does not know shows the status of the payment and nothing else.
- **What the staff does** stays as it is. Approving a deposit and collecting cash are different operations that share the confirmation of the payment.
- **A bank account is data,** not a strategy: the administrator adds one without a change in the code.
- **Card providers** keep their own ports, `ICardGateway` and `ICardWebhook` ([ADR-0042](0042-card-payments-behind-a-switch-and-a-provider-port.md)).

## Consequences

- A new kind needs a migration for `CK_PaymentMethods_Kind`, its rule, its entry in the screens and its texts.
- The provider is still one for the whole deployment. When a second provider is chosen, this has to change first:
  - the provider has to be chosen per payment method;
  - `CK_Payments_ExternalOnlyForCard` and `CK_Payments_ProviderOnlyForCard` only accept an external reference and a provider on method 1;
  - `CK_ReceivedWebhooks_Provider` only accepts `Recurrente`;
  - `ICardWebhook` reads an event synchronously and the port has no capture step, which some providers need;
  - payments are only accepted in GTQ.

## Alternatives considered

- **One strategy for the whole life of a payment:** the reviews of the staff would share an interface without sharing behaviour.
- **Choosing the provider per method now:** it would weaken constraints of the database for a provider that does not exist.
