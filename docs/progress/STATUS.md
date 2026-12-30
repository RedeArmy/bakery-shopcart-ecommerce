# Status

Last update: 30 December 2026.

This page says where the project is today. What happened on each day is in the pull requests and in the git history; the reasons are in the [decision log](decision-log.md) and the [ADRs](../adr/README.md).

## Where the project stands

ShopCart began as a two-phase challenge, delivered in November 2026. Since 15 December it is a personal project, with no external deadline, and the work has been the move of the backend from Express and stored procedures to .NET 10 and EF Core ([ADR-0032](../adr/0032-move-the-backend-to-dotnet-and-out-of-the-database.md)).

The backend is now all .NET: nginx sends it the whole API, the webhooks and the probes, and the Express backend is no longer in the repository.

The database holds the schema, the constraints, the triggers and the views the application reads; it has no stored procedure or function left (`V0078`). The migrations are applied by `dotnet/tools/ShopCart.Migrator` ([ADR-0045](../adr/0045-migration-runner-in-dotnet.md)); no Node process is needed to run the application.

## Last closed

Phase 6, payments: [PR 165](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/165) moved refunds and expiry to .NET and retired 18 procedures (`V0070`). That release is **not backwards compatible**: stop the old containers before migrating, or deploy both backends together.

After it, [PR 167](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/167) gave each payment kind its own strategy, in the checkout and in the screens ([ADR-0044](../adr/0044-payment-kinds-as-strategies.md)), with no change for the three existing kinds.

With the procedures gone, the rules they held were matched with what holds them today (section 10 of the [technical debt register](../quality/technical-debt.md)). The two that needed work are done: an order whose lines do not add up to its header is refused inside the transaction, and the limit of deposit attempts is tested.

## Next

The order is in the [roadmap](ROADMAP.md): platform and scale (phase 7), where object storage for the proofs is what remains, then a load test before the storefront and the drops. Of the closure (phase 8), the retirement of tSQLt is left.

## Open points

- The Recurrente adapter has never been run against the provider. It needs test keys, and the processor of the account has to be confirmed, because it decides whether partial refunds are possible. The card stays off.
- The card provider is one for the whole deployment. A second one needs the changes listed in [ADR-0044](../adr/0044-payment-kinds-as-strategies.md) first; none is chosen.
- Rate limits of the sensitive routes are shared by the replicas; the rest are kept in the memory of each process (risk 10 in the [risk register](risk-register.md)).
- The full list of debt, with severity, is in the [technical debt register](../quality/technical-debt.md).

## Blockers

None.
