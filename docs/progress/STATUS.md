# Status

Last update: 26 December 2026.

This page says where the project is today. What happened on each day is in the pull requests and in the git history; the reasons are in the [decision log](decision-log.md) and the [ADRs](../adr/README.md).

## Where the project stands

ShopCart began as a two-phase challenge, delivered in November 2026. Since 15 December it is a personal project, with no external deadline, and the work is the move of the backend from Express and stored procedures to .NET 10 and EF Core ([ADR-0032](../adr/0032-move-the-backend-to-dotnet-and-out-of-the-database.md)).

The move is slice by slice: both backends run side by side and nginx sends each route to the one that owns it.

| Served by .NET | Still in Express |
|---|---|
| Sign-in, second factor, accounts, addresses | `GET /admin/system/version`, `/jobs` and `/reconciliation` |
| Catalogue, branches, inventory, coupons | `GET /admin/dashboard/export` (Excel and PDF) |
| Cart, checkout, orders, returns | The jobs that purge, reconcile and sweep orphan proofs |
| Every payment: deposit, cash, card, refunds, expiry | |
| Dashboard reports and the audit log | |

The database still holds the schema, the constraints, the triggers and the procedures of what Express serves and of the jobs, the idempotency store and the retention purge.

## Last closed

Phase 6, payments: [PR 165](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/165) moved refunds and expiry to .NET and retired 18 procedures (`V0070`). That release is **not backwards compatible**: stop the old containers before migrating, or deploy both backends together.

After it, [PR 167](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/167) gave each payment kind its own strategy, in the checkout and in the screens ([ADR-0044](../adr/0044-payment-kinds-as-strategies.md)), with no change for the three existing kinds.

## Next

The order is in the [roadmap](ROADMAP.md): platform and scale (phase 7), then closure (phase 8).

## Open points

- The Recurrente adapter has never been run against the provider. It needs test keys, and the processor of the account has to be confirmed, because it decides whether partial refunds are possible. The card stays off.
- The card provider is one for the whole deployment. A second one needs the changes listed in [ADR-0044](../adr/0044-payment-kinds-as-strategies.md) first; none is chosen.
- Bank accounts can only be added or changed through the API: there is no screen for them.
- Rate limits are kept in the memory of each process (risk 10 in the [risk register](risk-register.md)).
- The full list of debt, with severity, is in the [technical debt register](../quality/technical-debt.md).

## Blockers

None.
