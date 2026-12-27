# Payment method availability rule

`GET /checkout/payment-methods` returns the methods that are **active in the panel** and apply to the way of receiving the order (home delivery or branch pickup). Then, by kind:

| Kind | Extra condition |
|---|---|
| Deposit | At least one bank account is active (`DEPOSIT_UNAVAILABLE_NO_ACCOUNT` otherwise), the delivery date respects the lead time (`DELIVERY_DATE_TOO_SOON` otherwise) and leaves at least `MinDepositHours` to pay (`DEPOSIT_UNAVAILABLE_FOR_DATE`). The method is listed as unavailable with its reason. The deadline is the earlier of `DepositReservationHours` from now and the start of the delivery day less the lead time |
| Cash | None beyond the above; it expires at the end of the delivery day (Guatemala time) |
| Card | Listed only when the deployment turns it on: `CARD_PAYMENTS_ENABLED=true` with a provider (`Simulator` or `Recurrente`) whose credentials are complete |

- **With the card switch on and incomplete credentials, the .NET API does not start.** Recurrente needs a secret key and a webhook secret, and only test keys (`sk_test_`) are accepted until the adapter has been run against the provider ([ADR-0042](../adr/0042-card-payments-behind-a-switch-and-a-provider-port.md)).
- Turning the card off stops new card payments; webhooks and reconciliation keep serving the open ones.
- The backend validates the method again when the order is created: an inactive or unavailable one answers `422 PAYMENT_METHOD_UNAVAILABLE`.
- With a single method, checkout shows it preselected without a selector.

The settings are in the [configuration reference](../operations/configuration-reference.md).
