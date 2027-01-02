# Configuration reference

All configuration comes from environment variables, read by each service at start-up. A blank value means **not configured**. `.env.example` is versioned with empty secrets; `npm run up` generates local ones. Never commit a real value.

| Variable | Default | Description |
|---|---|---|
| `MSSQL_SA_PASSWORD` | generated | Password of the `sa` user in the SQL Server container |
| `MIGRATION_HOST` | `DB_HOST` | Host the migrator connects to; set it to `localhost` when running from the host, because `DB_HOST` in `.env` is the compose service name |
| `MIGRATION_PORT` | `DB_PORT` | Port the migrator connects to |
| `MIGRATION_USER` | `sa` | Login with DDL permissions used by the migrator; in Azure SQL Database, the administrator of the server |
| `MIGRATION_PASSWORD` | `MSSQL_SA_PASSWORD` | Password of the migration login |
| `DB_SCRIPTS_ROOT` | `db` | Folder with `migrations`, `objects` and `seed` (tests point it at fixtures) |
| `SQL_TEST_PASSWORD` | `MSSQL_SA_PASSWORD` | Password of the `sa` user of the throwaway tSQLt server (`CI_SA_PASSWORD` in CI) |
| `SQL_TEST_HOST` | `localhost` | Host of the tSQLt server; anything else needs `SQL_TEST_ALLOW_REMOTE=true` |
| `SQL_TEST_PORT` | `14333` | Port of the tSQLt server (`docker-compose.sql-test.yml` publishes it on the loopback only) |
| `SQL_TEST_DATABASE` | `ShopCart_CI` | Test database, created if missing and kept between runs (tSQLt is uninstalled after each run); the name must end in `_CI` |
| `SQL_TEST_REPORT` | `test-results/tsqlt-junit.xml` | Where the JUnit XML is written |
| `MSSQL_MEMORY_LIMIT_MB` | `2048` | Memory ceiling of SQL Server |
| `MSSQL_PID` | `Developer` | Edition of the SQL Server container; Developer is not licensed for production |
| `DB_HOST` | `db` (compose) | Database host |
| `DB_PORT` | `1433` | Database port |
| `DB_NAME` | `ShopCart` | Database name |
| `DB_TRUST_SERVER_CERTIFICATE` | blank | Whether to trust the server certificate. The .NET API does only with `true`, which `docker-compose.yml` sets for the self-signed certificate of its database; the migration runner does unless it is `false`. Set `false` against a server with a real certificate |
| `DB_APP_USER` | `shopcart_app` | Application account (a login, or a user of the database in Azure SQL Database): only what the migrations grant |
| `DB_APP_PASSWORD` | generated | Application login password |
| `DB_MAX_POOL_SIZE` | `50` | Connections each replica of the .NET API may open. The server receives the sum over every replica, which must stay under the SQL Server connection limit |
| `DB_COMMAND_TIMEOUT_SECONDS` | `15` | How long a .NET query may run before it fails. A deadlock, a lock timeout or this timeout answers 503 `SERVICE_BUSY` with `Retry-After` |
| `JWT_ACCESS_SECRET` | generated | Secret of the access tokens: the .NET API signs and verifies them |
| `JWT_ACCESS_SECRET_PREVIOUS` | empty | Only during a rotation: the key being retired. It still verifies the tokens already issued but nothing signs with it. At least 24 characters and different from the current one, or neither backend starts. See [rotating the access token key](runbook.md#rotating-the-access-token-key) |
| `JWT_REFRESH_PEPPER` | generated | Pepper for the HMAC-SHA256 hash of refresh tokens. Only the .NET backend reads it (it serves the sign-in, the renewal and the guest sessions); it must have at least 24 characters or the service does not start |
| `MFA_ENCRYPTION_KEY` | generated | Key that encrypts the second-factor secrets of the staff in the database. Only the .NET backend reads it; it must have at least 24 characters or the service does not start. Losing it makes every enrolled secret unreadable, so every staff account would have to set the second factor up again |
| `STAFF_SECOND_FACTOR` | `required` | `required` makes staff accounts (Operator and Administrator) use a second factor to sign in: one that has none is asked to set it up. `off` is for development and tests only; an account that already set it up still needs it |
| `BREACHED_PASSWORD_CHECK` | `on` | `on` refuses at registration a password that appears in a known breach, asking Have I Been Pwned with the first five characters of its digest; `off` makes no outbound call ([ADR-0040](../adr/0040-breached-password-check.md)) |
| `CSP_MODE` | `enforce` | How the edge sends the Content-Security-Policy: `enforce` or `report-only` ([ADR-0041](../adr/0041-content-security-policy-enforced.md)) |
| `ACCESS_TOKEN_MINUTES` | `15` | Access token lifetime in minutes (.NET backend) |
| `REFRESH_TOKEN_DAYS` | `7` | Refresh token lifetime in days, also the `Max-Age` of its cookie (.NET backend) |
| `APP_PUBLIC_URL` | `http://localhost:8080` | Public shop URL. The .NET backend marks the session cookie `Secure` when it is `https` |
| `EDGE_PROXY_SECRET` | empty | Secret, at least 32 characters. Set it only behind a proxy that is not nginx and sends it in `X-Edge-Secret`: the .NET API then refuses what lacks it and does the work of the edge ([ADR-0048](../adr/0048-the-api-behind-a-proxy-that-is-not-nginx.md)) |
| `API_ORIGIN` | empty | Read by Vercel, not by the application: where `vercel.json` forwards the API |
| `SHOP_URL` | empty | A variable of the GitHub repository, not of the application: the address the `uptime` workflow checks |
| `JOBS_ENABLED` | `true` | `false` stops this instance from running the background jobs (the other replicas keep running them) |
| `JOB_EXPIRE_SECONDS` | `60` | Seconds between runs of the payment and reservation expiry in the .NET API (10 to 3600) |
| `JOB_PURGE_HOURS` | `24` | Hours between runs of the data purges and of the orphan proof sweep in the .NET API (1 to 168) |
| `JOB_RECONCILE_HOURS` | `24` | Hours between reconciliations of amounts and inventory (1 to 168) |
| `TRUSTED_PROXY_CONF` | `./docker/nginx/trusted-proxy-none.conf` | nginx file that names the TLS terminator to trust for the client address and protocol ([runbook](runbook.md#behind-a-tls-terminator)) |
| `CART_CREATIONS_PER_HOUR` | `60` | Carts that visitors of one address may open per hour, shared by the replicas of the .NET API (1 to 10 000) |
| `CATALOGUE_CACHE_SECONDS` | `15` | Seconds that each instance of the API keeps the public reads of the catalogue; `0` turns the cache off (0 to 300) |
| `CASH_ORDERS_PER_ADDRESS_PER_DAY` | `10` | Cash orders that one address may try per day, refused ones included, shared by the replicas (1 to 10 000). Each person also has at most `MaxOpenCashOrders` unpaid ones |
| `PAYMENT_PROOFS_DIR` | `/data/payment-proofs` | Private directory for proofs (named volume): the .NET backend stores, serves and sweeps them |
| `PAYMENT_PROOFS_S3_ENDPOINT` | empty | S3-compatible storage for proofs instead of the directory ([ADR-0046](../adr/0046-payment-proofs-in-s3-compatible-storage.md)). Supabase: `https://<project_ref>.storage.supabase.co/storage/v1/s3`. `https` outside the machine itself |
| `PAYMENT_PROOFS_S3_REGION` | empty | Region of the storage, as its S3 settings page shows it |
| `PAYMENT_PROOFS_S3_BUCKET` | empty | A private bucket used by this environment only |
| `PAYMENT_PROOFS_S3_ACCESS_KEY_ID` | empty | Secret. Access key of the storage |
| `PAYMENT_PROOFS_S3_SECRET_ACCESS_KEY` | empty | Secret. The five `PAYMENT_PROOFS_S3_*` values go together: with only some, the API does not start |
| `PRODUCT_IMAGES_DIR` | `/data/product-images` | Directory for the product photos (named volume) ([ADR-0052](../adr/0052-product-photos.md)) |
| `PRODUCT_IMAGES_S3_ENDPOINT`, `_REGION`, `_BUCKET`, `_ACCESS_KEY_ID`, `_SECRET_ACCESS_KEY` | empty | The photos in an S3-compatible bucket instead, apart from the one of the proofs. The five go together; the keys are secrets. A disk does not survive a restart on Azure Container Apps |
| `PRODUCT_IMAGE_MAX_BYTES` | `1572864` | Largest size of one of the three files of a photo; it can only lower the limit |
| `PRODUCT_VIDEO_MAX_BYTES` | `20971520` | Largest size of a product video; it can only lower the limit. The videos are stored with the photos ([ADR-0053](../adr/0053-product-videos-and-gallery.md)) |
| `MAIL_SMTP_HOST` | empty | Mail server for the notices ([ADR-0050](../adr/0050-notices-through-an-outbox.md)). Empty, the notices are discarded |
| `MAIL_SMTP_PORT` | `587` | Port, with STARTTLS |
| `MAIL_SMTP_USER`, `MAIL_SMTP_PASSWORD` | empty | Secrets. Both or neither |
| `MAIL_FROM` | empty | Sender. Required with a mail server, and so is `APP_PUBLIC_URL`, which builds the links of the mails |
| `MAIL_PICKUP_DIR` | empty | Development only: writes each mail to a file of this directory instead of sending it |
| `JOB_MAIL_SECONDS` | `30` | How often the pending notices are sent (5 to 3600) |
| `PAYMENT_PROOF_MAX_BYTES` | `5242880` | Maximum proof size (5 MB), read by the .NET backend; it can only lower the 5 MB of the column |
| `CARD_PAYMENTS_ENABLED` | `false` | Offers the card (ADR-0042). The .NET backend does not start if it is `true` without a complete provider |
| `CARD_PAYMENTS_PROVIDER` | blank | `Simulator` (charges nothing) or `Recurrente` |
| `RECURRENTE_SECRET_KEY` | blank | `sk_test_…`. A live key is refused until the adapter has been checked against the provider. Keep it when the card is turned off, so that open payments are still checked |
| `CARD_RECONCILE_SECONDS` | `300` | How often the card payments that are not confirmed are asked to the provider, from 30 to 3600. `JOBS_ENABLED=false` stops it in that instance |
| `RECURRENTE_WEBHOOK_SECRET` | blank | `whsec_…` of the endpoint registered for `/webhooks/recurrente`. Required with `Recurrente`; keep it when the card is turned off, so that open payments are still confirmed |
| `RECURRENTE_BASE_URL` | `https://app.recurrente.com/api` | An https address |
| `SEED_DEMO_DATA` | `true` locally | Creates the demo accounts when the migrator finishes; `false` when unset, and never set it in production. The three passwords below become mandatory when it is `true` |
| `SEED_ADMIN_PASSWORD` | generated | Password of `admin@shopcart.test`. `npm run up` writes it to the local `.env`; the repository never has it and the database only keeps its hash |
| `SEED_OPERATOR_PASSWORD` | generated | Password of `operator@shopcart.test`, generated the same way |
| `SEED_CUSTOMER_PASSWORD` | generated | Password of the customer accounts (both customers and the synthetic ones share it), generated the same way |
| `EDGE_PORT` | `8080` | Port published by nginx on the host |
| `VITE_API_BASE_URL` | `/api/v1` | Frontend API base (public, build time) |

Rate-limit variables per policy group are added with the rate-limit module (Stage 5) and documented here.

## Business configuration (database table `Configuration`)

| Key | Seed value | Meaning |
|---|---|---|
| `ReservationMinutes` | `15` | Checkout reservation window |
| `DepositReservationHours` | `24` | Maximum deposit window |
| `MinDepositHours` | `2` | Below this the deposit is not offered |
| `RejectionGraceHours` | `12` | Extra time after a rejection |
| `MaxDepositAttempts` | `3` | Proof attempts per order |
| `MaxDeliveryDaysAhead` | `60` | Days after the earliest possible date for which an order is still taken (1 to 730) |
| `MaxOpenCashOrders` | `2` | Unpaid cash orders one person, by e-mail, may have at once (1 to 100) |
| `MaxCashOrderUnits` | `20` | Units that the unpaid cash orders of one person may hold together (1 to 999) |
| `MaxCashDaysAhead` | `15` | Days after the earliest possible date for which a cash order is taken (7 to 730) |
| `ClosedWeekdays` | `0` | Days of the week without deliveries or pickups, as a bit mask (Monday is bit 0); changed from the panel |
| `MaxOrdersPerDay` | `0` | Orders taken for one day at most; 0 means no limit (up to 999) |
| `AbandonedCartHours` | `24` | Inactivity before a cart counts as abandoned |
| `ShippingCost` | `25.00` | Not used: delivery is free and every order is placed with no shipping charge |
| `FreeShippingFrom` | `300.00` | Not used, for the same reason |
| `VatRate` | `12` | VAT percentage, included in prices |
| `IdempotencyKeyHours` | `24` | Retention of idempotency keys |
| `RetentionRefreshTokenDays` | `30` | Days after the last expiry of a refresh token family before it is deleted |
| `RetentionWebhookDays` | `90` | Days a received webhook is kept |
| `RetentionGuestCartDays` | `30` | Days without activity before a guest cart is deleted |
| `RetentionReservationDays` | `90` | Days a released or expired reservation without an order is kept |
| `RetentionGuestAccountDays` | `30` | Days before a guest account that never bought is deleted. Not seeded: add the row to change it |
| `RetentionDdlHistoryDays` | `365` | Days the DDL history is kept |

The retention keys are read by the `VW_Purge_*` views, which the .NET purge jobs delete from, against the clock of the database: a missing, non-numeric, zero or negative value uses the default. They are inserted by the seed `S0006` and never overwritten, so changing one in the table survives a new run. `RetentionDdlHistoryDays` is still seeded and no longer read: the history of schema changes is kept.
