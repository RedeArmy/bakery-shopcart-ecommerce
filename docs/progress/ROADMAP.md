# Roadmap

The work after the challenge: move the backend to .NET, then grow the product. A phase is closed when its pull requests are merged and the required checks of `main` pass. The numbering is the one the [technical debt register](../quality/technical-debt.md) uses.

## Done

| Phase | Content |
|---|---|
| Challenge | Database, backend and frontend of the original brief, delivered in November 2026 ([acceptance criteria map](../quality/acceptance-criteria-map.md)) |
| 0 to 4 | .NET 10 solution, edge routing, then identity, catalogue, branches, inventory, coupons, cart, orders, returns and the dashboard reads |
| 5 | Checkout: holding the stock, payment methods and order creation |
| 6 | Payments: reads, proofs, review, cash, card behind a switch, refunds and expiry ([PR 165](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/165) closed it). One strategy per payment kind ([PR 167](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/167), [ADR-0044](../adr/0044-payment-kinds-as-strategies.md)) |

## Pending

| Order | Phase | Content | Done when |
|---|---|---|---|
| 1 | **7 · Platform and scale** | Remaining jobs as .NET hosted services, rate limit shared between replicas, object storage for the proofs, retention | Two replicas of the API keep one limit and share the proofs |
| 2 | **8 · Closure** | Dashboard export and `admin/system` in .NET; Express, its procedures and the Node runner removed | No Node process serves a request (met by the first step: the edge sends everything to .NET; removing the code is pending) |
| 3 | **9, 10 and 11 · Product and storefront** | Pickup slots and capacity, public storefront, limited drops | Each one gets its own analysis before it starts |
| 4 | **13 · Bakery ERP** | Purchasing, recipes and production that write stock through the same rules as sales | Each one gets its own analysis before it starts |

Card payments are wanted ([ADR-0042](../adr/0042-card-payments-behind-a-switch-and-a-provider-port.md)). Before real keys are accepted the Recurrente adapter has to be run with test keys.

Outside the phases, and without a date:

- A second card provider, only once one is chosen: first the changes listed in [ADR-0044](../adr/0044-payment-kinds-as-strategies.md).
