# Architecture decision records

One decision per file, written from [the template](0000-template.md). New decisions get the next free number and a line in [the decision log](../progress/decision-log.md).

| ADR | Title | Status |
|---|---|---|
| [0001](0001-modular-monolith-with-vertical-slices.md) | Modular monolith with vertical slices | Accepted |
| [0002](0002-critical-rules-in-stored-procedures-and-checks.md) | Critical rules in stored procedures and CHECK constraints | Accepted |
| [0003](0003-own-forward-only-migration-runner-in-node.md) | Own forward-only migration runner in Node | Superseded by 0045 |
| [0004](0004-idempotency-at-two-levels.md) | Idempotency at two levels | Accepted |
| [0005](0005-server-never-takes-cards.md) | The server never takes cards: own deposit flow and hosted card checkout | Accepted |
| [0006](0006-order-lifecycle.md) | Order lifecycle | Accepted |
| [0007](0007-stock-reservation-as-expiring-counter.md) | Stock reservation as an expiring counter | Accepted |
| [0008](0008-vat-included-and-how-it-is-calculated.md) | VAT included and how it is calculated | Accepted |
| [0009](0009-definition-of-completed-order-for-reports.md) | Definition of "completed order" for reports | Accepted |
| [0010](0010-layered-rate-limiting.md) | Layered rate limiting | Accepted |
| [0011](0011-contract-first-openapi.md) | Contract-first OpenAPI | Accepted |
| [0012](0012-versioning-of-sql-objects-and-expand-contract.md) | Versioning of SQL objects and expand/contract | Accepted |
| [0013](0013-cart-with-absolute-quantities.md) | Cart with absolute quantities | Accepted |
| [0014](0014-order-created-as-pending-payment.md) | Order created as PendingPayment | Accepted |
| [0015](0015-payment-state-separated-from-order-state.md) | Payment state separated from order state | Accepted |
| [0016](0016-deposit-window-capped-by-delivery-date.md) | Deposit window capped by the delivery date | Accepted |
| [0017](0017-own-recurrente-adapter.md) | Own Recurrente adapter | Accepted |
| [0018](0018-storage-of-payment-proofs.md) | Storage of payment proofs | Accepted |
| [0019](0019-half-even-rounding-and-integer-arithmetic.md) | Half-even rounding and integer arithmetic | Accepted |
| [0020](0020-amounts-as-decimal-strings-in-the-api.md) | Amounts as decimal strings in the API | Accepted |
| [0021](0021-financial-movements-ledger.md) | Financial movements ledger | Accepted |
| [0022](0022-windows-linux-environment-and-npm-run.md) | Windows/Linux environment and npm run | Accepted |
| [0023](0023-sql-tests-with-tsqlt-in-ci-only.md) | SQL tests with tSQLt in CI only | Accepted |
| [0024](0024-language-and-spelling-conventions.md) | Language and spelling conventions | Accepted |
| [0025](0025-database-collation.md) | Database collation Latin1_General_100_CI_AS_SC | Accepted |
| [0026](0026-refresh-token-in-an-httponly-cookie.md) | Refresh token in an HttpOnly cookie | Accepted |
| [0027](0027-guest-accounts-for-checkout-without-registering.md) | Guest accounts for checking out without registering | Accepted |
| [0031](0031-packagings-share-one-stock-measured-in-units.md) | Packagings share one stock measured in units | Accepted |
| [0032](0032-move-the-backend-to-dotnet-and-out-of-the-database.md) | Move the backend to .NET and out of the database | Accepted |
| [0033](0033-dotnet-backend-architecture.md) | Architecture of the .NET backend | Accepted |
| [0034](0034-api-versioning-and-openapi-documents.md) | API versioning and OpenAPI documents | Accepted |
| [0035](0035-second-factor-for-the-staff.md) | Second factor for the staff | Accepted |
| [0036](0036-access-token-key-rotation.md) | Access token key rotation | Accepted |
| [0037](0037-content-security-policy-in-report-only-mode.md) | Content-Security-Policy in report-only mode | Accepted |
| [0038](0038-log-redaction-in-the-dotnet-backend.md) | Log redaction in the .NET backend | Accepted |
| [0039](0039-vulnerability-scans-in-ci.md) | Vulnerability scans for dependencies and images in CI | Accepted |
| [0040](0040-breached-password-check.md) | Refuse passwords that appear in known breaches | Accepted |
| [0041](0041-content-security-policy-enforced.md) | Enforce the Content-Security-Policy | Accepted |
| [0042](0042-card-payments-behind-a-switch-and-a-provider-port.md) | Card payments behind a switch and a provider port | Accepted |
| [0043](0043-revocable-access-tokens.md) | Revocable access tokens | Accepted |
| [0044](0044-payment-kinds-as-strategies.md) | One strategy per payment kind | Accepted |
| [0045](0045-migration-runner-in-dotnet.md) | The migration runner is a .NET console tool | Accepted |
| [0046](0046-payment-proofs-in-s3-compatible-storage.md) | Payment proofs can live in S3-compatible storage | Accepted |
| [0047](0047-azure-sql-database-in-the-migrator.md) | The migrator supports Azure SQL Database | Accepted |
| [0048](0048-the-api-behind-a-proxy-that-is-not-nginx.md) | The API can stand behind a proxy that is not nginx | Accepted |
| [0049](0049-watching-and-backing-up-a-deployment-on-free-tiers.md) | Watching and backing up a deployment on free tiers | Accepted |
| [0050](0050-notices-through-an-outbox.md) | Notices go out through an outbox | Accepted |
| [0051](0051-password-recovery-and-email-verification.md) | Password recovery and email verification by single-use links | Accepted |
| [0052](0052-product-photos.md) | Product photos resized by the browser | Accepted |
| [0053](0053-product-videos-and-gallery.md) | Product videos and the gallery of the product page | Accepted |
| [0054](0054-personal-data-and-terms.md) | Personal data and the acceptance of the terms | Accepted |
