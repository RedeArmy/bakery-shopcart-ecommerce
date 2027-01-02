# Database migration register

| Field | Value |
|---|---|
| Document ID | DB-MIG-REG |
| Owner | Database owner of the ShopCart project |
| Classification | Internal |
| Status | Active, controlled document |
| Last reviewed | 30 October 2026 |
| Governing decisions | [ADR-0003](../adr/0003-own-forward-only-migration-runner-in-node.md), [ADR-0012](../adr/0012-versioning-of-sql-objects-and-expand-contract.md), [ADR-0023](../adr/0023-sql-tests-with-tsqlt-in-ci-only.md) |
| Related documents | [Versioning](versioning.md), [ER diagram](er-diagram.md), [Naming standard](naming-standard.md), [Migrator README](../../dotnet/tools/ShopCart.Migrator/README.md) |

## 1. Purpose and scope

This register is the single, controlled record of every structural change applied to the ShopCart database through a versioned migration (`V####`). For each migration it states what changed, why, what it depends on, how it was verified, how it can be reversed and who approved it.

It complements, and does not replace, the machine records: the `SchemaVersion` table is the source of truth for what a given database has actually run, and `npm run db:verify` proves it still matches the repository. This document is the source of truth for **intent and approval**.

Programmable objects (`R####`) are versioned by the header of each file and recorded in `ObjectVersions`; seeds (`S####`) are recorded in `SchemaVersion`. Objects are out of scope here until they change a contract; seeds that load reference data are registered in section 5 (see also section 8).

## 2. Rules of the register

1. **One row per migration, added in the same pull request that adds the file.** A migration without a register entry is not merged.
2. **Migrations are immutable once applied** to any shared environment (CI counts only when the migration is merged to `main`). A mistake is corrected by a new migration (forward-only). While a migration exists only on an unmerged branch it may still be corrected, and the checksum in this register is updated in the same commit.
3. **Checksums are SHA-256 of the file after removing the byte order mark and normalising line endings to LF**, exactly as the migrator computes them, so they are identical on Windows and Linux.
4. **Every entry states its rollback strategy.** The database has no automatic down migrations; the strategy is the compensating change, the restore point or the statement that the change is additive and needs none.
5. **Breaking changes follow expand and contract** ([versioning](versioning.md)): add the new structure, move the code, then remove the old structure in a later migration, each with its own entry.
6. **Every entry names the tests that prove it.** A constraint, unique index or trigger without a tSQLt case is not complete (see `docs/database/versioning.md`).
7. **Names follow the glossary and the naming standard**; comments in the SQL are Spanish and explain the reason.

## 3. Lifecycle and statuses

| Status | Meaning |
|---|---|
| Draft | Written on a branch, not yet reviewed |
| In review | Pull request open, checks running |
| Approved | Reviewed and merged to `main`; immutable from this point |
| Applied | Run by the pipeline or in an environment other than the author's machine, and recorded in `SchemaVersion`. The throwaway database of the CI job counts |
| Superseded | A later migration has replaced part of its effect (the row stays; the later entry references it) |

Environment states used in the register: **Verified** (run and checked), **Pending** (not run yet), **Not deployed** (no such environment exists yet).

## 4. Summary

| ID | File | Title | Type | Risk | Status |
|---|---|---|---|---|---|
| V0001 | `V0001__create_security_tables.sql` | Security tables | Schema, additive | Low | Applied |
| V0002 | `V0002__create_catalogue_tables.sql` | Catalogue and addresses | Schema, additive | Low | Applied |
| V0003 | `V0003__create_inventory_tables.sql` | Inventory ledger | Schema, additive | Low | Applied |
| V0004 | `V0004__create_cart_and_coupon_tables.sql` | Carts and coupons | Schema, additive | Low | Applied |
| V0005 | `V0005__create_order_tables.sql` | Orders, statuses and coupon usages | Schema, additive | Medium | Applied |
| V0006 | `V0006__create_reservation_tables.sql` | Stock reservations | Schema, additive | Low | Applied |
| V0007 | `V0007__create_payment_tables.sql` | Payments, returns and financial ledger | Schema, additive | High | Applied |
| V0008 | `V0008__create_platform_tables.sql` | Idempotency, audit, configuration, DDL history | Schema, additive | Low | Applied |
| V0009 | `V0009__create_triggers_and_permissions.sql` | Triggers and permissions | Schema, behaviour | High | Applied |
| V0010 | `V0010__add_foreign_key_indexes.sql` | Foreign key support indexes | Schema, additive | Low | Applied |
| V0011 | `V0011__add_one_active_reservation_per_cart.sql` | One active reservation per cart | Schema, additive | Low | Applied |
| V0012 | `V0012__add_retention_indexes_and_category_foreign_key.sql` | Operation and retention indexes, category foreign key | Schema, additive | Low | Draft |
| V0013 | `V0013__add_guest_accounts.sql` | Guest accounts | Schema, additive | Medium | Draft |
| V0014 | `V0014__add_normalised_email_key.sql` | Normalised email key for the coupon limit | Schema, additive | Low | Draft |
| V0015 | `V0015__add_branches_and_pickup.sql` | Branches and pickup | Schema, additive | Medium | Draft |
| V0016 | `V0016__add_delivery_notes.sql` | Delivery notes | Schema, additive | Low | Draft |
| V0017 | `V0017__payment_methods_maintenance.sql` | Payment methods maintenance | Schema, additive | Medium | Draft |
| V0018 | `V0018__remove_guest_recovery.sql` | Remove the guest recovery | Schema, contract | Low | Draft |
| V0019 | `V0019__add_packaging_units.sql` | Packagings share one stock in units | Schema, additive | High | Draft |
| V0020 | `V0020__add_read_role_for_the_dotnet_backend.sql` | Read role for the .NET backend | Permissions | High | Draft |
| V0021 | `V0021__grant_catalogue_read_to_the_dotnet_role.sql` | Catalogue read for the .NET role | Permissions | Medium | Draft |
| V0022 | `V0022__grant_users_and_audit_read_to_the_dotnet_role.sql` | Users and audit log read for the .NET role | Permissions | High | Draft |
| V0023 | `V0023__grant_dashboard_read_to_the_dotnet_role.sql` | Dashboard read for the .NET role | Permissions | High | Draft |
| V0024 | `V0024__retire_the_read_procedures_served_by_dotnet.sql` | Retire the read procedures served by .NET | Procedures | Medium | Draft |
| V0025 | `V0025__add_write_role_for_the_dotnet_backend.sql` | Write role for the .NET backend | Permissions | High | Draft |
| V0026 | `V0026__grant_category_writes_to_the_dotnet_role.sql` | Category writes for the .NET role | Permissions | Medium | Draft |
| V0027 | `V0027__grant_product_writes_to_the_dotnet_role.sql` | Product writes for the .NET role | Permissions | Medium | Draft |
| V0028 | `V0028__grant_variant_writes_to_the_dotnet_role.sql` | Variant writes for the .NET role | Permissions | Medium | Draft |
| V0029 | `V0029__grant_bank_account_branch_and_address_writes_to_the_dotnet_role.sql` | Bank account, branch and address writes for the .NET role | Permissions | Medium | Draft |
| V0030 | `V0030__grant_account_registration_to_the_dotnet_role.sql` | Customer registration for the .NET role | Permissions | High | Draft |
| V0031 | `V0031__retire_the_write_procedures_served_by_dotnet.sql` | Retire the write procedures replaced by .NET | Objects | Medium | Draft |
| V0032 | `V0032__retire_the_creation_procedures_of_the_demo_seed.sql` | Retire the creation procedures of the demo seed | Objects | Medium | Draft |
| V0033 | `V0033__restrict_account_registration_to_customers.sql` | Registration only for customers | Permissions | High | Draft |
| V0034 | `V0034__grant_account_status_changes_to_the_dotnet_role.sql` | Account status changes for the .NET role | Permissions | High | Draft |
| V0035 | `V0035__grant_sign_in_to_the_dotnet_role.sql` | Sign-in for the .NET role | Permissions | High | Draft |
| V0036 | `V0036__restrict_guest_accounts_to_a_view.sql` | Guest accounts only through a view | Permissions | High | Draft |
| V0037 | `V0037__retire_the_session_and_guest_procedures.sql` | Retire the session and guest procedures | Objects | Medium | Draft |
| V0038 | `V0038__retire_the_unused_reads.sql` | Retire the unused reads | Objects | Medium | Draft |
| V0039 | `V0039__add_the_staff_second_factor.sql` | Add the staff second factor | Schema | Medium | Draft |
| V0040 | `V0040__grant_stock_movements_to_the_dotnet_role.sql` | Grant stock movements to the .NET role | Security | Medium | Draft |
| V0041 | `V0041__retire_the_inventory_procedures.sql` | Retire the inventory procedures | Objects | Medium | Draft |
| V0042 | `V0042__grant_coupon_administration_to_the_dotnet_role.sql` | Grant coupon administration to the .NET role | Security | Medium | Draft |
| V0043 | `V0043__retire_the_coupon_administration_procedures.sql` | Retire the coupon administration procedures | Objects | Medium | Draft |
| V0044 | `V0044__create_coupons_through_a_view.sql` | Create coupons through a view | Security | Medium | Draft |
| V0045 | `V0045__grant_cart_reads_and_coupon_changes_to_the_dotnet_role.sql` | Grant cart reads and coupon changes to the .NET role | Security | Medium | Draft |
| V0046 | `V0046__retire_the_cart_coupon_procedures.sql` | Retire the cart coupon procedures | Objects | Medium | Draft |
| V0047 | `V0047__grant_cart_lines_and_merge_to_the_dotnet_role.sql` | Grant cart lines and merge to the .NET role | Security | Medium | Draft |
| V0048 | `V0048__retire_the_cart_line_procedures.sql` | Retire the cart line procedures | Objects | Medium | Draft |
| V0049 | `V0049__grant_order_reads_to_the_dotnet_role.sql` | Grant order reads to the .NET role | Security | Low | Draft |
| V0050 | `V0050__retire_the_order_list_and_tracking_procedures.sql` | Retire the order list and tracking procedures | Objects | Medium | Draft |
| V0051 | `V0051__grant_order_status_changes_to_the_dotnet_role.sql` | Grant order status changes to the .NET role | Security | Medium | Draft |
| V0052 | `V0052__retire_the_order_status_cancel_and_detail_procedures.sql` | Retire the order status, cancel and detail procedures | Objects | Medium | Draft |
| V0053 | `V0053__grant_order_returns_to_the_dotnet_role.sql` | Grant order returns to the .NET role | Security | Medium | Draft |
| V0054 | `V0054__retire_the_return_procedure_and_the_order_rule_functions.sql` | Retire the return procedure and the order rule functions | Objects | Medium | Draft |
| V0055 | `V0055__grant_the_stock_reservation_to_the_dotnet_role.sql` | Grant the stock reservation to the .NET role | Security | Medium | Draft |
| V0056 | `V0056__retire_the_cart_read_and_the_reservation_procedures.sql` | Retire the cart read and the reservation procedures | Objects | Medium | Draft |
| V0057 | `V0057__grant_the_order_creation_to_the_dotnet_role.sql` | Grant the order creation to the .NET role | Security | High | Draft |
| V0058 | `V0058__retire_the_order_creation_procedures_and_functions.sql` | Retire the order creation procedures and functions | Refactor | Medium | Draft |
| V0059 | `V0059__grant_the_reservation_release_to_the_dotnet_role.sql` | Grant the reservation release to the .NET role | Security | Medium | Draft |
| V0060 | `V0060__retire_the_release_payment_method_list_and_abandoned_cart_procedures.sql` | Retire three procedures with no caller | Objects | Low | Draft |
| V0061 | `V0061__add_the_token_version_of_an_account.sql` | Add the token version of an account | Security | Medium | Draft |
| V0062 | `V0062__grant_the_payment_reads_to_the_dotnet_role.sql` | Grant the payment reads to the .NET role | Security | Low | Draft |
| V0063 | Grant the proof upload to the .NET role | Security | Low | Draft |
| V0064 | Grant the payment review to the .NET role | Security | Low | Draft |
| V0065 | Add the card provider of a payment and grant its checkout | Schema | Low | Draft |
| V0066 | Grant the card webhook to the .NET role | Security | Low | Draft |
| V0067 | Grant the card check to the .NET role | Security | Low | Draft |
| V0068 | Grant the refund closing to the .NET role | Security | Low | Draft |
| V0069 | Grant the order cancellation to the .NET role | Security | Low | Draft |
| V0070 | Retire the payment, cancellation and expiry procedures | Objects | Medium | Draft |
| V0071 | `V0071__grant_the_deposit_account_to_the_dotnet_role.sql` | Grant the deposit account to the .NET role | Security | Low | Draft |
| V0072 | `V0072__grant_the_purges_to_the_dotnet_role.sql` | Grant the data purges to the .NET role | Security | Medium | Draft |
| V0073 | `V0073__retire_the_purge_procedures.sql` | Retire the purge procedures | Objects | Medium | Draft |
| V0074 | `V0074__retire_the_reconciliation_job_procedure.sql` | Retire the reconciliation job procedure | Objects | Low | Draft |
| V0075 | `V0075__create_the_shared_rate_limit_windows.sql` | Create the shared rate limit windows | Tables | Low | Draft |
| V0076 | `V0076__limit_the_purges_to_expired_rows.sql` | Limit the purges to expired rows | Permissions | Medium | Draft |
| V0077 | `V0077__grant_the_schema_versions_to_the_dotnet_role.sql` | Read access to the schema versions | Permissions | Low | Draft |
| V0078 | `V0078__retire_the_unused_programmable_objects.sql` | Retire the unused programmable objects | Objects | Medium | Draft |
| V0079 | `V0079__let_the_application_change_the_shop_settings.sql` | Change the shop settings | Permissions | Medium | Draft |
| V0080 | `V0080__create_the_outbox.sql` | Create the outbox | Tables | Low | Draft |
| V0081 | `V0081__add_password_recovery_and_email_verification.sql` | Password recovery and email verification | Permissions | High | Draft |
| V0082 | `V0082__let_the_application_keep_product_photos.sql` | Keep product photos | Permissions | Medium | Draft |
| V0083 | `V0083__add_videos_to_the_product_media.sql` | Videos among the product media | Schema, additive | Low | Draft |
| V0084 | `V0084__purge_idle_guest_accounts.sql` | Purge idle guest accounts | Schema, security | Medium | Draft |
| V0085 | `V0085__let_a_customer_erase_the_account.sql` | Let a customer erase the account | Security | Medium | Draft |
| V0086 | `V0086__record_the_accepted_terms.sql` | Record the accepted terms | Schema, security | Low | Draft |
| V0087 | `V0087__let_the_administrator_limit_cash_orders.sql` | Let the administrator limit cash orders | Schema, security | Low | Draft |
| V0088 | `V0088__keep_closed_days_and_a_daily_limit_of_orders.sql` | Closed days and a limit of orders per day | Schema, security | Low | Draft |

Risk is the impact of a defect in the migration, not of running it: all nine run on an empty database, take no meaningful locks and move no data. **High** marks the migrations that protect money (V0007) or that can block legitimate writes if wrong (V0009).

## 5. Entries

Each entry uses the template in section 7. Common fields for V0001 to V0009 (V0010 carries its own):

| Field | Value |
|---|---|
| Author | Eder Yafeth Garcia Quiroa |
| Created | 30 October 2026 |
| Pull request | [#18](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/18), squash-merged to `main` on 30 October 2026 |
| Reviewer | Repository owner. The ruleset requires no approving review while the project has a single maintainer; the approval is the merge with all required checks green |
| Execution model | One transaction per script, applied by `npm run db:migrate` |
| Data migration | None: the database is empty when these run |
| Online impact | None: no existing data, no application connected yet |
| Local environment | Verified on 30 October 2026 (SQL Server 2022 container, applied twice, `db:verify` clean) |
| CI environment | Verified on 30 October 2026 (`sql-tests` job of pull request #18: 9 scripts applied, `db:verify` clean, 52 tests passed) |
| Production | Not deployed |

### V0001: Security tables

| Field | Value |
|---|---|
| File | `db/migrations/V0001__create_security_tables.sql` |
| SHA-256 | `69807e2f600c01f30c539b43f0ef782a71a20c64f3b1c364915d9b0bc8fb2bd6` |
| Description | Creates the identity model: roles, users and the refresh tokens that keep a session alive. Users are deactivated, never deleted, because orders and the audit log reference them. |
| Objects created | Tables `Roles`, `Users`, `RefreshTokens`; indexes `IX_RefreshTokens_User`, `IX_RefreshTokens_Family` |
| Key rules | Unique e-mail; role identifiers are fixed values, not `IDENTITY`; only the hash of a refresh token is stored; a token family can be revoked as a chain |
| Depends on | None (first migration) |
| Rollback | Additive. Compensating change: a later migration drops the tables in reverse order. Never needed before the first deployment |
| Tests | `Test_Schema` (existence, types) |
| Related decisions | ADR-0002 |

### V0002: Catalogue and addresses

| Field | Value |
|---|---|
| File | `db/migrations/V0002__create_catalogue_tables.sql` |
| SHA-256 | `b344124fb7368e39af64f42e7665bd28390433b11cd37b7908af6b6343401905` |
| Description | Creates the catalogue of products for sale: categories (with a parent), products with lead time, images, attributes, variants (SKU, price, stock) and customer delivery addresses. |
| Objects created | Tables `Categories`, `Products`, `ProductImages`, `Attributes`, `Variants`, `VariantAttributes`, `Addresses`; indexes `IX_Products_Category`, `UX_ProductImages_OnePrimary`, `IX_Variants_Product`, `IX_Addresses_User` |
| Key rules | Price includes VAT and is positive; `ReservedStock <= OnHandStock` as the anti-oversell safety net; one primary image per product; `ROWVERSION` for optimistic concurrency |
| Depends on | V0001 (`Users` for addresses) |
| Rollback | Additive. Compensating change: drop in reverse order |
| Tests | `Test_Constraints` (stock, price), `Test_Schema` |
| Related decisions | ADR-0007, ADR-0008 |

### V0003: Inventory ledger

| Field | Value |
|---|---|
| File | `db/migrations/V0003__create_inventory_tables.sql` |
| SHA-256 | `6289ee4a31742740385a63c6bfc795b6283c381809d8474f3991e7c482b122d1` |
| Description | Creates the stock ledger: every physical movement of a variant, with a signed quantity and the resulting balance. Reservations are not recorded here. |
| Objects created | Tables `InventoryMovementTypes`, `InventoryMovements`; indexes `IX_InventoryMovements_Variant_CreatedAt`, `UX_InventoryMovements_OneExitPerOrder` |
| Key rules | Quantity is never zero and the balance never negative; at most one exit per order and variant. The foreign key to `Orders` is added in V0005 |
| Depends on | V0001, V0002 |
| Rollback | Additive. Compensating change: drop the foreign key added by V0005, then the tables |
| Tests | `Test_Constraints` (one exit per order), `Test_Triggers` (append-only) |
| Related decisions | ADR-0007 |

### V0004: Carts and coupons

| Field | Value |
|---|---|
| File | `db/migrations/V0004__create_cart_and_coupon_tables.sql` |
| SHA-256 | `4d917db61dc90aa29462296249e3285352d36cf4f43c5bdfe31eb792ee1b7f36` |
| Description | Creates the shopping cart (for signed-in customers and guests), its lines and the coupon definitions. |
| Objects created | Tables `Carts`, `CartItems`, `Coupons`; indexes `UX_Carts_GuestToken`, `UX_Carts_OneActivePerUser`; foreign key `FK_Carts_Coupons` |
| Key rules | A cart has a user or a guest token; one active cart per user; quantities are absolute, between 1 and 99; the cart stores no price; percentage coupons cap at 100; usage count never passes the limit |
| Depends on | V0001, V0002 |
| Design deviation | `GuestToken` is unique through a **filtered unique index**, not a `UNIQUE` constraint. SQL Server treats `NULL` values as equal in a constraint, so the design's version would have allowed one signed-in cart in the whole table. Found by the constraint tests; recorded in the decision log |
| Rollback | Additive. Compensating change: drop `FK_Carts_Coupons`, then the tables |
| Tests | `Test_Constraints` (owner, active cart, guest token, coupon rules) |
| Related decisions | ADR-0013 |

### V0005: Orders, statuses and coupon usages

| Field | Value |
|---|---|
| File | `db/migrations/V0005__create_order_tables.sql` |
| SHA-256 | `dedb7808cecd07f9758b83b06df5b1d59a2e747d8cfccfcbe9e78cffb324cec5` |
| Description | Creates the order aggregate: status catalogue and allowed transitions (as data), the order with frozen amounts and address, its lines with product snapshots, the status history and the coupon usages. Adds the deferred foreign key from the inventory ledger. |
| Objects created | Tables `OrderStatuses`, `OrderStatusTransitions`, `Orders`, `OrderLines`, `OrderStatusHistory`, `CouponUsages`; six indexes; foreign key `FK_InventoryMovements_Orders` |
| Key rules | `Total = max(Subtotal - Discount, 0) + Shipping`; `TaxableBase + Vat = Total`; a paid order has a payment date; a line total equals quantity times price minus discount; returned quantity never exceeds sold quantity; one coupon per order |
| Depends on | V0001 to V0004 |
| Rollback | Additive. Compensating change: drop `FK_InventoryMovements_Orders`, then the tables in reverse order |
| Tests | `Test_Constraints` (totals, VAT, payment date, lines), `Test_Triggers` (transitions, frozen amounts) |
| Related decisions | ADR-0006, ADR-0008, ADR-0009, ADR-0014, ADR-0019 |

### V0006: Stock reservations

| Field | Value |
|---|---|
| File | `db/migrations/V0006__create_reservation_tables.sql` |
| SHA-256 | `fa2fe5de2276b90be1a0613014c88a01502dd2397f9a1493ee8db3e87065d0d4` |
| Description | Creates the expiring stock reservation that holds units for a cart and, once checkout is confirmed, for an order. |
| Objects created | Tables `Reservations`, `ReservationLines`; indexes `IX_Reservations_Expiry`, `IX_Reservations_Order` |
| Key rules | Status is one of Active, Consumed, Released, Expired; quantity positive; one line per reservation and variant |
| Depends on | V0002, V0004, V0005 |
| Rollback | Additive. Compensating change: drop the two tables |
| Tests | `Test_Schema` (existence, types) |
| Related decisions | ADR-0007 |

### V0007: Payments, returns and financial ledger

| Field | Value |
|---|---|
| File | `db/migrations/V0007__create_payment_tables.sql` |
| SHA-256 | `fc083398d1dd6d0c8da6861aec49daa88b1adba8662dbf23e0ca281eef95d9e2` |
| Description | Creates the money model: payment methods, statuses and transitions, bank accounts, payments, their history, deposit details and proofs, received webhooks, returns, refunds and the append-only financial ledger. |
| Objects created | 13 tables (`PaymentMethods`, `PaymentStatuses`, `PaymentStatusTransitions`, `BankAccounts`, `Payments`, `PaymentStatusHistory`, `PaymentDeposits`, `PaymentProofs`, `ReceivedWebhooks`, `Returns`, `ReturnLines`, `Refunds`, `FinancialMovements`) and 12 indexes |
| Key rules | One open attempt and one approved payment per order, enforced by filtered unique indexes (double charge is impossible in data); amounts positive and in GTQ; an external reference only for card payments; accepted proof types and a 5 MiB limit; ledger sign rule (charge positive, refund and fee negative); one charge per payment; webhook payload must be valid JSON and unique per provider message |
| Depends on | V0001, V0005 |
| Risk note | High because a defect here can double charge or hide a refund. Mitigated by the constraint tests listed below |
| Rollback | Additive. Compensating change: drop the tables in reverse order. After the first real payment a rollback is never a drop: money data is corrected only by compensating ledger movements |
| Tests | `Test_Constraints` (open and approved payment, amount, external reference, proof type, ledger sign, one charge), `Test_Triggers` |
| Related decisions | ADR-0004, ADR-0005, ADR-0015, ADR-0018, ADR-0021 |

### V0008: Idempotency, audit, configuration and DDL history

| Field | Value |
|---|---|
| File | `db/migrations/V0008__create_platform_tables.sql` |
| SHA-256 | `60a26c1ae8083c810b4bf174fb0d14c1e892a921ecc3087a0c833018d7f6022d` |
| Description | Creates the cross-cutting tables: stored responses for idempotent requests, the audit log, runtime configuration and the history of schema changes captured by a database trigger. |
| Objects created | Tables `IdempotentRequests`, `AuditLog`, `Configuration`, `DdlHistory`; indexes `IX_IdempotentRequests_Expiry`, `IX_AuditLog_Module_CreatedAt`, `IX_DdlHistory_Object` |
| Key rules | Unique key per scope, method, route and idempotency key; audit action limited to Create, Update, Deactivate, StatusChange and values must be JSON |
| Depends on | None structural |
| Note | `SchemaVersion` and `ObjectVersions` are not created here: the runner creates them before V0001 so that it can record V0001 itself. The design lists them in this migration; the difference is recorded in [versioning](versioning.md) |
| Rollback | Additive. Compensating change: drop the tables. The audit log is never dropped once it holds data |
| Tests | `Test_Constraints` (idempotency key, audit JSON and action), `Test_Schema` |
| Related decisions | ADR-0003, ADR-0004, ADR-0012 |

### V0009: Triggers and permissions

| Field | Value |
|---|---|
| File | `db/migrations/V0009__create_triggers_and_permissions.sql` |
| SHA-256 | `a803655fdcf0533d876ec780741c36f06418a14bf48854bd9e7892e85cbec04a` |
| Description | Adds the second line of defence behind the stored procedures: append-only tables, valid state transitions, frozen amounts, capture of schema changes, and the permissions of the application login. |
| Objects created | 11 triggers: `TR_AuditLog_Immutable`, `TR_FinancialMovements_Immutable`, `TR_InventoryMovements_Immutable`, `TR_OrderStatusHistory_Immutable`, `TR_PaymentStatusHistory_Immutable`, `TR_Orders_ValidateTransition`, `TR_Payments_ValidateTransition`, `TR_Orders_AmountsImmutable`, `TR_OrderLines_PricesImmutable`, `TR_Payments_AmountImmutable` and the database trigger `TR_Database_CaptureDdl`; grants for `shopcart_app` when that user exists |
| Key rules | Updates and deletes on the audit log and ledgers raise error 50422; a status change must exist in the transitions table; order, line and payment amounts cannot be updated (only `ReturnedQuantity` can); DDL on procedures, views and functions in `dbo` is recorded |
| Depends on | V0001 to V0008 |
| Risk note | High because a wrong trigger blocks legitimate writes. Mitigated by tests for each trigger in both directions (rejected and accepted) |
| Deployment note | The grants only apply when `shopcart_app` exists; the container initialisation creates it. It does not exist in CI, where there is nothing to grant |
| Rollback | Compensating change: a new migration drops or alters a trigger. Dropping an immutability trigger is a security decision and needs its own ADR or decision-log line |
| Tests | `Test_Triggers` (all triggers), `Test_Schema` (DDL capture) |
| Related decisions | ADR-0002, ADR-0006, ADR-0021 |

### V0010: Foreign key support indexes

| Field | Value |
|---|---|
| File | `db/migrations/V0010__add_foreign_key_indexes.sql` |
| SHA-256 | `06f597c2f15578c9ad27d6d0a59c87bd77d3d68a208164e7ada69a1a828f35d2` |
| Description | Adds the indexes that back real queries on foreign key columns. A catalogue audit of V0001 to V0009 found 41 foreign keys with no index starting with their column; only seven back a query the system will run, and the rest point to tiny reference tables where an index would never be used. |
| Objects created | Indexes `IX_Payments_Order`, `IX_ProductImages_Product`, `IX_OrderLines_Variant`, `IX_ReservationLines_Variant`, `IX_Reservations_Cart`, `IX_InventoryMovements_Order` (filtered), `IX_FinancialMovements_Payment` (filtered) |
| Key rules | None: no constraint or data changes |
| Depends on | V0002, V0003, V0005, V0006, V0007 |
| Data migration | None |
| Online impact | Index builds on empty tables; on a populated database use `ONLINE = ON` where the edition allows it |
| Compatibility | Fully compatible: indexes do not change behaviour |
| Rollback | Additive. Compensating change: `DROP INDEX` of any of the seven |
| Tests | `Test_Schema` (the seven indexes exist) |
| Author, date | Eder Yafeth Garcia Quiroa, 30 October 2026 |
| Pull request | [#20](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/20), squash-merged to `main` on 30 October 2026 |
| Reviewer | Repository owner. The ruleset requires no approving review while the project has a single maintainer; the approval is the merge with all required checks green |
| Environments | Local Verified (applied, `db:verify` clean, 66 tests passed); CI Verified (`sql-tests` job of pull request #20, green at merge); Production Not deployed |

### V0011: One active reservation per cart

| Field | Value |
|---|---|
| File | `db/migrations/V0011__add_one_active_reservation_per_cart.sql` |
| SHA-256 | `085283cb69fc0ca0342247b1d6ab1ec28bd7ce6fdba5e00f5a4b019be6c16c01` |
| Description | Adds the rule "a cart never holds stock twice" to the data. `SP_Inventory_ReserveStock` already serialises the requests of one cart with a lock; this index is the second line of defence if a future procedure forgets it. |
| Objects created | Filtered unique index `UX_Reservations_OneActivePerCart` on `Reservations (IDCart)` where `Status = 'Active' AND IDOrder IS NULL` |
| Key rules | A reservation linked to an order no longer counts: the cart is converted and the order keeps the stock |
| Depends on | V0006 |
| Data migration | None. On a populated database, a cart with two active reservations without an order would make the index fail: release the duplicates first |
| Online impact | Index build on a small table; use `ONLINE = ON` where the edition allows it |
| Compatibility | Fully compatible with `SP_Inventory_ReserveStock`, which releases the previous reservation before inserting |
| Rollback | Additive. Compensating change: `DROP INDEX UX_Reservations_OneActivePerCart` |
| Tests | `Test_Inventory` (the data refuse a second active reservation) and `npm run sql:concurrency` (20 simultaneous requests leave one) |
| Author, date | Eder Yafeth Garcia Quiroa, 30 October 2026 |
| Pull request | [#28](https://github.com/RedeArmy/bakery-shopcart-ecommerce/pull/28), squash-merged to `main` on 30 October 2026 |
| Reviewer | Repository owner. The ruleset requires no approving review while the project has a single maintainer; the approval is the merge with all required checks green |
| Environments | Local Verified (applied, `db:verify` clean, 101 tests passed, concurrency checks passed five times); CI Verified (`sql-tests` job of pull request #28: 213 tests passed and the concurrency checks held); Production Not deployed |

### V0012: Operation and retention indexes, category foreign key

| Field | Value |
|---|---|
| File | `db/migrations/V0012__add_retention_indexes_and_category_foreign_key.sql` |
| SHA-256 | `da63209a0fc57a29429cafd3f7327a90c45c26e706ea472b5d50e3ff0ec9148d` |
| Description | Seven indexes that back real queries and purges, the replacement of `IX_RefreshTokens_Family`, and the foreign key `OrderLines.IDCategory`. A review with 50,000 orders, 20,000 carts, 200,000 refresh tokens and 200,000 audit rows found queries that read whole tables for lack of an index. |
| Objects created | `IX_AuditLog_Entity (Module, EntityKey)`; filtered `IX_Reservations_ActiveExpiry (ExpiresAt)` where `Status = 'Active' AND IDOrder IS NULL`; `IX_Carts_LastActivity (LastActivityAt) INCLUDE (Status, IDUser)`; `IX_RefreshTokens_Family_Expiry (IDFamily, ExpiresAt)`; `IX_Users_CreatedAt (CreatedAt DESC, IDUser DESC)`; `IX_ReceivedWebhooks_ReceivedAt`; `IX_DdlHistory_CreatedAt`; constraint `FK_OrderLines_Categories` |
| Objects dropped | `IX_RefreshTokens_Family`: the new index starts with the same column, so no lookup by family is lost |
| Key rules | An order line can no longer carry a category that does not exist. Categories are deactivated, never deleted, so the key never gets in the way |
| Depends on | V0001, V0002, V0004, V0005, V0006, V0007, V0008 |
| Data migration | None. `WITH CHECK` validates the existing order lines: a line with an unknown category would make the migration fail, and none can exist because the category comes from the product at the moment of the sale |
| Online impact | Index builds on populated tables. On an edition that allows it use `ONLINE = ON`; the largest table (`AuditLog`) builds a narrow two-column index |
| Compatibility | Fully compatible with the previous application version: nothing was renamed and no column changed |
| Rollback | Additive. Compensating changes: `DROP INDEX` for each new index, `CREATE INDEX IX_RefreshTokens_Family ON dbo.RefreshTokens (IDFamily)` and `ALTER TABLE dbo.OrderLines DROP CONSTRAINT FK_OrderLines_Categories` |
| Tests | `Test_Retention` (the purge procedure that the token, webhook, DDL and cart indexes serve), `Test_Readers` and `Test_Dashboard` (the lists and reports that the audit, cart and user indexes serve) and the benchmark in `db/tests/performance` |
| Author, date | Eder Yafeth Garcia Quiroa, 30 October 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |
| Environments | Local Verified (applied on an empty database and on one with 50,000 orders; `db:verify` clean; 533 tSQLt tests and the concurrency checks passed); CI Pending; Production Not deployed |

### V0013: Guest accounts

| Field | Value |
|---|---|
| File | `db/migrations/V0013__add_guest_accounts.sql` |
| SHA-256 | `e1de8a98fad204cb3dab8257e140add6d223b6a1e220a95d9ef1c6e78b7658a9` |
| Description | Lets a shopper buy without registering. A guest is a row of `Users` flagged `IsGuest`, with an invented email, no password and its own session, so the cart, reservation, order, payment and address keep hanging from an `IDUser` and every ownership rule (a customer only sees what is theirs) holds for guests as it does for customers |
| Objects created | Columns `Users.IsGuest` (default 0) and `Users.GuestRecoveryHash` (SHA-256 of the code a guest uses to recover an order); check `CK_Users_GuestIsCustomer`; unique filtered index `UX_Users_Email_Accounts (Email) WHERE IsGuest = 0`; filtered index `IX_Users_Email_Guests (Email) WHERE IsGuest = 1` |
| Objects dropped | `UQ_Users_Email`: the email stays unique among real accounts through the filtered index, but several guests may buy with the same email |
| Key rules | A guest can only be a customer. An email of a registered account cannot be taken by a guest (`EMAIL_BELONGS_TO_ACCOUNT`). Someone can register with the email they used as a guest. Guests never log in by email and never appear in the user list. Personalisation, made-to-order products (`LeadTimeDays > 0`) and coupons need a real account |
| Depends on | V0001, V0002, V0004 |
| Data migration | None: every existing user keeps `IsGuest = 0` |
| Online impact | Metadata change for the columns; the new indexes are built on `Users`, a small table |
| Compatibility | Existing calls keep working. `SP_Users_GetById` returns one more column (`IsGuest`) at the end |
| Rollback | Compensating migration: delete the guest rows once their orders are handled, drop the two indexes and the check, recreate `UQ_Users_Email` and drop the columns |
| Tests | `Test_Guests` and `Test_GuestOrders` (new), plus `Test_Constraints` and `Test_Auth` adjusted to the new index and column |
| Author, date | Eder Yafeth Garcia Quiroa, 6 November 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |
| Environments | Local Pending; CI Pending; Production Not deployed |

### V0014: Normalised email key

| Field | Value |
|---|---|
| File | `db/migrations/V0014__add_normalised_email_key.sql` |
| SHA-256 | `0dcfbf699c5addc7830b771a6cfd2e4ab95d8da9d0caf47ec88396f392cfa943` |
| Description | A persisted computed column `Users.EmailKey` that gives the same value to the emails of one person: lower case, without the `+tag` of the local part and, for gmail.com and googlemail.com, without the dots and with the domain gmail.com. The coupon limit per customer counts the usages of every account with the same key, so opening another account with `ana+2@...` or `a.na@gmail.com` does not restart a limit of one use per customer. |
| Objects created | Computed persisted column `Users.EmailKey` (deterministic functions only); index `IX_Users_EmailKey (EmailKey)` |
| Key rules | The email stays unique among real accounts: a person may register their aliases, but a coupon counts them as one. Dots count in every other domain (`a.b@x.com` and `ab@x.com` can be different people). A leading `+` is not a tag. Guest placeholder emails are unique, so they never share a key |
| Depends on | V0001, V0013 |
| Data migration | None: the column is computed from the existing emails |
| Online impact | A persisted computed column on `Users` is materialised once and the index is built on a small table |
| Compatibility | Existing calls keep working. `FU_Coupons_Status` and `SP_Orders_CreateOrder` use the key |
| Rollback | Compensating migration: drop the index and the column; the coupon limit would return to counting by account |
| Tests | `Test_EmailKey` (new: the normalisation rules and the coupon limit across aliases, also through the order flow) and the concurrency scenario "10 accounts of the same person compete for a coupon of one use per customer" |
| Author, date | Eder Yafeth Garcia Quiroa, 6 November 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |
| Environments | Local Verified (applied, 577 tSQLt tests and the concurrency checks passed); CI Pending; Production Not deployed |

### V0015: Branches and pickup

| Field | Value |
|---|---|
| File | `db/migrations/V0015__add_branches_and_pickup.sql` |
| SHA-256 | `0dfc4cfb2fbbf751fcd394aac6859ecc4848422c206dbe8a79aa9ebaf4e612e1` |
| Description | The table `Branches` (name, address, phone, opening hours, active flag) and the fields of an order that is picked up in a branch instead of delivered: `Orders.FulfilmentType` (`Delivery` or `Pickup`), `IDBranch` and a frozen copy of the branch name and address. The five delivery address columns of `Orders` become nullable, because a pickup has no address. |
| Objects created | Table `Branches`; unique index `UX_Branches_Name_Active (Name) WHERE IsActive = 1`; columns `Orders.FulfilmentType`, `IDBranch`, `PickupBranchName`, `PickupBranchAddress`; constraint `CK_Orders_Fulfilment`; index `IX_Orders_Branch` |
| Key rules | An order is either a delivery with its complete address and no branch, or a pickup with its branch and no address, never a mix (`CK_Orders_Fulfilment`). A branch is never deleted: "removing" it deactivates it, and a branch with orders still waiting (pending payment, paid, in preparation or dispatched) cannot be deactivated. A deactivated branch frees its name |
| Depends on | V0005 |
| Data migration | None: every existing order keeps its address and takes the default `FulfilmentType = 'Delivery'` |
| Online impact | Relaxing five columns to NULL and adding a constrained column with a default on `Orders` rewrites little data on the current volume; the new constraint is checked against the existing rows |
| Compatibility | Existing calls keep working: `SP_Orders_CreateOrder` defaults to a delivery and still accepts an address and a date |
| Rollback | Compensating migration: only possible while no pickup order exists (restore the NOT NULL columns, drop the constraint, the columns and `Branches`) |
| Tests | `Test_Branches` and `Test_PickupOrders` (the maintenance rules, the estimated date, the pickup order and its frozen copy, the constraint) and an HTTP flow |
| Author, date | Eder Yafeth Garcia Quiroa, 7 November 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0016: Delivery notes

| Field | Value |
|---|---|
| File | `db/migrations/V0016__add_delivery_notes.sql` |
| SHA-256 | `983adc35c64a324573d48cbaa925eb36187d672320d8eea3e092d8c66b4439b0` |
| Description | The optional column `Orders.DeliveryNotes` (up to 300 characters): the customer's instructions for whoever delivers the order. |
| Objects created | Column `Orders.DeliveryNotes NVARCHAR(300) NULL` |
| Key rules | The notes are trimmed and an empty text is stored as NULL. They apply to a delivery only: a pickup order refuses them (50400) |
| Depends on | V0015 |
| Data migration | None: every existing order has no notes |
| Online impact | Adding a nullable column is a metadata change |
| Compatibility | `SP_Orders_CreateOrder` takes a new optional parameter and `SP_Orders_GetDetail` returns one more column; existing calls keep working |
| Rollback | Compensating migration: drop the column (the notes are lost) |
| Tests | `Test_PickupOrders` (the trimmed notes of a delivery and the refusal on a pickup) |
| Author, date | Eder Yafeth Garcia Quiroa, 7 November 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0017: Payment methods maintenance

| Field | Value |
|---|---|
| File | `db/migrations/V0017__payment_methods_maintenance.sql` |
| SHA-256 | `4f5f7ff3dd1d3d903e6bec1fc290f25e61b039c14866f2ef2b7301b0674de5b4` |
| Description | The payment methods become data an administrator maintains: each one has a kind (`Card`, `Deposit` or `Cash`), the title and description the customer reads, an active flag and whether it is offered for a delivery, a pickup or both. The bank account of a deposit becomes optional: the accounts are shown as information and the deposit does not record which one was used. |
| Objects created | Columns `PaymentMethods.Kind`, `Title`, `Description`, `AppliesToDelivery`, `AppliesToPickup`, `IsActive`, `UpdatedAt`; constraints `CK_PaymentMethods_Kind`, `CK_PaymentMethods_Applies`, `CK_PaymentMethods_CashPickupOnly`; `PaymentDeposits.IDBankAccount` allows NULL |
| Key rules | Cash is collected in the branch, so it is offered for pickups only (`CK_PaymentMethods_CashPickupOnly`). A method is never deleted: "removing" it deactivates it, and the payments already made keep following their course. The reference of a current deposit stays unique because in a unique index the NULL accounts count as equal |
| Depends on | V0007 |
| Data migration | None in the migration: the seed `S0007` sets the kind and the texts of the two existing methods and adds the cash method |
| Online impact | Adding columns with defaults and relaxing a column to NULL on small tables |
| Compatibility | `SP_Orders_CreateOrder` reads the kind, the active flag and the places from `PaymentMethods` and no longer requires a bank account; the deposit procedures recognise a deposit by its kind and not by the identifier 2. Existing calls keep working |
| Rollback | Compensating migration: only possible while no deposit without an account and no cash payment exists |
| Tests | `Test_PaymentMethods` (maintenance, cash for pickups only, the cash order and its confirmation, a deposit with no account) and an HTTP flow |
| Author, date | Eder Yafeth Garcia Quiroa, 7 November 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |
| Environments | Local Verified (applied, tSQLt and the HTTP flows passed); CI Pending; Production Not deployed |

### V0018: Remove the guest recovery

| Field | Value |
|---|---|
| File | `db/migrations/V0018__remove_guest_recovery.sql` |
| SHA-256 | `5535d8b5ca1f87bc480c70d1b29198d5c9e489b34cc66d87f6dfdc0fa6014ea3` |
| Description | Retires the recovery of a guest's orders with an email and a code. The checkout no longer issues the code and anyone, with or without an account, follows an order with its number and email (`SP_Orders_Track`), so nobody is left to use it. |
| Objects removed | Procedures `SP_Users_SetRecoveryCode` and `SP_Users_FindGuestsByEmail`; column `Users.GuestRecoveryHash` |
| Key rules | Orders, guest accounts and their emails do not change. The dropped hashes were of codes nobody can present any more |
| Depends on | V0013 |
| Data migration | None: the column only held hashes of recovery codes |
| Online impact | Dropping a nullable column of `Users` and two procedures; no application code reads them after this change |
| Compatibility | `POST /auth/guest/recovery-code` and `POST /auth/guest/recover` are removed from the contract in the same pull request, which is the only caller |
| Rollback | Compensating migration that adds the column and the procedures again; the dropped hashes cannot be recovered, and the codes they came from were shown once and never stored |
| Tests | `Test_Guests` checks that the procedures and the column no longer exist; the HTTP flow of the guest no longer issues a code |
| Author, date | Eder Yafeth Garcia Quiroa, 8 November 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0019: Packagings share one stock in units

| Field | Value |
|---|---|
| File | `db/migrations/V0019__add_packaging_units.sql` |
| SHA-256 | `224d48bfbee08acf5c83ac34fcfcb073a1dc957696dbf20b0aa200f0a45e3272` |
| Description | The variants of a product can draw from one stock measured in units. `UnitsPerPack` is how many units a pack holds and `IDStockVariant` is the variant that holds the stock this one draws from (NULL: it holds its own). `IDStockHolder` is the persisted, indexed `COALESCE(IDStockVariant, IDVariant)` that every stock procedure joins ([ADR-0031](../adr/0031-packagings-share-one-stock-measured-in-units.md)). |
| Objects changed | Table `Variants` (three columns, five constraints, two indexes); procedures `SP_Inventory_ReserveStock`, `SP_Inventory_ReleaseCartReservation`, `SP_Inventory_ReleaseExpiredReservations`, `SP_Inventory_RegisterEntry`, `SP_Inventory_AdjustStock`, `SP_Inventory_GetLedger`, `SP_Products_Get`, `SP_Products_Search`, `SP_Variants_Create`, `SP_Cart_Get`, `SP_Orders_CancelPending`, `SP_Orders_Cancel`, `SP_Returns_Register`, `SP_Payments_ConfirmPayment`; function `FU_Cart_AvailableStock`; views `VW_Inventory_Availability` and `VW_Inventory_Reconciliation` |
| Key rules | Quantities of carts, reservations and orders are packs; the stock, the ledger and the reservations of a holder are units. A variant that draws from another holds no stock or reservation of its own. Packs are the free units divided by `UnitsPerPack`, rounded down. Locks are taken on the holder rows in ascending order |
| Depends on | V0002, V0003, V0011 |
| Data migration | None: every existing variant gets `UnitsPerPack = 1` and no `IDStockVariant`, so it behaves exactly as before |
| Online impact | Adding a column with a default to `Variants` is a metadata change on SQL Server 2022; the computed column is persisted, so it is written once per row. The table is small and the index builds in a moment |
| Compatibility | Additive for the contract: new fields in the variant and two optional fields in the creation request. `available` of a variant that shares stock is now packs, which for a variant of one unit is the same number as before |
| Rollback | Compensating migration that drops the constraints, the indexes and the columns after moving every shared stock back to its own variants; not written, because rolling back after a packaging was sold needs a business decision on the units |
| Tests | `Test_Packaging` (24 tests: pool sharing, 54 and 50 units, mixed packs in a cart, released and expired reservations, a paid order, a cancellation, a return, the reconciliation view); the rest of the suite passes unchanged; the real-concurrency suite and an HTTP flow |
| Author, date | Eder Yafeth Garcia Quiroa, 9 November 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0020: Read role for the .NET backend

| Field | Value |
|---|---|
| File | `db/migrations/V0020__add_read_role_for_the_dotnet_backend.sql` |
| SHA-256 | `d946658f4fc8e977cc6b5d86c4506d044a20c35b1821e40b6b9c38c41877716f` |
| Description | The .NET backend reads tables with EF Core instead of running procedures ([ADR-0032](../adr/0032-move-the-backend-to-dotnet-and-out-of-the-database.md)), and [ADR-0002](../adr/0002-critical-rules-in-stored-procedures-and-checks.md) kept the application account away from every table. The migration creates the role `shopcart_reader` and grants it `SELECT` on the tables the migrated contexts read. The runner adds the application account to the role on every start (`provisionAppLogin`) and removes the schema-wide `DENY SELECT` of V0009, because a `DENY` at schema level beats any `GRANT` on a table or through a role (checked on SQL Server 2022). |
| Objects created, altered or dropped | Role `shopcart_reader`; `SELECT` on `dbo.Branches` and `dbo.Orders` granted to it |
| Key rules | A role exists in any database, so the migration needs no guard when the application account is missing (CI). The `DENY` of `INSERT`, `UPDATE` and `DELETE` on the schema stays: writes keep going through procedures until their module migrates. A table the role was not granted is still unreadable. Each module migration adds its own minimal `GRANT` in a later migration |
| Depends on | V0015 (`Branches`) |
| Data migration | None |
| Online impact | Metadata only, no locks on user tables |
| Compatibility | The Express backend is not affected: it executes procedures, and ownership chaining gives it the tables inside them |
| Rollback | `DROP ROLE shopcart_reader` after removing its members, plus restoring the `DENY SELECT` in the runner; not scripted, because it would break the routes already served by .NET |
| Tests | `ListBranchesTests` in `dotnet/tests/ShopCart.Host.Tests`: the application account reads `Branches` and `Orders`, cannot read `Users` and cannot delete a branch, seen failing with the grants removed. The end-to-end suite checks it on the real stack, where the runner provisions the account |
| Author, date | Eder Yafeth Garcia Quiroa, 15 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0021: Catalogue read for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0021__grant_catalogue_read_to_the_dotnet_role.sql` |
| SHA-256 | `9bfe33a1bcacf5893107d9875a64b13b4f6d241cf4fb67a380c54dbda8ae31e8` |
| Description | The public catalogue (categories, product detail and search) is served by the .NET backend, which reads with EF Core. The migration grants `SELECT` to the role `shopcart_reader` created by V0020 on the six tables that read touches. |
| Objects created, altered or dropped | Permissions of the role `shopcart_reader` only: `SELECT` on `Categories`, `Products`, `ProductImages`, `Variants`, `Attributes` and `VariantAttributes` |
| Key rules | Read only. The writes of the catalogue keep going through procedures until their module migrates, and the schema `DENY` of `INSERT`, `UPDATE` and `DELETE` stays |
| Depends on | V0020, V0002, V0019 |
| Data migration | None |
| Online impact | Metadata only, no locks on user tables |
| Compatibility | The Express backend is not affected: it executes procedures |
| Rollback | `REVOKE SELECT` on the six tables from the role; not scripted, because it would break the routes already served by .NET |
| Tests | `CatalogueTests` in `dotnet/tests/ShopCart.Host.Tests` read the catalogue as the application account; the end-to-end suite checks it on the real stack |
| Author, date | Eder Yafeth Garcia Quiroa, 15 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0022: Users and audit log read for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0022__grant_users_and_audit_read_to_the_dotnet_role.sql` |
| SHA-256 | `6986264f7486dda1e5e3efe3b5fc4a7456294feb54512936733f037155a61e74` |
| Description | The account list and the audit log of the administrator are served by the .NET backend, which reads with EF Core. The migration grants `SELECT` to the role `shopcart_reader` created by V0020 on `AuditLog` and `Roles`, and on `Users` only by column. |
| Objects created, altered or dropped | Permissions of the role `shopcart_reader` only: `SELECT` on `AuditLog` and `Roles`, and `SELECT` on the columns `IDUser`, `IDRole`, `Email`, `FullName`, `Phone`, `IsActive`, `LockedUntil`, `CreatedAt` and `IsGuest` of `Users` |
| Key rules | Read only, and by column on `Users`: `PasswordHash`, `FailedAttempts` and `EmailKey` stay unreadable for the application account, so that no mistake in the .NET code can read a password hash. The writes keep going through procedures and the schema `DENY` of `INSERT`, `UPDATE` and `DELETE` stays |
| Depends on | V0020, V0001, V0008 |
| Data migration | None |
| Online impact | Metadata only, no locks on user tables |
| Compatibility | The Express backend is not affected: it executes procedures |
| Rollback | `REVOKE SELECT` on the three tables from the role; not scripted, because it would break the routes already served by .NET |
| Tests | `UsersReadPermissionTests` in `dotnet/tests/ShopCart.Host.Tests` read the three tables as the application account and check that `PasswordHash` cannot be read, seen failing with the grants removed; the end-to-end suite checks it on the real stack |
| Author, date | Eder Yafeth Garcia Quiroa, 16 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0023: Dashboard read for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0023__grant_dashboard_read_to_the_dotnet_role.sql` |
| SHA-256 | `163960853906c19e7b2d3859baf24b8797e993596cf772490b45574e1fcc7cf3` |
| Description | The reports of the administrator dashboard (summary, sales by period, by category, top products and abandoned carts) are calculated by the .NET backend with EF Core. The migration grants `SELECT` to the role `shopcart_reader` created by V0020 on what those reports read and the role did not have yet. |
| Objects created, altered or dropped | Permissions of the role `shopcart_reader` only, all by column: `OrderLines` (`IDOrderLine`, `IDOrder`, `IDVariant`, `IDCategory`, `Quantity`, `ReturnedQuantity`, `LineTotal`), `Returns` (`IDReturn`, `IDOrder`, `RefundAmount`), `ReturnLines` (`IDReturn`, `IDOrderLine`, `RefundAmount`), `Carts` (`IDCart`, `IDUser`, `Status`, `LastActivityAt`), `CartItems` (`IDCart`, `IDVariant`, `Quantity`), `Payments` (`IDPayment`, `IDPaymentMethod`, `IDPaymentStatus`), `PaymentMethods` (`IDPaymentMethod`, `Kind`) and `Configuration` (`SettingKey`, `SettingValue`) |
| Key rules | Read only and by column: the free text of a customer (the inscription of a line and of a cart), the token of a guest cart, the reference, the payment address and the idempotency key of a payment stay unreadable for the application account. The writes keep going through procedures and the schema `DENY` of `INSERT`, `UPDATE` and `DELETE` stays |
| Depends on | V0020, V0021, V0022, V0001 to V0017 |
| Data migration | None |
| Online impact | Metadata only, no locks on user tables |
| Compatibility | The Express backend is not affected: it executes procedures |
| Rollback | `REVOKE SELECT` on the eight tables from the role; not scripted, because it would break the routes already served by .NET |
| Tests | `DashboardReadPermissionTests` in `dotnet/tests/ShopCart.Host.Tests` read the granted columns as the application account and check that the columns that are not granted cannot be read; the end-to-end suite checks it on the real stack |
| Author, date | Eder Yafeth Garcia Quiroa, 16 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0024: Retire the read procedures served by .NET

| Field | Value |
|---|---|
| File | `db/migrations/V0024__retire_the_read_procedures_served_by_dotnet.sql` |
| SHA-256 | `db8f79090df84dce9dae286d45411d66e47a37357d6d3bf870025b36509c493f` |
| Description | The category list, the product sheet and search, the branch list, the account list and the audit log are served by the .NET backend, and nginx no longer sends those GET requests to Express. The migration drops the six procedures that answered them. The dashboard procedures stay: the export is still served by Express. |
| Objects created, altered or dropped | Dropped: `SP_Audit_Query`, `SP_Users_List`, `SP_Categories_List`, `SP_Products_Get`, `SP_Products_Search` and `SP_Branches_List`. Their rows in `ObjectVersions` are marked as not current and their history is kept. The functions and views they used stay |
| Key rules | Nothing that writes changes: every write keeps going through its procedure. The Express routes and repository methods that called the six procedures were removed in the same pull request |
| Depends on | V0020, V0021, V0022, V0001 to V0017 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The .NET parity tests still compare the new reads with the old procedures: their last version lives in `dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures` and is created only in the test database |
| Rollback | Restore the six files in `db/objects/procedures` from the git history and apply them again; the migration is not scripted backwards |
| Tests | The tSQLt tests of the six procedures were removed with them; the behaviour they checked is covered by the .NET parity tests (guests left out of the list, a typed `%` is text, page size above 100 refused, reversed range refused) |
| Author, date | Eder Yafeth Garcia Quiroa, 16 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0025: Write role for the .NET backend

| Field | Value |
|---|---|
| File | `db/migrations/V0025__add_write_role_for_the_dotnet_backend.sql` |
| SHA-256 | `ef3fe036dd262111f3a71fc730f9644b5adc615a3a41363a2ff554f39cd10d81` |
| Description | The payment methods of the administrator are the first writes of the .NET backend. The migration creates the role `shopcart_writer` with what those writes need: read, insert and update `PaymentMethods`; insert into `AuditLog`; read, insert and update `IdempotentRequests` |
| Objects created, altered or dropped | Created: role `shopcart_writer` and its permissions. No table or data is touched |
| Key rules | Nothing can be deleted through the role, and `UPDATE` and `DELETE` on `AuditLog` are denied to it. On every start the runner adds the application account to the role and no longer keeps the schema-wide `DENY` of `INSERT`, `UPDATE` and `DELETE`, which would win over these grants; without a grant the account still cannot write a table |
| Depends on | V0008, V0009, V0017, V0020 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express keeps writing through its procedures. The four `SP_PaymentMethods_*` procedures stay: the checkout reads `SP_PaymentMethods_List` and the .NET parity tests compare with the other three |
| Rollback | `REVOKE` the permissions from the role; not scripted, because it would break the routes already served by .NET |
| Tests | `PaymentMethodAdministrationTests` in `dotnet/tests/ShopCart.Host.Tests` run, as the application account, what the role allows and what it does not |
| Author, date | Eder Yafeth Garcia Quiroa, 16 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0026: Category writes for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0026__grant_category_writes_to_the_dotnet_role.sql` |
| SHA-256 | `87fea579c7ea7d7dd0d6f0f3dbbabfcbf79dbcef388c53735c4a57d0921bd094` |
| Description | Creating, editing and deactivating a category move to the .NET backend. The role `shopcart_writer` may now insert and update `Categories`; reading it was granted by V0021 |
| Objects created, altered or dropped | Two permissions for `shopcart_writer`. No table or data is touched |
| Key rules | No delete: a category is deactivated |
| Depends on | V0021, V0025 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The dashboard cache still notices a renamed category, because its version mark is computed from the data. The three `SP_Categories_*` write procedures stay as the reference of the .NET parity tests until a later change |
| Rollback | `REVOKE INSERT, UPDATE` from the role; not scripted, because it would break the routes already served by .NET |
| Tests | `CategoryAdministrationTests` in `dotnet/tests/ShopCart.Host.Tests` run, as the application account, what is allowed and what is not |

### V0027: Product writes for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0027__grant_product_writes_to_the_dotnet_role.sql` |
| SHA-256 | `71ab8fd32dde142200bf4f3f21d061b23ad08bce33a58cd5e2ed924616f5fb5b` |
| Description | Creating, editing and deactivating a product move to the .NET backend. The role `shopcart_writer` may now insert and update `Products`, and update only `IsActive` of `Variants`, because retiring a product retires its variants |
| Objects created, altered or dropped | Three permissions for `shopcart_writer`. No table or data is touched |
| Key rules | No delete: a product is retired. The price and the stock of a variant stay out of reach |
| Depends on | V0021, V0025 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The variant writes stay in Express. The three `SP_Products_*` write procedures stay as the reference of the .NET parity tests; the demo catalogue of the runner still creates its products with `SP_Products_Create` |
| Rollback | `REVOKE` the three permissions from the role; not scripted, because it would break the routes already served by .NET |
| Tests | `ProductAdministrationTests` in `dotnet/tests/ShopCart.Host.Tests` run, as the application account, what is allowed and what is not |

### V0028: Variant writes for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0028__grant_variant_writes_to_the_dotnet_role.sql` |
| SHA-256 | `123937861c2518a1c9dc6e450c4441a2d089730bdcae1055c4f27b267d7a1812` |
| Description | Creating a variant, editing it and changing its price move to the .NET backend. The role `shopcart_writer` may now insert `Variants` and update their `SKU` and `Price`, insert `Attributes`, and insert and delete `VariantAttributes`, because an edit replaces the attributes |
| Objects created, altered or dropped | Permissions for `shopcart_writer`. No table or data is touched |
| Key rules | The stock cannot be updated: it moves only through the inventory ledger. SQL Server has no column-level insert, so a new row is bound by the check constraints |
| Depends on | V0021, V0027 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The `SP_Variants_*` procedures stay as the reference of the .NET parity tests; the demo catalogue of the runner still uses `SP_Variants_Create` |
| Rollback | `REVOKE` the permissions from the role; not scripted, because it would break the routes already served by .NET |
| Tests | `VariantAdministrationTests` in `dotnet/tests/ShopCart.Host.Tests` run, as the application account, what is allowed and what is not |
| Author, date | Eder Yafeth Garcia Quiroa, 17 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0029: Bank account, branch and address writes for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0029__grant_bank_account_branch_and_address_writes_to_the_dotnet_role.sql` |
| SHA-256 | `66c478cb84dcecc69497a362ad7f35ab01553ac0431f9bbab4c843014e20617e` |
| Description | The bank accounts of the administrator, the writes on the branches and the addresses of the customers move to the .NET backend. The role `shopcart_writer` may now insert and update `BankAccounts`, `Branches` and `Addresses`, and read `BankAccounts` and `Addresses` |
| Objects created, altered or dropped | Permissions for `shopcart_writer`. No table or data is touched |
| Key rules | Nobody can delete in the three tables. The currency of an account, the creation date of a branch and the owner of an address cannot be updated. SQL Server has no column-level insert, so a new row is bound by the constraints of its table |
| Depends on | V0025 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The `SP_BankAccounts_*`, `SP_Branches_*` and `SP_Addresses_*` procedures stay: the checkout of Express still lists the accounts, the .NET parity tests use them as the reference and the demo catalogue of the runner creates accounts and branches with them |
| Rollback | `REVOKE` the permissions from the role; not scripted, because it would break the routes already served by .NET |
| Tests | `BankAccountAdministrationTests`, `BranchAdministrationTests` and `AddressTests` in `dotnet/tests/ShopCart.Host.Tests` run, as the application account, what is allowed and what is not |
| Author, date | Eder Yafeth Garcia Quiroa, 17 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0030: Customer registration for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0030__grant_account_registration_to_the_dotnet_role.sql` |
| SHA-256 | `7ef8018f3a68ebc150dae042704463bea7a5d6defdf6ad50648ddf79200143fb` |
| Description | The registration of customer accounts moves to the .NET backend. The role `shopcart_writer` may now insert into `Users` |
| Objects created, altered or dropped | Permission for `shopcart_writer`. No table or data is touched |
| Key rules | The application still cannot read the password hash, update or delete an account. SQL Server cannot restrict an INSERT by column or value, so the role of a new account is fixed by the code (always customer); `SP_Users_Register` used to guarantee it inside the database |
| Depends on | V0025 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | `SP_Users_Register` stays: the Express integration tests seed accounts with it. Sign-in stays in Express and verifies the hashes written by .NET |
| Rollback | `REVOKE` the permission from the role; not scripted, because it would break the registration served by .NET |
| Tests | `RegisterUserTests` in `dotnet/tests/ShopCart.Host.Tests` |
| Author, date | Eder Yafeth Garcia Quiroa, 17 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0031: Retire the write procedures replaced by .NET

| Field | Value |
|---|---|
| File | `db/migrations/V0031__retire_the_write_procedures_served_by_dotnet.sql` |
| SHA-256 | `bf47293afcbe6d085bee11349a97298592cfdb26478523d1da27675299654646` |
| Description | Drops the thirteen write procedures that nothing calls since the .NET backend took over those writes |
| Objects created, altered or dropped | Drops `SP_Users_Register`, `SP_Categories_Update/Deactivate`, `SP_Products_Update/Deactivate`, `SP_Variants_Update/ChangePrice`, `SP_Addresses_Save`, `SP_Branches_Update/Deactivate` and `SP_PaymentMethods_Create/Update/Deactivate`, and marks them as not current in `ObjectVersions` |
| Key rules | No table or data is touched. The creation procedures that the demo catalogue of the runner still calls stay |
| Depends on | V0030 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | A backend older than the .NET routes would fail on these writes. `SP_PaymentMethods_Create`, `SP_Variants_Update` and `SP_Variants_ChangePrice` move to the .NET tests as the reference of the parity tests |
| Rollback | Restore the files of `db/objects/procedures` from git history and apply them again |
| Tests | The .NET administration tests cover the behaviour; `npm run sql:coverage` counts the procedures that remain |
| Author, date | Eder Yafeth Garcia Quiroa, 17 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0032: Retire the creation procedures of the demo seed

| Field | Value |
|---|---|
| File | `db/migrations/V0032__retire_the_creation_procedures_of_the_demo_seed.sql` |
| SHA-256 | `ad005eda8b9de850c38ff2a2414f0ae6ab5da21c8dd6735284476c2bb73ed858` |
| Description | Drops the seven creation procedures that nothing calls since the demo seed inserts its rows itself |
| Objects created, altered or dropped | Drops `SP_Categories_Create`, `SP_Products_Create`, `SP_Variants_Create`, `SP_Variants_SetAttributes`, `SP_Branches_Create`, `SP_BankAccounts_Save` and `SP_Users_Provision`, and marks them as not current in `ObjectVersions` |
| Key rules | No table or data is touched |
| Depends on | V0031 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | A runner older than this change would fail to seed the demo data. All but `SP_Users_Provision` move to the .NET tests as the reference of the parity tests |
| Rollback | Restore the files of `db/objects/procedures` from git history and apply them again |
| Tests | The .NET administration tests and the runner tests cover the behaviour; `npm run sql:coverage` counts the procedures that remain |
| Author, date | Eder Yafeth Garcia Quiroa, 17 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0033: Registration only for customers

| Field | Value |
|---|---|
| File | `db/migrations/V0033__restrict_account_registration_to_customers.sql` |
| SHA-256 | `217d77f77bccef8cb06ad5acd6c737b4311f867d901e04a91873f952aff7505f` |
| Description | The registration of the .NET backend inserts through a view that only accepts customers, so the database refuses an account with another role |
| Objects created, altered or dropped | Creates `VW_Customer_Registrations` (`WITH CHECK OPTION`, role 1, not a guest). Revokes `INSERT` on `dbo.Users` from `shopcart_writer` and grants `INSERT` and `SELECT (IDUser)` on the view |
| Key rules | Since V0030 the application login could insert an account with any role, because SQL Server does not limit an `INSERT` by value |
| Depends on | V0030 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The .NET registration maps to the view. The runner, the tests and the demo seed use the migration login and are not affected |
| Rollback | `GRANT INSERT ON dbo.Users TO shopcart_writer;` and drop the view |
| Tests | tSQLt `Test_Auth` (the view stores a customer and refuses another role) and .NET `RegisterUserTests` (the application account cannot create an administrator, by the table or by the view) |
| Author, date | Eder Yafeth Garcia Quiroa, 17 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0034: Account status changes for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0034__grant_account_status_changes_to_the_dotnet_role.sql` |
| SHA-256 | `43f974f19dd68adbb58756fb8fdbce32c5b9903e5aa7ffdce102c8f1bd41b85d` |
| Description | Activating or deactivating an account moves to the .NET backend. `shopcart_writer` can update only the status, the failed attempts and the lock of an account, and revoke its refresh tokens |
| Objects created, altered or dropped | Grants `UPDATE (IsActive, FailedAttempts, LockedUntil)` on `dbo.Users`, and `SELECT (IDUser, RevokedAt)` and `UPDATE (RevokedAt)` on `dbo.RefreshTokens` |
| Key rules | `UPDATE` is limited by column, so the role and the password hash of an account cannot be changed by the application login (unlike `INSERT`, see V0033) |
| Depends on | V0033 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | `SP_Users_SetStatus` stays until a later change retires it; Express no longer calls it |
| Rollback | Revoke the grants |
| Tests | .NET `UserStatusTests` (parity with the procedure, and what the application account can and cannot update) |
| Author, date | Eder Yafeth Garcia Quiroa, 17 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0035: Sign-in for the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0035__grant_sign_in_to_the_dotnet_role.sql` |
| SHA-256 | `455078d63827eed9fb918b3158a3f31df8026b5c7d966de3743fc8313197fb7a` |
| Description | Sign-in, renewal, sign-out and the own profile move to the .NET backend. `shopcart_writer` can read the password hash and the failed attempts of `dbo.Users`, and read, insert and mark as replaced the rows of `dbo.RefreshTokens` |
| Objects created, altered or dropped | Grants `SELECT (PasswordHash, FailedAttempts)` on `dbo.Users`, `SELECT` and `INSERT` on `dbo.RefreshTokens` and `UPDATE (IDReplacedBy)` on `dbo.RefreshTokens` |
| Key rules | The application login can now read the password hashes: verifying in code requires it. It still cannot change a hash or a role (`UPDATE` stays limited by column) nor delete tokens |
| Depends on | V0034 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The guest sessions stay in Express and share the table and the token format; the procedures `SP_Users_GetByEmail`, `SP_Users_RecordFailedAttempt`, `SP_Users_RecordSuccessfulLogin`, `SP_Tokens_Rotate` and `SP_Tokens_RevokeFamily` stay until a later change retires them |
| Rollback | Revoke the grants |
| Tests | .NET `SignInTests` and `SessionTokenTests` (parity with the procedures, lock schedule, reuse detection, and what the application account can and cannot do) |
| Author, date | Eder Yafeth Garcia Quiroa, 17 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0036: Guest accounts only through a view

| Field | Value |
|---|---|
| File | `db/migrations/V0036__restrict_guest_accounts_to_a_view.sql` |
| SHA-256 | `2c2bd68aa1d5d67430692162cc40c862dacb410347c2f1e2a9741ef76829e489` |
| Description | The guest accounts move to the .NET backend: creating the account of a shopper who buys without registering and saving the contact data. The application login reaches them only through a view, because SQL Server cannot restrict an `INSERT` or an `UPDATE` by value on a table |
| Objects created, altered or dropped | Creates `VW_Guest_Accounts` (`WITH CHECK OPTION`: role 1, `IsGuest = 1` and the password hash `!`, which no hash produces). Grants `INSERT`, `SELECT (IDUser)` and `UPDATE (Email, FullName, Phone)` on the view to `shopcart_writer` |
| Key rules | Through the view the application login can only create guests and only change the contact of guests: it cannot change the email of a customer or an administrator, nor make a guest able to sign in. The refusal of the email of a registered account is a single `UPDATE ... WHERE NOT EXISTS`, so there is no window between the check and the change |
| Depends on | V0035 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | `SP_Users_CreateGuest` and `SP_Users_SetGuestContact` stay as the parity oracle of the tests until a later change retires them |
| Rollback | Drop the trigger and the view |
| Tests | .NET `GuestAccountTests` (parity with the procedures, the refusal of registered emails, and what the application account can and cannot do through the view) |
| Author, date | Eder Yafeth Garcia Quiroa, 18 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0037: Retire the session and guest procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0037__retire_the_session_and_guest_procedures.sql` |
| SHA-256 | `c8497f041bf89ba48b313f5df8ea1415a43625cd057915fd99ef5abe51d35ecc` |
| Description | Drops the ten procedures that nothing calls since the sign-in, the token renewal, the sign-out, the account status change and the guest accounts are served by the .NET backend |
| Objects created, altered or dropped | Drops `SP_Users_GetByEmail`, `SP_Users_GetById`, `SP_Users_SetStatus`, `SP_Users_RecordFailedAttempt`, `SP_Users_RecordSuccessfulLogin`, `SP_Users_CreateGuest`, `SP_Users_SetGuestContact`, `SP_Tokens_Save`, `SP_Tokens_Rotate` and `SP_Tokens_RevokeFamily`, and marks them as not current in `ObjectVersions` |
| Key rules | No table or data is touched. The authentication no longer has any logic in the database: the lock schedule, the rotation and the reuse detection are code with parity tests |
| Depends on | V0036 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The Express backend no longer calls any of them. Six move to the .NET tests as the reference of the parity tests (`SP_Users_RecordFailedAttempt`, `SP_Users_SetStatus`, `SP_Users_CreateGuest`, `SP_Users_SetGuestContact`, `SP_Tokens_Rotate`, `SP_Tokens_RevokeFamily`) and four are deleted |
| Rollback | Restore the files of `db/objects/procedures` from git history and apply them again |
| Tests | The .NET sign-in, session, status and guest tests cover the behaviour; the tSQLt tests of the procedures are removed, the rest use the guest view; `npm run sql:coverage` counts the procedures that remain (64) |
| Author, date | Eder Yafeth Garcia Quiroa, 18 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0038: Retire the unused reads

| Field | Value |
|---|---|
| File | `db/migrations/V0038__retire_the_unused_reads.sql` |
| SHA-256 | `4de21051b7346bdac20af44bcf5573f13629f8fe53f459411c5abf0821e8d107` |
| Description | Drops the two reads that nothing calls: `SP_Addresses_List`, replaced by the .NET backend, and `SP_Coupons_Validate`, which no route uses (the cart applies a coupon with `SP_Cart_ApplyCoupon` and shows the discount itself) |
| Objects created, altered or dropped | Drops `SP_Addresses_List` and `SP_Coupons_Validate`, and marks them as not current in `ObjectVersions` |
| Key rules | No table or data is touched |
| Depends on | V0037 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | `SP_Addresses_List` moves to the .NET tests as the reference of the address parity test; `SP_Coupons_Validate` is deleted |
| Rollback | Restore the files of `db/objects/procedures` from git history and apply them again |
| Tests | The .NET address tests cover the list; the tSQLt tests of the two procedures are removed; `npm run sql:coverage` counts the procedures that remain (62) |
| Author, date | Eder Yafeth Garcia Quiroa, 18 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0039: Add the staff second factor

| Field | Value |
|---|---|
| File | `db/migrations/V0039__add_the_staff_second_factor.sql` |
| SHA-256 | `38cc5141cfd37443a94a8f1df0095d26d7fe04b7ed3ac1e3c7f093ebe9045d7d` |
| Description | Adds the tables of the second factor of the staff: `UserSecondFactors` (the secret encrypted by the application, when it was confirmed and the last accepted time step) and `RecoveryCodes` (keyed digests of the recovery codes and when each was used), and grants `shopcart_writer` what it needs |
| Objects created, altered or dropped | Creates `UserSecondFactors` and `RecoveryCodes`; grants `SELECT, INSERT` on both, `UPDATE` on four columns of the first and on `UsedAt` of the second |
| Key rules | One factor per account (primary key on `IDUser`); a recovery code digest is unique; no `DELETE` is granted, so only the person who runs the database can reset a factor |
| Depends on | V0001 (`Users`), V0025 (`shopcart_writer`) |
| Data migration | None: both tables start empty and no account changes |
| Online impact | Metadata only |
| Compatibility | Additive. Nothing that reads `Users` changes. Who must use the factor is decided by the .NET backend (ADR-0035) |
| Rollback | `REVOKE` the grants and drop the two tables |
| Tests | The .NET tests of the second factor run against the real tables (`SecondFactorTests`) |
| Author, date | Eder Yafeth Garcia Quiroa, 19 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0040: Grant stock movements to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0040__grant_stock_movements_to_the_dotnet_role.sql` |
| SHA-256 | `4acef0c3f4c74ae7fd38f996d8e282984662c9d79f3567517c5b4f3cd6479163` |
| Description | Lets the .NET backend keep the stock ledger of the panel |
| Objects created, altered or dropped | Grants `shopcart_reader` `SELECT` on `InventoryMovements` and `InventoryMovementTypes`, and `shopcart_writer` `INSERT` on `InventoryMovements` and `UPDATE` of `Variants.OnHandStock` |
| Key rules | The reserved units cannot be written by the application account, and the ledger can only grow |
| Depends on | V0025 (`shopcart_writer`) |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Additive |
| Rollback | `REVOKE` the grants |
| Tests | `InventoryTests` checks what the application account can and cannot do |
| Author, date | Eder Yafeth Garcia Quiroa, 20 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0041: Retire the inventory procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0041__retire_the_inventory_procedures.sql` |
| SHA-256 | `d1395c21602707931fcd00cfcded3c103a6c0f6f7fd1de1fa88c3f072f4f3e84` |
| Description | Drops the three procedures of the stock ledger, served by the .NET backend |
| Objects created, altered or dropped | Drops `SP_Inventory_RegisterEntry`, `SP_Inventory_AdjustStock` and `SP_Inventory_GetLedger`, and marks them as not current in `ObjectVersions` |
| Key rules | No table or data is touched. The reservations stay in their procedures and lock the same rows |
| Depends on | V0040 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The three move to the .NET tests as the reference of the parity tests |
| Rollback | Restore the files of `db/objects/procedures` from git history and apply them again |
| Tests | `InventoryTests`; the tSQLt tests of the three procedures are removed |
| Author, date | Eder Yafeth Garcia Quiroa, 20 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0042: Grant coupon administration to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0042__grant_coupon_administration_to_the_dotnet_role.sql` |
| SHA-256 | `8d25b9f486684a26ea33e95b5ccac66185f61f26d80fdd2ff10796868a2e3cf9` |
| Description | Lets the .NET backend list, create, edit, deactivate, reactivate and delete coupons |
| Objects created, altered or dropped | `shopcart_reader` reads `Coupons` and, by the one column it looks up, `CouponUsages` and `Carts`; `shopcart_writer` inserts, updates (never `Code` or `UsageCount`) and deletes `Coupons`, and clears `Carts.IDCoupon` |
| Key rules | The code identifies the coupon and the order creation moves the uses, so the login cannot update either. SQL Server has no column-level `INSERT`, so V0044 moves the creation to a view without the uses |
| Depends on | V0041 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express keeps running procedures, so it is not affected |
| Rollback | Revoke the grants |
| Tests | `CouponAdministrationTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 20 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0043: Retire the coupon administration procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0043__retire_the_coupon_administration_procedures.sql` |
| SHA-256 | `bb457395837317f83e8f2618ba7d3abf87ed270b941354e425c95ceb7223254a` |
| Description | Drops the six procedures of the coupon administration, served by the .NET backend |
| Objects created, altered or dropped | Drops `SP_Coupons_Create`, `SP_Coupons_Update`, `SP_Coupons_Deactivate`, `SP_Coupons_List`, `SP_Coupons_Reactivate` and `SP_Coupons_Delete`, and marks them as not current in `ObjectVersions` |
| Key rules | No table or data is touched. The pricing functions and the cart procedures stay |
| Depends on | V0042 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | The six move to the .NET tests as the reference of the parity tests |
| Rollback | Restore the files of `db/objects/procedures` from git history and apply them again |
| Tests | `CouponAdministrationTests`; the tSQLt tests of the six procedures are removed |
| Author, date | Eder Yafeth Garcia Quiroa, 20 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0044: Create coupons through a view

| Field | Value |
|---|---|
| File | `db/migrations/V0044__create_coupons_through_a_view.sql` |
| SHA-256 | `a00e562762557a0e7967ed42ac9e7c510c616f1d866d00e9434291cb1061a19a` |
| Description | Closes the one gap of V0042: the application login could create a coupon with any number of uses |
| Objects created, altered or dropped | Creates `VW_Coupon_Creations`, the columns of `Coupons` without `UsageCount`; grants `shopcart_writer` `INSERT` on it and `SELECT (IDCoupon)`; revokes `INSERT` on `Coupons` |
| Key rules | SQL Server has no column-level `INSERT`, so the restriction is a view that does not have the column: the insert cannot write the uses and the table gives them their default of zero. It is a constraint of the database, not logic in a procedure |
| Depends on | V0042 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express keeps running procedures, so it is not affected |
| Rollback | `GRANT INSERT ON dbo.Coupons TO shopcart_writer;` and `DROP VIEW dbo.VW_Coupon_Creations;` |
| Tests | `CouponAdministrationTests` checks that the account can create through the view and cannot insert into the table or write the uses |
| Author, date | Eder Yafeth Garcia Quiroa, 20 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0045: Grant cart reads and coupon changes to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0045__grant_cart_reads_and_coupon_changes_to_the_dotnet_role.sql` |
| SHA-256 | `46a65c5bef2f8afd85a0fb312820778d78ae3eb1e7e2c4552d15ca61593e6c54` |
| Description | Lets the .NET backend show the cart and apply or remove its coupon |
| Objects created, altered or dropped | `shopcart_reader` reads, by column, `Carts` (`GuestToken`, `IDCoupon`), `CartItems` (`IDCartItem`, `Inscription`), `CouponUsages` (`IDUser`, `IsVoided`); creates `VW_User_EmailKeys` (`IDUser`, `EmailKey`) and lets `shopcart_reader` read it, because granting `EmailKey` on `Users` would leave the whole table readable; `shopcart_writer` updates `Carts.LastActivityAt` (it already updated `IDCoupon`) |
| Key rules | The cart rows, the quantities and the stock are still written only by procedures: this migration gives no way to add a line, change a quantity or move stock. The login can set the coupon of a cart and touch its last activity, nothing else |
| Depends on | V0042 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express keeps running procedures, so it is not affected |
| Rollback | Revoke the same column grants |
| Tests | `CartTests` reads and changes the cart as the application login |
| Author, date | Eder Yafeth Garcia Quiroa, 20 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0046: Retire the cart coupon procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0046__retire_the_cart_coupon_procedures.sql` |
| SHA-256 | `afbff12c8665f98b63be4de48685f866d755a8912dac12f900ff30b4ba981a54` |
| Description | Drops `SP_Cart_ApplyCoupon` and `SP_Cart_RemoveCoupon`, replaced by the .NET backend |
| Objects created, altered or dropped | Drops the two procedures and marks them as no longer current in `ObjectVersions` |
| Key rules | Applying a coupon follows the same rules in C# (`ShopCart.Pricing`): a guest account cannot, the cart must exist and have lines, and the coupon must be valid for what is in it. The procedures stay as reference under `dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures` |
| Depends on | V0045 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express no longer calls them: its cart routes for the coupon were removed in the same change and nginx sends them to .NET |
| Rollback | Restore the two files from git history and apply them again |
| Tests | `CartTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 20 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### Reference seeds

Seeds are idempotent `MERGE` scripts applied after the migrations. They are registered because the code, the API and the tests assume exactly these values. The common fields are the same as above, except the pull request, which is the one that adds them (see the revision history), and the rollback, which is to correct the seed and let the runner apply the new version.

| ID | File | SHA-256 | Content | Re-run behaviour |
|---|---|---|---|---|
| S0001 | `S0001__seed_roles.sql` | `d5bd6005e962e2cce6652f2412bfa0acc44cc2204570f3bdd3cdd2f27b0d8914` | Roles Customer (1), Operator (2), Administrator (3) | Names are corrected if they differ |
| S0002 | `S0002__seed_order_statuses.sql` | `c3e638c14df8863a9e600097af4f56aa9c2afa29c979e51c316746b7d5c5048a` | Eight order states and the twelve allowed transitions | Transitions are made equal to the declared set (a removed transition is deleted) |
| S0003 | `S0003__seed_payment_reference_data.sql` | `de3d5b7c00c36e11c0dafe6cab47b93aafa44840679566143b889285cb962148` | Payment methods `CARD` and `BANK_DEPOSIT`, eight payment states and nine transitions | Same as S0002 |
| S0004 | `S0004__seed_inventory_movement_types.sql` | `c374071314d410942a1d22410f5985f8a722d6abe1bf9e656dd73a8ed197a7e4` | Entry (1), Exit (2), Adjustment (3), Return (4) | Names are corrected if they differ |
| S0005 | `S0005__seed_configuration.sql` | `ce601ebc5c4408123eb17a1821b75e9c2bb4bedeb1a26b23a419858a6fdf18b9` | Twelve business settings with their defaults (reservation minutes, deposit hours, shipping cost, VAT rate and others) | Inserts only missing keys and never overwrites a tuned value |
| S0006 | `S0006__seed_retention_configuration.sql` | `4381bd06a18054df61f5f34f6054289dcb4370800b67e36e4a055cdace7c39df` | Five retention settings: refresh token families 30 days, webhooks 90, guest carts 30, released or expired reservations 90 and DDL history 365 | Inserts only missing keys and never overwrites a value an administrator changed |
| S0007 | `S0007__seed_payment_methods.sql` | `ddfa86ed8c8dd9c2f659a3b8d535fdac7c8ceb20a798fb386c23df34be476440` | The kind and the texts of the card and the deposit, and the cash method for pickups | Only fills what is missing and never overwrites a text or a setting an administrator changed |
| S0008 | `S0008__seed_cash_limits.sql` | `39d4e8d44736f56841a98c75c5ce040e7711cafcf2b37bfc145a0e6065a26089` | Units and days ahead that a cash order is limited to | Inserts only missing keys and never overwrites a tuned value |
| S0009 | `S0009__seed_production_calendar.sql` | `e54fd2f9f3f342180e9d3996843d4ebcecac1797735a7e61f39b2b11209ab336` | Closed weekdays and orders per day, both empty | Inserts only missing keys and never overwrites a tuned value |

Tests: `Test_Seeds` compares every table with the expected rows and checks that Cancelled and Returned orders have no way out, that a dispatched order cannot be cancelled and that a payment under review cannot expire.

### V0047: Grant cart lines and merge to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0047__grant_cart_lines_and_merge_to_the_dotnet_role.sql` |
| SHA-256 | `8b7bfd00b869b6a2deaf1369465077826c7b48a5a12adbb0349fcab053d4e2e6` |
| Description | Lets the .NET backend add, change and remove cart lines and merge the visitor cart into an account |
| Objects created, altered or dropped | `shopcart_reader` reads, by column, `Reservations` (`IDReservation`, `IDCart`, `Status`) and `ReservationLines` (`IDReservation`, `IDVariant`, `Quantity`); `shopcart_writer` can insert carts, update `Carts` (`IDUser`, `GuestToken`, `Status`), insert and delete `CartItems` and update their `Quantity` and `Inscription` |
| Key rules | The stock held by reservations (`ReservedStock`) still cannot be written: when a cart changes, .NET runs `SP_Inventory_ReleaseCartReservation`, which returns the units. The reservation itself is only readable (who holds what is not), so the available stock of a cart can count its own reservation |
| Depends on | V0045 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express keeps running procedures, so it is not affected |
| Rollback | Revoke the same grants |
| Tests | `CartLinesTests` and the permission cases of `CartTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 21 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0048: Retire the cart line procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0048__retire_the_cart_line_procedures.sql` |
| SHA-256 | `1ee53cebe3ba9de4897c4854eb4f4c5e9eb7d931cd17ea2e50492d99ab14dc60` |
| Description | Drops `SP_Cart_SetItemQuantity`, `SP_Cart_RemoveItem`, `SP_Cart_MergeGuest` and `FU_Cart_AvailableStock`, replaced by the .NET backend |
| Objects created, altered or dropped | Drops the three procedures and the function, and marks them as no longer current in `ObjectVersions` |
| Key rules | The rules are the same in C# (`CartStock`, `CartMerge`): packs rounded down on the shared stock, never more than the stock, merging that adjusts and never raises, made to order and personalisation only with an account. The objects stay as reference under `dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures`, where `CartLinesTests` compares the result with them |
| Depends on | V0047 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express no longer calls them: its cart module was removed in the same change and nginx sends the cart routes to .NET. Only these procedures used the function |
| Rollback | Restore the four files from git history and apply them again |
| Tests | `CartLinesTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 21 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0049: Grant order reads to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0049__grant_order_reads_to_the_dotnet_role.sql` |
| SHA-256 | `695fabc1ea208be07860702b6e7e321032fb92c3e84e4482017cf2e26539ef63` |
| Description | Lets the .NET backend list, show and track orders |
| Objects created, altered or dropped | `shopcart_reader` reads the remaining columns of `OrderLines` that an order shows, `OrderStatuses`, `OrderStatusHistory`, `PaymentStatuses`, `Payments.IDOrder` and four columns of `PaymentStatusHistory` |
| Key rules | Read only. Amounts, proofs and provider data of a payment stay unreadable |
| Depends on | V0020 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express keeps running procedures, so it is not affected |
| Rollback | Revoke the same grants |
| Tests | `OrderReadsTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 21 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0050: Retire the order list and tracking procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0050__retire_the_order_list_and_tracking_procedures.sql` |
| SHA-256 | `e229aaa702f52e136518a0115f1f7f195d68ff97b0fb79469c58737455be3ec2` |
| Description | Drops `SP_Orders_List` and `SP_Orders_Track`, replaced by the .NET backend |
| Objects created, altered or dropped | Drops the two procedures and marks them as no longer current in `ObjectVersions` |
| Key rules | The same filters, ownership and answers in C#. The procedures stay as reference under `dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures`. `SP_Orders_GetDetail` stays: Express answers with it after cancelling, changing a status and returning |
| Depends on | V0049 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express no longer calls them and nginx sends the order reads to .NET |
| Rollback | Restore the two files from git history and apply them again |
| Tests | `OrderReadsTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 21 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0051: Grant order status changes to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0051__grant_order_status_changes_to_the_dotnet_role.sql` |
| SHA-256 | `1987b1985d6986879cb694a09dfe536ae1ddb3b7c3665559e90ff3c9b95abe24` |
| Description | Lets the .NET backend move an order forward and cancel it |
| Objects created, altered or dropped | `shopcart_reader` reads `Payments.Amount`; `shopcart_writer` updates `Orders.IDOrderStatus` and inserts into `OrderStatusHistory` and `Refunds` |
| Key rules | The history stays append-only (`DENY UPDATE, DELETE`); the transition trigger still checks every change of status |
| Depends on | V0049 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express keeps running procedures, so it is not affected |
| Rollback | Revoke the same grants |
| Tests | `OrderWritesTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 23 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0052: Retire the order status, cancel and detail procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0052__retire_the_order_status_cancel_and_detail_procedures.sql` |
| SHA-256 | `8767201ed972edf47b83feb199f3932be4c797c146792477128428037cc5e029` |
| Description | Drops `SP_Orders_ChangeStatus`, `SP_Orders_Cancel`, `SP_Orders_GetDetail`, `FU_Orders_CurrentPaymentStatus` and `FU_Orders_PaymentEvents`, replaced by the .NET backend |
| Objects created, altered or dropped | Drops the three procedures and the two functions, and marks them as no longer current in `ObjectVersions` |
| Key rules | The same rules, locks and messages in C#. `SP_Orders_CancelPending` stays, because the payments use it and .NET calls it inside its own transaction. The retired objects stay as reference under `dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures` |
| Depends on | V0051 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express no longer calls them and nginx sends the routes to .NET |
| Rollback | Restore the five files from git history and apply them again |
| Tests | `OrderWritesTests`, `OrderReadsTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 23 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0053: Grant order returns to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0053__grant_order_returns_to_the_dotnet_role.sql` |
| SHA-256 | `fee6ad763a94ebf9e7eccbcc595bf6a3def9813d0376c8fc678cfef01627d81d` |
| Description | Lets the .NET backend register returns |
| Objects created, altered or dropped | `shopcart_writer` inserts into `Returns` and `ReturnLines` and updates `OrderLines.ReturnedQuantity` |
| Key rules | Returns and their lines stay append-only (`DENY UPDATE, DELETE`) |
| Depends on | V0052 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express keeps running procedures, so it is not affected |
| Rollback | Revoke the same grants |
| Tests | `OrderWritesTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 23 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0054: Retire the return procedure and the order rule functions

| Field | Value |
|---|---|
| File | `db/migrations/V0054__retire_the_return_procedure_and_the_order_rule_functions.sql` |
| SHA-256 | `97be0f937f1fcc321bae46b8163352ed1eddecadada9f3daea95bcf9e0751b34` |
| Description | Drops `SP_Returns_Register`, `FU_Orders_RefundableAmount` and `FU_Orders_AllowedActions`, replaced by the .NET backend |
| Objects created, altered or dropped | Drops the procedure and the two functions, and marks them as no longer current in `ObjectVersions` |
| Key rules | The same rules, locks and messages in C#. The retired objects stay as reference under `dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures` |
| Depends on | V0053 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express no longer calls them and nginx sends the route to .NET |
| Rollback | Restore the three files from git history and apply them again |
| Tests | `OrderWritesTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 23 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0055: Grant the stock reservation to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0055__grant_the_stock_reservation_to_the_dotnet_role.sql` |
| SHA-256 | `9d87ad8539fc304263fdc1dc0e48eb4ba3d3172bc9f8e6f21369cf7f5eeb6e29` |
| Description | Lets the .NET backend hold the units of a cart when the checkout starts |
| Objects created, altered or dropped | Grants only |
| Key rules | The application may change `ReservedStock` and no other column of `Variants` for this, insert reservations and their lines, and read which order keeps a reservation |
| Depends on | V0054 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Additive |
| Rollback | `REVOKE` the four grants |
| Tests | `CheckoutStartTests`, `CartTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 24 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0056: Retire the cart read and the reservation procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0056__retire_the_cart_read_and_the_reservation_procedures.sql` |
| SHA-256 | `91be4e8ec52ccf09ff47251ee288e8cfdbc9989de5c73a7777a66a0fbd91c354` |
| Description | Drops `SP_Cart_Get` and `SP_Inventory_ReserveStock`, replaced by the .NET backend |
| Objects created, altered or dropped | Drops the two procedures and marks them as no longer current in `ObjectVersions` |
| Key rules | The retired objects stay as reference under `dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures` |
| Depends on | V0055 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Express no longer calls them and nginx sends the route to .NET |
| Rollback | Restore the two files from git history and apply them again |
| Tests | `CheckoutStartTests`, `CartTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 24 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0057: Grant the order creation to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0057__grant_the_order_creation_to_the_dotnet_role.sql` |
| SHA-256 | `3f6acae1f94b264090bbb89bfdd1f6a59dc63ade8816243723f6f21b4f5975ba` |
| Description | Lets the .NET backend offer the payment methods and create the order waiting for its payment |
| Objects created, altered or dropped | Grants only |
| Key rules | The application may insert orders, lines, payments, their histories and coupon usages, change only `OrderNumber` of an order it creates and `IDOrder` and `ExpiresAt` of a reservation, and count a coupon use (`UsageCount`), which the coupon administration still cannot set when it creates one (V0044) |
| Depends on | V0056 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Additive. `SP_Orders_CreateOrder` stays in the database until the SQL tests stop using it |
| Rollback | `REVOKE` the grants of this script |
| Tests | `CheckoutConfirmTests`, `CouponAdministrationTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 24 December 2026 |
| Pull request | #150 |
| Reviewer | Repository owner |

### V0058: Retire the order creation procedures and functions

| Field | Value |
|---|---|
| File | `db/migrations/V0058__retire_the_order_creation_procedures_and_functions.sql` |
| SHA-256 | `0692078ba3e751b315455c96feadc5f6e7a3bcfd7f6ecfd25133acddf77c4f8c` |
| Description | Removes the order creation, the payment method offer and the functions that only they used: the .NET backend does both and computes the amounts and the dates |
| Objects created, altered or dropped | Drops `SP_Orders_CreateOrder`, `SP_Payments_GetMethodsAndWindow`, `FU_Cart_Totals`, `FU_Coupons_DiscountCalculation`, `FU_Coupons_Status`, `FU_Coupons_Rejection`, `FU_Catalogue_CurrentPrice`, `FU_Checkout_EstimatedDeliveryDate`, `FU_Payments_DepositWindow` and `FU_Money_VatIncluded` |
| Key rules | Their last versions stay in `dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures`, as the oracle of the parity tests. The SQL suites seed their orders directly |
| Depends on | V0057 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Breaking for an application version that still calls them: deploy the backends of this version first |
| Rollback | Recreate the objects from the git history |
| Tests | `CheckoutConfirmTests`, `PricingParityTests`, the tSQLt, concurrency and integration suites |
| Author, date | Eder Yafeth Garcia Quiroa, 24 December 2026 |
| Pull request | #152 |
| Reviewer | Repository owner |

### V0059: Grant the reservation release to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0059__grant_the_reservation_release_to_the_dotnet_role.sql` |
| SHA-256 | `12a0a7390d6478b2272dc06d42f675080a0b96f37ce2b497a5388ff9a8e26b20` |
| Description | Lets the application role change the status of a reservation, so that the .NET backend releases the reservation of a cart |
| Objects created, altered or dropped | `GRANT UPDATE (Status) ON dbo.Reservations TO shopcart_writer` |
| Key rules | The role still cannot delete a reservation nor change its creation date |
| Depends on | V0055 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Additive |
| Rollback | Revoke the grant |
| Tests | `CartTests` (permissions), `CartLinesTests`, `CheckoutStartTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 24 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0060: Retire three procedures with no caller

| Field | Value |
|---|---|
| File | `db/migrations/V0060__retire_the_release_payment_method_list_and_abandoned_cart_procedures.sql` |
| SHA-256 | `472b647809ddd0000f56f48e263e4834ee84b281f9475f2370be05622cf9e0e7` |
| Description | Removes the release of a cart reservation, the payment method list and the abandoned cart report: the .NET backend does the three |
| Objects created, altered or dropped | Drops `SP_Inventory_ReleaseCartReservation`, `SP_PaymentMethods_List` and `SP_Dashboard_AbandonedCarts` |
| Key rules | Their last versions stay in `dotnet/tests/ShopCart.Host.Tests/ReferenceProcedures`, as the oracle of the parity tests |
| Depends on | V0059 |
| Data migration | None |
| Online impact | Metadata only |
| Compatibility | Breaking for an application version that still calls them: deploy the backends of this version first |
| Rollback | Recreate the objects from the git history |
| Tests | `CartLinesTests`, `CheckoutStartTests`, `DashboardReportsTests`, `PaymentMethodAdministrationTests`, the tSQLt, concurrency and integration suites |
| Author, date | Eder Yafeth Garcia Quiroa, 24 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0061: Add the token version of an account

| Field | Value |
|---|---|
| File | `db/migrations/V0061__add_the_token_version_of_an_account.sql` |
| SHA-256 | `17a09f7d232ae3944e99944098a19bb6ce4746a1ec85a2c5a42e32d8bd048e1c` |
| Description | Lets an access token be revoked before it expires (ADR-0043) |
| Objects created, altered or dropped | Column `Users.TokenVersion` (`INT NOT NULL`, default 0); column grants to `shopcart_reader` and `shopcart_writer`; procedure `SP_Users_GetTokenState` comes with the objects |
| Key rules | The version only goes up. A token without the `ver` claim counts as version 0 |
| Depends on | V0060 |
| Data migration | The default fills the existing accounts |
| Online impact | Metadata only (a `NOT NULL` column with a constant default) |
| Compatibility | Additive for the database; the new backends need it, so migrate first |
| Rollback | Revoke the grants, drop the default constraint and the column |
| Tests | `RevocableTokenTests`, the tSQLt, concurrency and integration suites |
| Author, date | Eder Yafeth Garcia Quiroa, 25 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0062: Grant the payment reads to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0062__grant_the_payment_reads_to_the_dotnet_role.sql` |
| SHA-256 | `d37f343bd64b078298715f680d8289234252889fb27b739abf0107aa009327bf` |
| Description | Lets the .NET backend read the payments, now that it serves their lists and attempts |
| Objects created, altered or dropped | `SELECT` grants to `shopcart_reader` on `Payments` (two columns), `PaymentMethods.Code`, `PaymentDeposits`, `PaymentProofs` (without `StorageKey` and `Sha256Hash`), `BankAccounts` and `Refunds` |
| Key rules | The key with which a proof is stored is not readable: the download stays in Express |
| Depends on | V0061 |
| Data migration | None |
| Online impact | Permissions only |
| Compatibility | Additive; the new .NET backend needs it, so migrate first |
| Rollback | Revoke the grants |
| Tests | `PaymentReadsTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 25 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0063: Grant the proof upload to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0063__grant_the_proof_upload_to_the_dotnet_role.sql` |
| SHA-256 | `8bc4e09fab7caa60df91b2574dd0e2b43a3cda9f5ab2d4aaf2387c94f02c3186` |
| Description | Lets the .NET backend take over the deposit attempts, the proof upload and the proof downloads |
| Objects created, altered or dropped | `SELECT (StorageKey, Sha256Hash)` to `shopcart_reader` and `INSERT` to `shopcart_writer` on `PaymentProofs`; `UPDATE` grants to `shopcart_writer` on `Payments.IDPaymentStatus` and on three columns of `PaymentDeposits` |
| Key rules | The deposit writes keep the locks of the procedures, so the review and the expiry, still in procedures, wait on the same rows |
| Depends on | V0062 |
| Data migration | None |
| Online impact | Permissions only |
| Compatibility | Additive for the database; the new .NET backend needs it, so migrate first. The procedures of the three writes stay as reference until a later PR |
| Rollback | Revoke the grants |
| Tests | `PaymentWritesTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 25 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0064: Grant the payment review to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0064__grant_the_payment_review_to_the_dotnet_role.sql` |
| SHA-256 | `c34edb9b70105d4ff1403c68d1a066ea0e143c9dace1af7b3010ae4e4cb654f9` |
| Description | Lets the .NET backend take over the deposit review and the cash confirmation |
| Objects created, altered or dropped | `UPDATE` grants to `shopcart_writer` on `Payments.ResolvedAt`, four columns of `PaymentDeposits` and `Orders.PaidAt`; `INSERT` on `FinancialMovements`, with `UPDATE` and `DELETE` denied |
| Key rules | The review locks the order, then the payment, then the variants in ascending order, as the cancellation does. The procedures locked the payment first and could deadlock with it |
| Depends on | V0063 |
| Data migration | None |
| Online impact | Permissions only |
| Compatibility | Additive; the new .NET backend needs it, so migrate first. The review procedures stay as reference until a later PR |
| Rollback | Revoke the grants |
| Tests | `PaymentReviewTests` |

### V0067: Grant the card check to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0067__grant_the_card_check_to_the_dotnet_role.sql` |
| SHA-256 | `138473761b2389763be1bb3a0aba1c4e0c002a412aaf74bb0104a64cafc7da74` |
| Description | Lets the .NET backend complete the provider fee of a charge that was confirmed before its webhook arrived |
| Objects created, altered or dropped | `shopcart_writer` gets `SELECT` on `Payments.ProviderFee` |
| Key rules | The fee is written once: only while it is empty |
| Depends on | V0066 |
| Data migration | None |
| Online impact | Permissions only |
| Compatibility | Additive; the new .NET backend needs it, so migrate first |
| Rollback | Revoke the grant |
| Tests | `PaymentReviewTests` |

### V0068: Grant the refund closing to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0068__grant_the_refund_closing_to_the_dotnet_role.sql` |
| SHA-256 | `4f5dd01252db86431ceac4fd04cac5b1e307e99efe913c684b6f93d0fea0bac5` |
| Description | Lets the .NET backend mark a refund as processed or failed |
| Objects created, altered or dropped | `shopcart_writer` gets `UPDATE` on `Status`, `ExternalReference` and `ProcessedAt` of `Refunds`, and `SELECT` on `IDPayment` and `Type` of `FinancialMovements` |
| Key rules | A processed refund is what writes the money ledger; it cannot change afterwards |
| Depends on | V0067 |
| Data migration | None |
| Online impact | Permissions only |
| Compatibility | Additive; the new .NET backend needs it, so migrate first and deploy `edge` with the backends |
| Rollback | Revoke the grant |
| Tests | `PaymentReviewTests` |

### V0069: Grant the order cancellation to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0069__grant_the_order_cancellation_to_the_dotnet_role.sql` |
| SHA-256 | `b974124373be1092ef20bf089d730ae8d710b544e4161c627098c77790300da3` |
| Description | Lets the .NET backend cancel an unpaid order without `SP_Orders_CancelPending`, and run the expiry |
| Objects created, altered or dropped | `shopcart_writer` gets `SELECT` on `IDOrder` and `UPDATE` on `IsVoided` of `CouponUsages` |
| Key rules | Cancelling gives the coupon use back |
| Depends on | V0068 |
| Data migration | None |
| Online impact | Permissions only |
| Compatibility | Additive; migrate first and deploy both backends together, so the expiry runs in one place |
| Rollback | Revoke the grant |
| Tests | `PaymentReviewTests` |

### V0065: Add the card provider of a payment and grant its checkout

| Field | Value |
|---|---|
| File | `db/migrations/V0065__add_the_card_provider_and_grant_the_checkout.sql` |
| SHA-256 | `e4771f2a853e1246477d8c143b684542b0a43192253384632edd06834213bb60` |
| Description | Records which provider created the checkout of a card payment and lets the .NET backend keep it |
| Objects created, altered or dropped | Column `Payments.Provider` with `CK_Payments_ProviderOnlyForCard`; `SELECT` and `UPDATE` grants to `shopcart_writer` on `Provider`, `ExternalReference` and `ExternalPaymentUrl` |
| Key rules | Only a card payment has a provider. The application account can now read the checkout of a payment, which V0023 kept from it, because the route returns the one already created |
| Depends on | V0064 |
| Data migration | None; no card payment has a checkout yet |
| Online impact | A nullable column and permissions |
| Compatibility | Additive; the new .NET backend needs it, so migrate first |
| Rollback | A compensating migration drops the constraint and the column |
| Tests | `CardCheckoutTests` |

### V0066: Grant the card webhook to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0066__grant_the_card_webhook_to_the_dotnet_role.sql` |
| SHA-256 | `e30f16e039f9da1d73521bf48e9996b767d356d8f51ad1a367b3638180893257` |
| Description | Lets the .NET backend apply the webhook of the card provider |
| Objects created, altered or dropped | `shopcart_writer` gets `INSERT` on `ReceivedWebhooks`, `SELECT` on its identifier, `UPDATE` on `Result`, `UPDATE` on `Payments.ProviderFee` and `SELECT` on three columns of `Refunds` |
| Key rules | A message is applied once: the unique index on provider and message identifier rejects the repeat inside the same transaction |
| Depends on | V0065 |
| Data migration | None |
| Online impact | Permissions only |
| Compatibility | Additive; the new .NET backend needs it, so migrate first |
| Rollback | Revoke the grants |
| Tests | `PaymentReviewTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 25 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0070: Retire the payment, cancellation and expiry procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0070__retire_the_payment_cancellation_and_expiry_procedures.sql` |
| SHA-256 | `335668cb4a0e90731bd42cb8bdec6b8cb4fe7062ea9ea27e35e57f92bc38cdc2` |
| Description | Drops the 18 procedures that the .NET backend replaced |
| Objects created, altered or dropped | Drops the payment, refund, bank account list, order cancellation, expiry job and expired reservation procedures; marks their versions as not current |
| Key rules | None: the rules moved to the .NET backend. `SP_Payments_ListUnreferencedProofKeys` stays |
| Depends on | V0069 |
| Data migration | None |
| Online impact | A backend that still calls one of these procedures fails: stop the old containers before migrating, or deploy both backends together |
| Compatibility | Not backwards compatible with releases before the .NET payment writes and expiry |
| Rollback | Create the objects again from the git history |
| Tests | `PaymentReviewTests`, `PaymentWritesTests`, `Test_Jobs`, `Test_Lifecycle` |

### V0071: Grant the deposit account to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0071__grant_the_deposit_account_to_the_dotnet_role.sql` |
| SHA-256 | `afbd8b296d0d9ac611dd47a1c162cd650396dc0edff048eabe414f3584769464` |
| Description | Lets the .NET backend record the account that received a deposit |
| Objects created, altered or dropped | Grants UPDATE on `PaymentDeposits.IDBankAccount` to `shopcart_writer` |
| Key rules | One column only; the rest of the deposit keeps its grants |
| Depends on | V0070 |
| Data migration | None |
| Online impact | None. A backend that asks for the account fails on every proof until this runs |
| Compatibility | Backwards compatible |
| Rollback | Revoke the grant |
| Tests | `PaymentWritesTests` |
| Author, date | Eder Yafeth Garcia Quiroa, 27 December 2026 |
| Pull request | Pending |
| Reviewer | Repository owner |

### V0072: Grant the data purges to the .NET role

| Field | Value |
|---|---|
| File | `db/migrations/V0072__grant_the_purges_to_the_dotnet_role.sql` |
| SHA-256 | `37aee248f9b2bf4259299ea5fb0fb4dc46e8af992b1651d499f190b213b82e1d` |
| Description | Lets the .NET backend delete what is past its retention |
| Objects created, altered or dropped | Grants DELETE on `IdempotentRequests`, `RefreshTokens`, `ReceivedWebhooks`, `Carts`, `Reservations` and `ReservationLines`, and SELECT on `ReceivedWebhooks.ReceivedAt`, to `shopcart_writer` |
| Key rules | The application account can now delete rows of these tables, not only the old ones. `DdlHistory` is not granted |
| Depends on | V0071 |
| Data migration | None |
| Online impact | None. The purge jobs fail until this runs |
| Compatibility | Backwards compatible |
| Rollback | Revoke the grants |

### V0073: Retire the purge procedures

| Field | Value |
|---|---|
| File | `db/migrations/V0073__retire_the_purge_procedures.sql` |
| SHA-256 | `643836d40a7a14ad1d03d55ed36368b06bc4871d1ff965af8df8440048114164` |
| Description | The data purges and the sweep of orphan proofs run in the .NET backend |
| Objects created, altered or dropped | Drops `SP_Jobs_PurgeExpired`, `SP_Retention_Purge`, `SP_Idempotency_PurgeExpired`, `SP_Payments_ListUnreferencedProofKeys` and `FU_Configuration_PositiveInteger` |
| Key rules | No other caller of these objects is left |
| Depends on | V0072 |
| Data migration | None |
| Online impact | An Express instance of the previous version would fail its purge jobs |
| Compatibility | Deploy both backends of the same version |
| Rollback | Recreate the objects from the git history |

### V0074: Retire the reconciliation job procedure

| Field | Value |
|---|---|
| File | `db/migrations/V0074__retire_the_reconciliation_job_procedure.sql` |
| SHA-256 | `30a4a4dcad0024ebe68aeb24d0008a325537013399ef43e04ce7356f6dd8f70f` |
| Description | The reconciliation of amounts and inventory runs in the .NET backend |
| Objects created, altered or dropped | Drops `SP_Jobs_ReconcileAmounts`. `R0061` and `R0062` grant `SELECT` on the two reconciliation views to `shopcart_reader` |
| Key rules | No other caller of the procedure is left |
| Depends on | V0073 |
| Data migration | None |
| Online impact | An Express instance of the previous version would fail its reconciliation job |
| Compatibility | Deploy both backends of the same version |
| Rollback | Recreate the object from the git history |

### V0075: Create the shared rate limit windows

| Field | Value |
|---|---|
| File | `db/migrations/V0075__create_the_shared_rate_limit_windows.sql` |
| SHA-256 | `8f34f267dba861c06b89c4a27dcb95e12533fc501bdd565edd1f389ff32c2a17` |
| Description | The replicas of the .NET backend share the counters of the sensitive routes |
| Objects created, altered or dropped | Creates `RateLimitWindows`; grants `SELECT`, `INSERT`, `UPDATE` and `DELETE` on it to `shopcart_writer` |
| Key rules | One row per client and policy, keyed by the SHA-256 of both |
| Depends on | V0074 |
| Data migration | None |
| Online impact | None |
| Compatibility | A previous version ignores the table |
| Rollback | `DROP TABLE dbo.RateLimitWindows;` |

### V0076: Limit the purges to expired rows

| Field | Value |
|---|---|
| File | `db/migrations/V0076__limit_the_purges_to_expired_rows.sql` |
| SHA-256 | `7c600bccf1fa9598e1965f3366aa2e987fe3b7e04f95f07c5ab1c5887bf87c65` |
| Description | The application account deletes the rows to purge only through views that hold the expired ones |
| Objects created, altered or dropped | Creates the views `VW_Purge_IdempotentRequests`, `VW_Purge_RefreshTokens`, `VW_Purge_ReceivedWebhooks`, `VW_Purge_Carts`, `VW_Purge_Reservations` and `VW_Purge_ReservationLines`; revokes `DELETE` on the six tables and grants `SELECT` and `DELETE` on the views to `shopcart_writer` |
| Key rules | The periods come from `Configuration` and the clock is the one of the database |
| Depends on | V0075 |
| Data migration | None |
| Online impact | The purges of an instance of the previous version would be refused |
| Compatibility | Deploy the .NET backend of the same version |
| Rollback | Grant `DELETE` on the tables again and drop the views |

### V0077: Read access to the schema versions

| Field | Value |
|---|---|
| File | `db/migrations/V0077__grant_the_schema_versions_to_the_dotnet_role.sql` |
| SHA-256 | `acf1cbd8908c9f6861b6f1d6e68617fc5c7c7d6dc9e981313cd2944fe7cacbf7` |
| Description | The .NET backend reads the control tables of the runner to answer `/health/ready` and `/admin/system/version`, without the procedures Express used |
| Objects created, altered or dropped | Grants `SELECT` on `Number`, `Type` and `IsSuccessful` of `SchemaVersion`, and on `ObjectName`, `ObjectType`, `Version`, `Change` and `IsCurrent` of `ObjectVersions`, to `shopcart_reader` |
| Key rules | Only the columns the two answers need; no write |
| Depends on | The control tables, which the runner creates before the first migration |
| Data migration | None |
| Online impact | None |
| Compatibility | Additive |
| Rollback | Revoke the two grants |
| Tests | `SystemRoutesTests`: the application account reads those columns, and neither another column nor a write |

### V0078: Retire the unused programmable objects

| Field | Value |
|---|---|
| File | `db/migrations/V0078__retire_the_unused_programmable_objects.sql` |
| SHA-256 | `214b28bc74818893a337f07815c06cda213d60694661144152c78c8083ec340c` |
| Description | The .NET backend calls no procedure and no function: the last programmable objects are retired, and the two reconciliation views, which it reads, are now defined by a migration |
| Objects created, altered or dropped | Creates or alters `VW_Reconciliation_Amounts` and `VW_Inventory_Reconciliation` with the same definition and grant; drops 14 procedures, 8 functions and 4 views; marks every row of `ObjectVersions` as not current |
| Key rules | No table or data is touched; the triggers and the views created by earlier migrations stay |
| Depends on | `V0077` |
| Data migration | None |
| Online impact | None for the .NET backend, which calls none of the dropped objects |
| Compatibility | Not backwards compatible for anything that calls the dropped objects directly |
| Rollback | Recreate the objects from the git history |
| Tests | The .NET suite compares its answers with the retired objects, kept in `ReferenceProcedures`; `db:verify` passes on a migrated database |

### V0079: Let the application change the shop settings

| Field | Value |
|---|---|
| File | `db/migrations/V0079__let_the_application_change_the_shop_settings.sql` |
| SHA-256 | `2caa2fbcc809eeb05ab6442b0d4dea45fbce3bc515c97c40a92bfcfcb511d74f` |
| Description | The payment deadlines and the order limits are changed from the panel (TD-47) |
| Objects created, altered or dropped | Creates `VW_ShopSettings`; grants `SELECT` and `UPDATE (SettingValue)` on it to `shopcart_writer` |
| Key rules | The view holds seven keys, with check option; VAT and retention stay out of reach |
| Depends on | `V0008` |
| Data migration | None |
| Online impact | None |
| Compatibility | Additive |
| Rollback | Drop the view |
| Tests | `ShopSettingsTests`, which also checks that the application account cannot change the VAT rate |

### V0080: Create the outbox

| Field | Value |
|---|---|
| File | `db/migrations/V0080__create_the_outbox.sql` |
| SHA-256 | `5a4bfb84637b331d60aa1bb5de0f55eeeb1555630ac6d1491a5804ae26de019b` |
| Description | Notices are recorded with their change and sent afterwards ([ADR-0050](../adr/0050-notices-through-an-outbox.md)) |
| Objects created, altered or dropped | Creates `Outbox`, `IX_Outbox_Pending` and `VW_Purge_Outbox`; grants `SELECT`, `INSERT` and the update of the delivery columns to `shopcart_writer`, and the delete through the view |
| Key rules | A row holds what happened and an id, never an address |
| Depends on | `V0018` |
| Data migration | None |
| Online impact | None |
| Compatibility | Additive |
| Rollback | Drop the view and the table |
| Tests | `OutboxTests`, `CheckoutConfirmTests` |

### V0081: Add password recovery and email verification

| Field | Value |
|---|---|
| File | `db/migrations/V0081__add_password_recovery_and_email_verification.sql` |
| SHA-256 | `3fd69a08e1ab8693569bf66a04a4945223eeab11b6512509fd54ffcc3ece1a0f` |
| Description | Single-use links ([ADR-0051](../adr/0051-password-recovery-and-email-verification.md)) |
| Objects created, altered or dropped | Adds `Users.EmailVerifiedAt`; creates `UserTokens`, `VW_Purge_UserTokens` and `IX_Outbox_Reference`; grants `shopcart_writer` **the update of `PasswordHash`** and of `EmailVerifiedAt` |
| Key rules | Only the hash of a link is stored |
| Depends on | `V0080` |
| Data migration | None |
| Online impact | One added nullable column |
| Compatibility | Additive |
| Rollback | Revoke the update, drop the view, the table, the index and the column |
| Tests | `AccountRecoveryTests`; the account still cannot change a role or an address |

### V0082: Let the application keep product photos

| Field | Value |
|---|---|
| File | `db/migrations/V0082__let_the_application_keep_product_photos.sql` |
| SHA-256 | `5f79edc4919c4085d7fe5e0cd9dccff7a60379e18e2c6871c9e9972cbd3e575d` |
| Description | Photos uploaded from the panel ([ADR-0052](../adr/0052-product-photos.md)) |
| Objects created, altered or dropped | Adds `ProductImages.AltText` and `StorageKey`; grants `INSERT`, `DELETE` and the update of three columns to `shopcart_writer` |
| Key rules | The database keeps the key, not the file |
| Depends on | `V0002` |
| Data migration | None |
| Online impact | Two added nullable columns |
| Compatibility | Additive |
| Rollback | Revoke the grants and drop the columns |
| Tests | `ProductPhotoTests` |

### V0083: Add videos to the product media

| Field | Value |
|---|---|
| File | `db/migrations/V0083__add_videos_to_the_product_media.sql` |
| SHA-256 | `570b644779588b8b3f7db0b86fa5c293f6fa8cfdfbc01fc10c7cf03a1fdc533b` |
| Description | A product shows videos beside its photos ([ADR-0053](../adr/0053-product-videos-and-gallery.md)) |
| Objects created, altered or dropped | Adds `ProductImages.Kind` with its default and two check constraints |
| Key rules | Only a photo can be the main picture |
| Depends on | `V0082` |
| Data migration | None: the existing rows are photos by the default |
| Online impact | A column with a default and two checks over a small table |
| Compatibility | Additive |
| Rollback | Drop the constraints and the column, after removing the video rows |
| Tests | `ProductPhotoTests` |

### V0084: Purge idle guest accounts

| Field | Value |
|---|---|
| File | `db/migrations/V0084__purge_idle_guest_accounts.sql` |
| SHA-256 | `d5f989aebc3db0201595a40dc0c58ebd9621e50d504c920073d453791589c916` |
| Description | Guest accounts that never bought are removed (TD-49) |
| Objects created, altered or dropped | Creates the six `VW_Purge_Guest*` views and grants `SELECT, DELETE` on them |
| Key rules | A guest with an order, a standing or recent reservation, a live refresh token or a recently used cart is never listed |
| Depends on | `V0083` |
| Data migration | None |
| Online impact | Views only |
| Compatibility | Additive |
| Rollback | Drop the six views |
| Tests | `PurgeJobTests` |

### V0085: Let a customer erase the account

| Field | Value |
|---|---|
| File | `db/migrations/V0085__let_a_customer_erase_the_account.sql` |
| SHA-256 | `33dc5623c4c535822e1a3fc347671bfad16a8636cde442cf8cae87285f6c738e` |
| Description | A registered customer can erase the account (TD-49) |
| Objects created, altered or dropped | Creates `VW_Customer_Erasure`, grants `UPDATE (Email, FullName, Phone)` on it and adds the guard `TR_Users_ContactGuard` |
| Key rules | Only registered customers are in the view. The application account can replace their contact data only by the erased form |
| Depends on | `V0084` |
| Data migration | None |
| Online impact | A view only |
| Compatibility | Additive |
| Rollback | Drop the view |
| Tests | `PersonalDataTests` |

### V0086: Record the accepted terms

| Field | Value |
|---|---|
| File | `db/migrations/V0086__record_the_accepted_terms.sql` |
| SHA-256 | `d3fb3e107319a7bb0b86c786d3be2c6f1b2606e1dd7698021d258511365baa0b` |
| Description | Which version of the terms each person accepted, and when (TD-44) |
| Objects created, altered or dropped | Creates `PolicyAcceptances` with its indexes and grants `SELECT, INSERT` on it |
| Key rules | The application account cannot change or delete an acceptance |
| Depends on | `V0085` |
| Data migration | None: earlier accounts and orders have none |
| Online impact | A new table |
| Compatibility | Additive |
| Rollback | Drop the table |
| Tests | `RegisterUserTests`, `CheckoutConfirmTests` |

### V0087: Let the administrator limit cash orders

| Field | Value |
|---|---|
| File | `db/migrations/V0087__let_the_administrator_limit_cash_orders.sql` |
| SHA-256 | `070e170b8aec269b137fbabc2a6d06e71658878dadef1f309e59cfb04e638818` |
| Description | The two limits of a cash order can be changed from the panel (SEC-18) |
| Objects created, altered or dropped | Alters `VW_ShopSettings` to show `MaxCashOrderUnits` and `MaxCashDaysAhead` |
| Key rules | The permissions of the view do not change |
| Depends on | `V0079` |
| Data migration | None: the seed `S0008` adds the two settings |
| Online impact | A view is replaced |
| Compatibility | Additive |
| Rollback | Recreate the view with the seven keys of `V0079` |
| Tests | `ShopSettingsTests`, `CheckoutConfirmTests` |

### V0088: Closed days and a limit of orders per day

| Field | Value |
|---|---|
| File | `db/migrations/V0088__keep_closed_days_and_a_daily_limit_of_orders.sql` |
| SHA-256 | `11cbd8514ca60d3f2d59d94d14fb801f9769a17e84e723c4fd42b41500abf64f` |
| Description | The administrator closes weekdays and dates and limits the orders of a day (TD-46) |
| Objects created, altered or dropped | Creates `ClosedDates` and `IX_Orders_DeliveryDate`; alters `VW_ShopSettings` to show `ClosedWeekdays` and `MaxOrdersPerDay` |
| Key rules | `shopcart_writer` reads, adds and removes closed dates and changes only their reason |
| Depends on | `V0087` |
| Data migration | None: the seed `S0009` adds the two settings with no closed day and no limit |
| Online impact | An index is built on `Orders`; a view is replaced |
| Compatibility | Additive |
| Rollback | Drop the table and the index and recreate the view of `V0087` |
| Tests | `ClosedDatesTests`, `CheckoutConfirmTests`, `ShopSettingsTests`, `Test_Seeds` |

## 6. Verification evidence

| Check | Command | Result on 30 October 2026 |
|---|---|---|
| Apply from scratch | `npm run db:migrate` | 11 migrations, 5 seeds and 32 programmable objects applied |
| Idempotent re-run | `npm run db:migrate` | "up to date", nothing applied |
| Drift check | `npm run db:verify` | Matches the repository |
| Constraint, trigger, schema and seed tests | `npm run sql:test` | 213 tests, 0 failures (66 before the Stage 3 objects) |
| File names and vendored files | `npm run sql:lint` | OK |

## 7. Template for a new entry

Copy this block under section 5, add the row to section 4 and update the checksum with the value the migrator computes (LF-normalised SHA-256).

```markdown
### V00NN: Short title

| Field | Value |
|---|---|
| File | `db/migrations/V00NN__descriptor.sql` |
| SHA-256 | `<64 hexadecimal characters>` |
| Description | What changes and why, in two or three sentences |
| Objects created, altered or dropped | Exact object names |
| Key rules | Constraints, indexes and invariants introduced |
| Depends on | Migrations and objects required first |
| Data migration | None, or the backfill and how it is made safe |
| Online impact | Locks taken, expected duration, effect on running traffic |
| Compatibility | Whether the previous application version keeps working (expand and contract) |
| Rollback | Compensating change, restore point, or "additive, none needed" |
| Tests | tSQLt classes and cases that prove it |
| Related decisions | ADRs and decision-log lines |
| Author, reviewer, date | Names and dates; the reviewer is the approver of the pull request |
| Environments | Local, CI, staging, production, each Verified, Pending or Not deployed |
```

## 8. Review checklist

A reviewer approves a migration only when every item holds.

1. The file name matches `V####__snake_case.sql` and the number follows the last one on `main`.
2. The header comment explains the purpose; every non-obvious rule has a Spanish comment saying why.
3. Table and column names follow the glossary; keys are `ID<Entity>`; timestamps are `DATETIME2(3)` and end in `At`; money is `DECIMAL(18,2)`; no `FLOAT`, `REAL` or `MONEY`.
4. Constraints and indexes have explicit names with the `PK_ FK_ UQ_ UX_ CK_ DF_ IX_` prefixes.
5. A `UNIQUE` constraint is never placed on a nullable column that can hold several `NULL` values (use a filtered unique index).
6. The change is safe to run on a populated database: no long table scans under lock, backfills in batches, nullable first when adding a column to a large table.
7. The previous application version still works after the migration (expand and contract).
8. Each new constraint, index or trigger has a tSQLt case that proves it rejects the invalid input and accepts the valid one.
9. The register entry is complete and its checksum matches the file.
10. `npm run lint`, `npm run db:migrate`, `npm run db:verify` and `npm run sql:test` pass.

Programmable objects and seeds: a change to an `R####` object needs only the version bump in its header; it is added to this register only when it changes a contract (parameters or result shape) that the backend or the OpenAPI document depends on. Seeds are added when they load reference data that other migrations or tests rely on.

## 9. Revision history

| Date | Change | Author |
|---|---|---|
| 30 October 2026 | First issue: entries for V0001 to V0009 | Eder Yafeth Garcia Quiroa |
| 30 October 2026 | V0001 to V0009 set to Applied after pull request #18; reference seeds S0001 to S0005 added | Eder Yafeth Garcia Quiroa |
| 30 October 2026 | V0010 added after the technical audit | Eder Yafeth Garcia Quiroa |
| 30 October 2026 | V0011 added with the stock reservation; V0010 and V0011 set to Applied after pull requests #20 and #28 | Eder Yafeth Garcia Quiroa |
| 30 October 2026 | V0012 and S0006 added with the database review: operation and retention indexes, the category foreign key and the retention settings | Eder Yafeth Garcia Quiroa |
| 6 November 2026 | V0013 added: guest accounts | Eder Yafeth Garcia Quiroa |
| 6 November 2026 | V0014 added: normalised email key for the coupon limit | Eder Yafeth Garcia Quiroa |
| 7 November 2026 | V0015 added: branches and pickup | Eder Yafeth Garcia Quiroa |
| 7 November 2026 | V0016 added: delivery notes | Eder Yafeth Garcia Quiroa |
| 7 November 2026 | V0017 and S0007 added: payment methods maintenance | Eder Yafeth Garcia Quiroa |
| 8 November 2026 | V0018 added: the guest recovery is removed | Eder Yafeth Garcia Quiroa |
| 9 November 2026 | V0019 added: packagings share one stock measured in units | Eder Yafeth Garcia Quiroa |
| 15 December 2026 | V0020 added: read role for the .NET backend | Eder Yafeth Garcia Quiroa |
| 15 December 2026 | V0021 added: catalogue read for the .NET role | Eder Yafeth Garcia Quiroa |
| 16 December 2026 | V0022 added: users and audit log read for the .NET role | Eder Yafeth Garcia Quiroa |
| 16 December 2026 | V0023 added: dashboard read for the .NET role | Eder Yafeth Garcia Quiroa |
| 16 December 2026 | V0024 added: the read procedures served by .NET are retired | Eder Yafeth Garcia Quiroa |
| 16 December 2026 | V0025 added: write role for the .NET backend | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0026 added: category writes for the .NET role | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0027 added: product writes for the .NET role | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0028 added: variant writes for the .NET role | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0029 added: bank account, branch and address writes for the .NET role | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0030 added: customer registration for the .NET role | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0031 added: the write procedures replaced by .NET are retired | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0032 added: the creation procedures of the demo seed are retired | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0033 added: the registration view that only accepts customers | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0034 added: account status changes for the .NET role | Eder Yafeth Garcia Quiroa |
| 17 December 2026 | V0035 added: sign-in for the .NET role | Eder Yafeth Garcia Quiroa |
| 18 December 2026 | V0036 added: the view that only accepts guest accounts | Eder Yafeth Garcia Quiroa |
| 18 December 2026 | V0037 added: the session and guest procedures are retired | Eder Yafeth Garcia Quiroa |
| 18 December 2026 | V0038 added: the two unused reads are retired | Eder Yafeth Garcia Quiroa |
| 19 December 2026 | V0039 added: the second factor of the staff | Eder Yafeth Garcia Quiroa |
| 20 December 2026 | V0042 and V0043 added: coupon administration for the .NET role, and its procedures retired | Eder Yafeth Garcia Quiroa |
| 20 December 2026 | V0044 added: coupons are created through a view that has no column for the uses | Eder Yafeth Garcia Quiroa |
| 20 December 2026 | V0045 and V0046 added: cart reads and coupon changes for the .NET role, and the cart coupon procedures retired | Eder Yafeth Garcia Quiroa |
| 21 December 2026 | V0047 and V0048 added: cart lines and merge for the .NET role, and the cart line procedures retired | Eder Yafeth Garcia Quiroa |
| 21 December 2026 | V0049 and V0050 added: order reads for the .NET role, and the order list and tracking procedures retired | Eder Yafeth Garcia Quiroa |
| 23 December 2026 | V0051 and V0052 added: order status changes and cancellation for the .NET role, and the status, cancel and detail procedures retired | Eder Yafeth Garcia Quiroa |
| 23 December 2026 | V0053 and V0054 added: order returns for the .NET role, and the return procedure and the order rule functions retired | Eder Yafeth Garcia Quiroa |
| 24 December 2026 | V0055 and V0056 added: the stock reservation for the .NET role, and the cart read and the reservation procedure retired | Eder Yafeth Garcia Quiroa |
| 24 December 2026 | V0057 added: the order creation for the .NET role | Eder Yafeth Garcia Quiroa |
| 24 December 2026 | V0058 added: the order creation procedures and functions retired | Eder Yafeth Garcia Quiroa |
| 24 December 2026 | V0059 and V0060 added: the reservation release for the .NET role, and three procedures with no caller retired | Eder Yafeth Garcia Quiroa |
| 25 December 2026 | V0061 added: the token version of an account | Eder Yafeth Garcia Quiroa |
| 25 December 2026 | V0062 added: the payment reads for the .NET role | Eder Yafeth Garcia Quiroa |
| 25 December 2026 | V0063 added: the proof upload for the .NET role | Eder Yafeth Garcia Quiroa |
| 25 December 2026 | V0064 added: the payment review for the .NET role | Eder Yafeth Garcia Quiroa |
| 25 December 2026 | V0065 added: the card provider of a payment and the grants of its checkout | Eder Yafeth Garcia Quiroa |
| 26 December 2026 | V0066 added: the card webhook for the .NET role | Eder Yafeth Garcia Quiroa |
| 26 December 2026 | V0067 added: the card check for the .NET role | Eder Yafeth Garcia Quiroa |
| 26 December 2026 | V0068 added: the refund closing for the .NET role | Eder Yafeth Garcia Quiroa |
| 26 December 2026 | V0069 added: the order cancellation for the .NET role | Eder Yafeth Garcia Quiroa |
| 26 December 2026 | V0070 added: the payment, cancellation and expiry procedures are retired | Eder Yafeth Garcia Quiroa |
| 27 December 2026 | V0071 added: the .NET role records the account of a deposit | Eder Yafeth Garcia Quiroa |
| 29 December 2026 | V0077 added: read access to the schema versions for the .NET role | Eder Yafeth Garcia Quiroa |
| 29 December 2026 | V0078 added: the unused programmable objects are retired | Eder Yafeth Garcia Quiroa |
| 28 December 2026 | V0076 added: the purges limited to expired rows | Eder Yafeth Garcia Quiroa |
| 28 December 2026 | V0075 added: the rate limit counters shared by the replicas | Eder Yafeth Garcia Quiroa |
| 28 December 2026 | V0074 added: the reconciliation in .NET, its procedure retired | Eder Yafeth Garcia Quiroa |
| 28 December 2026 | V0072 and V0073 added: the data purges and the proof sweep for the .NET role, and their procedures retired | Eder Yafeth Garcia Quiroa |
| 31 December 2026 | V0079 added: the shop settings for the .NET role | Eder Yafeth Garcia Quiroa |
| 1 January 2027 | V0080 added: the outbox | Eder Yafeth Garcia Quiroa |
| 1 January 2027 | V0081 added: password recovery and email verification | Eder Yafeth Garcia Quiroa |
| 1 January 2027 | V0082 added: the product photos for the .NET role | Eder Yafeth Garcia Quiroa |
| 1 January 2027 | V0083 added: videos among the product media | Eder Yafeth Garcia Quiroa |
| 1 January 2027 | V0084 added: purge idle guest accounts | Eder Yafeth Garcia Quiroa |
| 1 January 2027 | V0085 added: let a customer erase the account | Eder Yafeth Garcia Quiroa |
| 1 January 2027 | V0086 added: record the accepted terms | Eder Yafeth Garcia Quiroa |
| 1 January 2027 | V0087 and S0008 added: limits of the cash orders | Eder Yafeth Garcia Quiroa |
| 1 January 2027 | V0088 and S0009 added: closed days and a limit of orders per day | Eder Yafeth Garcia Quiroa |
