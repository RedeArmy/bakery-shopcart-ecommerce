# ShopCart · .NET backend

The new backend, built module by module while the Express backend in `backend/` keeps serving the rest. The decisions are in [ADR-0032](../docs/adr/0032-move-the-backend-to-dotnet-and-out-of-the-database.md), [ADR-0033](../docs/adr/0033-dotnet-backend-architecture.md) and [ADR-0034](../docs/adr/0034-api-versioning-and-openapi-documents.md).

## Layout

```
dotnet/
  src/
    ShopCart.Host/                       composition root: versioning, OpenAPI, Swagger UI, problem details, telemetry
    ShopCart.SharedKernel/               Money, Result, DomainError, IClock, handler interfaces (no dependencies)
    ShopCart.PersistenceKernel/          what the contexts that write share: transaction, acting administrator and audit entry
    ShopCart.WebKernel/                  HTTP pieces the contexts share: the error body of the contract (no context, no EF)
    Contexts/Catalogue/
      ShopCart.Catalogue/                catalogue: public reads, and everything the administrator writes in it
    Contexts/Payments/
      ShopCart.Orders/                 orders: own and staff lists, detail, public tracking, status changes, cancellation and returns
      ShopCart.Payments/                 payment methods, bank accounts, the payment reads, the deposit attempts, the proofs, the deposit review, the cash confirmation and the card checkout behind its switch and the signed webhook of the provider, the check on return and the reconciliation
    Contexts/Branches/
      ShopCart.Branches/                 pickup branches: the public list and what the administrator writes
    Contexts/Identity/
      ShopCart.Identity/                 the account list of the administrator, the customer registration and the address book of the customer
    Contexts/Platform/
      ShopCart.Platform.Domain/          pure domain: no ASP.NET Core, no EF Core
      ShopCart.Platform/                 application slices (Features/*), endpoints and the module entry point
  tests/
    ShopCart.SharedKernel.Tests/         unit tests; the half-even vectors are shared with the SQL and TypeScript tests
    ShopCart.Architecture.Tests/         dependency rules that fail the build when broken
    ShopCart.Host.Tests/                 acceptance tests through the real pipeline, plus a SQL Server container fixture
```

## Commands

Run them from this folder. The SDK version is pinned in `global.json`.

```powershell
dotnet restore --locked-mode
```

```powershell
dotnet build ShopCart.slnx
```

```powershell
dotnet test --solution ShopCart.slnx
```

```powershell
dotnet format ShopCart.slnx --verify-no-changes
```

The tests that start SQL Server need Docker running. Start the API with `dotnet run --project src/ShopCart.Host`; it listens on `http://localhost:5080`, serves the API documents at `/openapi/v1.json` and Swagger UI at `/swagger` outside production.

## Docker and the edge

`dotnet/Dockerfile` builds from the repository root. The runtime image is a chiseled Ubuntu image (no shell, non-root user, with ICU), and the Compose service `dotnet-api` runs it with a read-only file system. The container has no curl, so its health check is the executable itself: `dotnet ShopCart.Host.dll --healthcheck` asks `/health/live` and exits 0 or 1.

nginx sends the migrated routes to `dotnet-api` (today `/api/v1/platform/` and the exact routes `/api/v1/branches`, `/api/v1/categories`, `/api/v1/products` and `/api/v1/products/{id}`) and everything else to the Express backend. A route that is only partly migrated gets an exact `location`, not a prefix: `/api/v1/admin/audit-log` and the five dashboard reports (`/admin/dashboard/summary`, `sales`, `sales-by-category`, `top-products` and `abandoned-carts`) are .NET, while the export of the dashboard (`/admin/dashboard/export`) stays in Express with its own cache of the reports. The payment methods, the bank accounts, the branches, the categories, the products and the variants of the administrator (`/admin/payment-methods`, `/admin/bank-accounts`, `/admin/branches`, `/admin/categories`, `/admin/products`, `/admin/variants` and the routes under them) and the addresses of the customer (`/addresses`) are .NET for every method, and so is the registration (`/auth/register`), while the rest of `/auth/` stays in Express; the accounts a payer sees (`/bank-accounts`), the payment attempts of an order (`/orders/{id}/payment`, also under `/admin`), the deposit and cash queues (`/admin/payments/deposits` and `cash`) and the list of refunds (`/admin/refunds`) are .NET too, while the proofs, the review, the cash confirmation and the closing of a refund stay in Express. Each migration adds its own `location` before the general `/api/` rule in `docker/nginx/nginx.conf`. The edge creates the `X-Request-Id` and the service returns it and tags its trace with it.

## Database access

The .NET backend reads tables through EF Core with hand-written mappings (`IEntityTypeConfiguration`); there are no EF migrations, the `V*` scripts own the schema (ADR-0032). The application account cannot read tables (ADR-0002), so each migrated context needs its read access in two places: a `GRANT SELECT` to the role `shopcart_reader` in a new migration (see `V0020`), and nothing else, because the runner adds the account to that role on every start. The dashboard reports (`ShopCart.Dashboard`) read more tables than any other context, so V0023 grants them by column only, leaving out the free text of a customer, the guest cart token and the payment data. The order reads (V0049) later added the inscription of an order line, which the order detail shows, so the application account can now read it; the reason of a return and the amounts, references and keys of a payment stay unreadable. Their dates follow Guatemala (UTC-6, no daylight saving time since 2006): a day starts at 06:00 UTC, and `ReportRange` is the one place that knows it. A sale is a paid order that is not cancelled, counted by `PaidAt`, minus its returns (ADR-0009); amounts are added in whole cents and the average ticket rounds half to even (ADR-0019). The reports are not cached in .NET yet: the 30 requests a minute per account bound the load, and Express keeps its own cache for the export.

A schema-level `DENY` beats any `GRANT`, which is why the runner no longer denies anything on the schema: without a `GRANT` the account can neither read nor write a table.

## Writes

A context that writes gets its permissions on the role `shopcart_writer` (V0025), table by table; the audit log only accepts inserts. A write runs through `RunAsAdministratorAsync` (`ShopCart.PersistenceKernel`): one transaction through the execution strategy of EF Core, the check that the actor is still an active administrator and the audit entry in the same transaction. The sign-in (`/auth/login`, `/auth/refresh`, `/auth/logout`, `/auth/me`) and the guest accounts (`/auth/guest`, `/auth/guest/contact`) sign the access token itself (`AccessTokenIssuer`, HS256 with the same secret as Express) and keeps the refresh tokens as an HMAC with the same pepper, so a session started in one backend works in the other; the argon2id hash is verified with the parameters of each stored hash. A guest is created and updated only through the view `VW_Guest_Accounts` (V0036), which accepts nothing but guests with the unusable hash `!`. The status change of an account (`PATCH /admin/users/{id}`) runs the same way, with raw statements for the status, the lock and the refresh tokens, because the application login can update only those columns of `Users` (V0034). The writes of a customer on their own data (the addresses) need neither: the owner is part of the query. The registration is anonymous and limited to 5 a minute per address; its argon2id hash has the parameters and format of `@node-rs/argon2`, because sign-in in Express verifies it. Its body is read with `BodyReader` (unknown fields are ignored, a wrong type is never converted) and `RequireIdempotency` gives the route the `Idempotency-Key` behaviour of Express, on the same `IdempotentRequests` table (`SqlIdempotencyStore`). The order of the filters is authorisation, rate limit, idempotency.

Errors on a migrated route keep the body of the contract, `{ "error": { "code", "message", "requestId", "details" } }` (`ShopCart.WebKernel`), because the frontend reads `error.code`; Problem Details stay for what the contract does not document (an unexpected 500).

The connection comes from the same `DB_*` variables as the Express backend, or from `ConnectionStrings:ShopCart` when it is set.

## Pricing

`ShopCart.Pricing` is the one context with no web or data layer: the rules of the cart amounts as pure code. The discount of a coupon split between the lines with the largest remainder method, the status of a coupon, the reason it is rejected with and the VAT that a price already includes. Money stays in whole cents and rounds half to even once (ADR-0019). The Cart context calls it for the cart view and for the order. The SQL functions that did this are no longer in the database; the test fixture keeps them as the reference, and `PricingParityTests` compares both to the cent on 400 random carts, every coupon status and rejection, and the VAT of many totals and rates.

## Cart

`ShopCart.Cart` shows the cart, applies or removes its coupon and changes its lines. It reads the lines, the stock and the coupon with SQL and gives the amounts to `ShopCart.Pricing`, so the totals are C#; The checkout lives here too: `POST /api/v1/checkout/start` holds the units of the cart in one transaction (`ReservationWriter`), `GET /api/v1/checkout/payment-methods` offers the methods for the date the system defines (`DeliveryWindow`), and `POST /api/v1/checkout/confirm` creates the order waiting for its payment (`OrderPlacer`), with the amounts of `ShopCart.Pricing`; The test fixture keeps `SP_Orders_CreateOrder` as the oracle of `CheckoutConfirmTests`. `SP_Cart_Get` and `SP_Inventory_ReserveStock` are no longer in the database; the test fixture keeps them as the oracle of `CartTests` and `CheckoutStartTests`. The cart is for an account or for a visitor with an `X-Cart-Token`: the routes accept a request with no token but refuse a token that is invalid (`AllowAnonymousButValidateTheToken`), and the limit of 60 a minute counts by account or by that token (`RateLimitPolicy.VisitorHeader`). It also sets and removes the lines (`PUT` and `DELETE /cart/items/{variantId}`) and merges the visitor cart at sign-in (`POST /cart/merge`). What a cart can ask for is `CartStock` (the free units plus what its own reservation holds, divided by the units of the pack, rounded down) and the merge is `CartMerge`, which adjusts to the stock and never raises; both are pure code with the rules of the procedures they replace (`SP_Cart_SetItemQuantity`, `SP_Cart_RemoveItem`, `SP_Cart_MergeGuest`, kept as the oracle of `CartLinesTests`). Every change takes the row lock of the cart and, for an account, releases its reservation in the same transaction (`ReservationRelease`). The idempotency scope of a visitor is its cart token.

## Contract

A migrated route has to answer what the stored procedure and `docs/api/openapi/openapi.yaml` say. Its acceptance test checks three things against a real SQL Server with the full schema: the body fulfils the OpenAPI schema (`OpenApiContract`), it equals the answer of the procedure it replaces on the same data (the oracle; when a procedure is retired its script moves to `tests/ShopCart.Host.Tests/ReferenceProcedures`, which only the test database receives), and the permissions of the application account. See `ListBranchesTests` and the catalogue tests (`SearchProductsTests` runs 22 combinations of criteria against the reference `SP_Products_Search`).

Known difference with Express, deliberate: the text of the validation messages is not the one of Zod (the code, the status and the field paths are).

The protected routes validate the same access token as Express (`ShopCart.WebKernel/Authentication`, JwtBearer): HS256 only, issuer `shopcart`, expiry required with no clock skew, `sub` an integer and `role` one of the three roles, otherwise a 401 `TOKEN_INVALID`; no header is `UNAUTHENTICATED` and a role that does not reach is a 403 `FORBIDDEN`, all with the error of the contract. The secret is the `JWT_ACCESS_SECRET` of Express, checked at start (24 characters at least, like Express). The library demands 256 bits for HS256, but `npm run up` generates 28-character secrets (224 bits) that Express accepts, so the HMAC is verified by hand, in constant time and with the algorithm pinned; tests with a 28-character vector issued by the Express code guard it. A bad token on a public route is ignored, as in Express. A staff request and any write also check that the account is active and that the `ver` claim is its current token version (`IAccessTokenState`, ADR-0043). `GET /api/v1/admin/branches` was the first one, followed by the account list (the `Identity` context) and the audit log (the `Audit` context), whose limit of 30 a minute is counted per account as in Express (`RateLimitPolicy.PerAccount`), and by the catalogue reads of the administrator (the category list, flat as the stored procedure returns it, and the search and the sheet of a product with the deactivated ones: the public handlers with an `IncludeInactive` flag that only the administrator routes set); nginx sends only the `GET` of that path to .NET (`map $request_method`), the writes stay in Express.

The 120 requests a minute per IP of the public catalogue are enforced in .NET, the second layer of ADR-0010 (`ShopCart.WebKernel/RateLimiting`: fixed window in memory behind `IRateLimitStore`, `RateLimit-*` on every response, `Retry-After` and the error of the contract on a 429). nginx keeps only its coarse general cap, and answers its own 429 with the error of the contract. The client address comes from `X-Forwarded-For` with one trusted hop, as `trust proxy 1` does in Express: nginx replaces the header with the address it sees and the port of the service is not published. The headers of the proxy are defined once at server level and no `location` may redefine them (a test guards it): in nginx a single `proxy_set_header` in a location drops all the inherited ones, which left .NET without the real client address.

## Rules

- Warnings are errors, nullable references are on, and every package version lives in `Directory.Packages.props` with lock files.
- A domain project never references a framework; the architecture tests and the compiler enforce it.
- A feature slice never depends on another slice. Contexts talk through public contracts and domain events.
- Write the test first.
- Adding a package means adding it to `Directory.Packages.props` and committing the regenerated `packages.lock.json` files.
