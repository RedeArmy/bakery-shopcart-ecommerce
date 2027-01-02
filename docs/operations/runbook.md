# Runbook

## Start and stop

```bash
npm install
npm run up
npm run logs
npm run down
```

`npm run up` creates `.env` from `.env.example` with generated local secrets when it is missing, builds the images and waits until the services are healthy. The stack is published at `http://localhost:8080` (`EDGE_PORT`).

Default services: `db` (SQL Server 2022), `db-migrate` (the migrator: applies the pending migrations and seeds, and aligns the application login; it exits when done), `dotnet-api`, `frontend` and `nginx`. Optional profiles:

```bash
docker compose --profile quality up -d
docker compose --profile observability up -d
```

## Health checks

| Probe | Meaning |
|---|---|
| `GET /health/live` | The process answers; it does not check dependencies |
| `GET /health/ready` | The database is reachable and the schema is at least the version the .NET API needs. Answers 503 otherwise |

The .NET API answers the same two paths. Its `ready` runs `SELECT 1` with a limit of 2 seconds and answers `ok` or `unavailable` with 200 or 503; it does not check the schema version. Its container health check uses `live`, so a database outage takes the replica out of rotation without restarting it.

## Reset everything

```bash
docker compose down --volumes
npm run up
```

This deletes the SQL Server data and the payment proofs volumes.

## Common problems

| Symptom | Cause and fix |
|---|---|
| `db` never becomes healthy | Not enough memory. Give Docker Desktop at least 4 GB and keep `MSSQL_MEMORY_LIMIT_MB` at 2048 or higher |
| `db-migrate` fails on the password | `MSSQL_SA_PASSWORD` must have at least eight characters with upper case, lower case and digits. Delete `.env` and run `npm run up` again to regenerate it |
| `db-migrate` or `db:verify` stop with `COLLATION_MISMATCH` | The database was created with another collation (a volume from before ADR-0025, or an instance default). Recreate it: `docker compose down --volumes`, then `npm run up`. The collation of existing data cannot be changed in place |
| `db-migrate` stops with `SERVER_SHUT_DOWN` | SQL Server shut itself down while the database was being created: it was still finishing the default collation change of its first start (error 3434). The container does not come back by itself and the volume is half-initialised. Run `docker compose down --volumes`, then `npm run up`. The runner waits for that change to finish and confirms it twice, so this should not happen; if it does, report it with the `db` logs |
| `db-migrate` stops with `SEED_ADMIN_PASSWORD is empty` (or the operator or customer one) | `SEED_DEMO_DATA` is `true` but the password was not generated. Run `npm run up`: it completes an older `.env` without touching its other values |
| A test account does not accept its password | The account was created with an earlier password: the seed never overwrites an existing account. Run `docker compose down --volumes` and `npm run up` to create the accounts again with the passwords in `.env` |
| `db:verify` says `does not have READ_COMMITTED_SNAPSHOT on` | The database was created or restored without the option. Run `npm run db:migrate`: it waits up to 30 seconds for the other sessions and applies it |
| `/health/ready` answers 503 with `schema: outdated` | The database is behind the code. Run `docker compose run --rm db-migrate` (or `npm run db:migrate`); the .NET API recovers on the next probe without a restart. The log line `Database schema is behind the application` carries the current and required versions |
| `/health/ready` answers 503 with `schema: unknown` | The version could not be read: the database is down or does not answer in 2 seconds, or the account lacks the grant of `V0077`. The reason is in the log of `dotnet-api` |
| The .NET API cannot log in after `.env` was regenerated | Run `docker compose run --rm db-migrate`: the migrator sets the application login to the password in `.env` on every run |
| `db-migrate` reports `MIGRATION_DRIFT` or `OBJECT_VERSION_NOT_RAISED` | A migration was edited after it was applied, or an object changed without a higher header version. Revert the edit and write a new migration, or raise the version ([versioning](../database/versioning.md)) |
| `dotnet-api` restarts | Check `docker compose logs dotnet-api`; a missing or invalid setting makes the process stop and names it |
| Checksum differences on Windows | Line endings. `.gitattributes` forces LF; run `git add --renormalize .` |
| A container is unhealthy with `Connection refused` | Alpine resolves `localhost` to IPv6 while nginx listens on IPv4. Health checks use `127.0.0.1` |
| Port 8080 in use | Change `EDGE_PORT` in `.env` |
| Card payments missing | Expected without Recurrente credentials; only bank deposit is offered ([availability rule](../payments/availability-rule.md)) |

## Vulnerability findings

The `images` job fails when an image has a high or critical vulnerability with a published fix, and the restore of .NET fails for a vulnerable NuGet package. CI also runs every Monday on `main`, so a new advisory shows without a pull request. To reproduce an image finding:

```bash
docker build --file dotnet/Dockerfile --tag shopcart-scan/dotnet .
bash tools/scripts/scan-image.sh shopcart-scan/dotnet
```

Fix it by rebuilding (`apk upgrade` takes the current patches), raising the base image or raising the package. If it cannot be fixed, record it in `.trivyignore.yaml` with a reason and an expiry date ([ADR-0039](../adr/0039-vulnerability-scans-in-ci.md)).

## Reading the log

The console of the .NET API redacts the authorization header, cookies, the Recurrente keys and signature, passwords, tokens, recovery codes and the configuration secrets, and shows `[REDACTED]` where the value was ([ADR-0038](../adr/0038-log-redaction-in-the-dotnet-backend.md)). If you see `[REDACTED]` where you expected a harmless value, a name on the list matched it: it is the safe side of a false positive.

The .NET API writes `info: Category[event]` followed by the message, and one line per request when it ends: `GET /api/v1/orders/track answered 404 in 12 ms (user -, request …)`. It names the route as a module declared it and never the real address, so the query string (which carries customer emails in order tracking and in the searches of the panel) does not reach the log. A `5xx` is logged at `fail`, a `4xx` at `warn` and the rest at `info`; the health probes are at `debug`. The framework's own `Request starting/finished` lines are turned off because they write the full address: do not turn `Microsoft.AspNetCore.Hosting.Diagnostics` back up to `Information`. Read it with `docker compose logs dotnet-api`. The `X-Request-Id` header of a response, the `requestId` of an error body and the one of the log line are the same value.

The nginx of the edge and of the frontend drop the query string from the request and the referrer in their access logs. Their error logs keep only critical failures, because nginx quotes the whole request line there and that format cannot be changed. To investigate a `502`, `504` or `429`, read the access log of the edge: `upstream=`, `upstream_status=` and `request_time=` say what answered.

The first calls after the database starts are slow by nature (SQL Server compiles each query the first time and loads the time zone data); a few seconds there is normal, the same route staying slow is not.

## Jobs and locks

The expiry jobs, the data purges, the proof sweep and the reconciliation run inside the .NET API. Every job but the purge of idempotency keys takes a session `sp_getapplock`, so running two replicas is safe: the second one skips that turn. A request stuck `InProgress` for more than 60 seconds is considered abandoned.

| What you see | What it means |
|---|---|
| `unpaid orders expired` or `abandoned reservations released` at `info` (.NET) | Normal: unpaid orders were cancelled and stock returned |
| `The order ... could not be expired` or `The job ... failed` at `error` (.NET), repeated | That order, or the database, needs attention. The job tries again at its next turn |
| `A background job failed; it runs again on the next turn` at `error`, repeated | A job raised an error (usually the database was unreachable). The job stays scheduled; the exception is in the same entry |
| `Reconciliation found` money or inventory discrepancies at `error` | Money or stock does not add up. Read `GET /admin/system/reconciliation` and the audit log entry of module `Reconciliation` before anything else |
| Reservations never expire | `JOBS_ENABLED=false`, or the process cannot reach the database. Restart the .NET API with the jobs on: it runs them 5 seconds after starting |

To stop the jobs of one instance (for example while restoring a backup) set `JOBS_ENABLED=false` and restart it; the other replicas keep running them.

## Database operations

Run these in `sqlcmd` or any client connected to the `ShopCart` database as an administrator. The performance figures behind them are in [performance](performance.md).

### Azure SQL Database

The migrator recognises it by itself ([ADR-0047](../adr/0047-azure-sql-database-in-the-migrator.md)).

1. In the portal, create the database with the free offer, the behaviour at its limit set to pause until next month, and the collation `Latin1_General_100_CI_AS_SC` (it cannot be changed later).
2. In the firewall of the server, allow the address you migrate from and whatever runs the API.
3. Set the values in the shell that runs the migrator, so that they win over the local `.env`. `SEED_DEMO_DATA` must be `false`: the local `.env` sets it to `true` and would create the demo accounts with their local passwords. `DB_APP_PASSWORD` must meet the password policy of Azure.

```powershell
$env:MIGRATION_HOST = '<server>.database.windows.net'
$env:MIGRATION_PORT = '1433'
$env:MIGRATION_USER = '<server administrator>'
$env:MIGRATION_PASSWORD = Read-Host 'Administrator password'
$env:DB_APP_PASSWORD = Read-Host 'Application account password'
$env:DB_NAME = '<database>'
$env:DB_TRUST_SERVER_CERTIFICATE = 'false'
$env:SEED_DEMO_DATA = 'false'
npm run db:migrate
```

4. Close that shell, so the passwords do not stay in it.

A paused database takes about a minute to resume; the migrator retries until it does. Without demo data there is no administrator: register an account in the shop and give it the role, then sign in again.

```sql
UPDATE dbo.Users SET IDRole = (SELECT IDRole FROM dbo.Roles WHERE Name = N'Administrator') WHERE Email = N'<email>';
```

### Backups and recovery

A new database starts in the `FULL` recovery model, and a `FULL` database whose transaction log is never backed up never truncates it: the log grows until the disk is full. Pick one on purpose.

| Environment | What to do |
|---|---|
| Local and demonstration | `ALTER DATABASE ShopCart SET RECOVERY SIMPLE;` The log truncates by itself; you can restore only to the last full backup |
| Production | Keep `FULL`. Full backup every day, differential every few hours, log backup every 15 minutes. Test a restore every month on another server |

After any restore, run `docker compose run --rm db-migrate` (it applies what the restored copy lacks and realigns the application login) and then `npm run db:verify`. Both are idempotent.

### Backups of a deployment on free tiers

Three things have to survive, and Azure only takes care of part of the first.

| What | How | How far back |
|---|---|---|
| Database | Point-in-time restore of Azure, automatic | Seven days, in the same region; no long-term backup on the free offer |
| Database, older or outside Azure | An export that you keep, at least monthly | Whatever you keep |
| Payment proofs | `--copy-proofs`, at least weekly | Every file ever copied |
| `MFA_ENCRYPTION_KEY`, `JWT_REFRESH_PEPPER`, `JWT_ACCESS_SECRET` | In a password manager, the day you create them | Without the first two a restored database loses every second factor and session |

The export uses [SqlPackage](https://learn.microsoft.com/sql/tools/sqlpackage/sqlpackage-export), which this repository does not install; it has not been tried here. An export of a database in use may not be consistent, so run it when nobody is buying.

```powershell
$password = Read-Host 'Administrator password'
SqlPackage /Action:Export /SourceServerName:<server>.database.windows.net /SourceDatabaseName:<database> /SourceUser:<administrator> /SourcePassword:$password /TargetFile:shopcart.bacpac
```

To copy the proofs, set the five `PAYMENT_PROOFS_S3_*` values in a shell and run the command from the root of the repository. It adds what the folder lacks and never deletes. Close the shell afterwards.

```powershell
dotnet run --project dotnet/src/ShopCart.Host --no-launch-profile -- --copy-proofs C:\backups\shopcart-proofs
```

The export and the copy hold personal and bank data: keep them on an encrypted disk, out of any shared or synchronised folder.

**Restore drill**, after the first deployment and then every quarter: restore the database to a new one from the portal, point the migrator at it and run `npm run db:verify`, count the orders, open a copied proof, then delete the new database. Write down how long it took: that, not this table, is the recovery time.

## Watching the deployment

The workflow `uptime` checks the shop when the repository variable `SHOP_URL` holds its address, for example `https://<project>.vercel.app`: the web every hour, the API and the database once a day. A failure arrives as the e-mail GitHub sends for a failed workflow. Run it by hand from the Actions tab after setting the variable.

Do not point another monitor at the API. Every visit wakes it, its jobs wake the database, and the database stays on for at least 15 minutes: a check every few minutes uses up the free month in a few days.

Errors of the browser are in the log of the API, under `ShopCart.Browser.Errors`; anyone can send one, so treat the text as a claim and not as a fact.

### Maintenance

Automatic statistics are on. The rest is manual on purpose; nothing here runs by itself.

| Task | When | How |
|---|---|---|
| Rebuild fragmented indexes | Weekly | List them with the query below, then `ALTER INDEX <name> ON dbo.<table> REORGANIZE;` (`REBUILD` above 30 % where the edition allows `ONLINE = ON`) |
| Refresh statistics of the big tables | Monthly, and after a bulk load | `UPDATE STATISTICS dbo.Orders WITH FULLSCAN;` for `Orders`, `OrderLines`, `AuditLog`, `RefreshTokens`, `InventoryMovements` |
| Check the data pages | Monthly | `DBCC CHECKDB (ShopCart) WITH NO_INFOMSGS;` |

```sql
SELECT OBJECT_NAME(ips.object_id) AS table_name, i.name AS index_name, CAST(ips.avg_fragmentation_in_percent AS DECIMAL(5,1)) AS fragmentation
FROM sys.dm_db_index_physical_stats(DB_ID(), NULL, NULL, NULL, 'LIMITED') AS ips
JOIN sys.indexes AS i ON i.object_id = ips.object_id AND i.index_id = ips.index_id
WHERE ips.page_count >= 1000 AND ips.avg_fragmentation_in_percent > 30
ORDER BY fragmentation DESC;
```

### Reset the second factor of an account

When someone loses the phone and the recovery codes, the application cannot reset the factor: the application login has no `DELETE` on the second-factor tables (V0039). The person who runs the database does it with a login that owns them, then the account sets the factor up again at its next sign-in. Replace the e-mail and keep a record of who asked and how they were identified.

```sql
DECLARE @IDUser INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'person@example.com' AND IsGuest = 0);
BEGIN TRANSACTION;
DELETE FROM dbo.RecoveryCodes WHERE IDUser = @IDUser;
DELETE FROM dbo.UserSecondFactors WHERE IDUser = @IDUser;
-- Cierra las sesiones abiertas de la cuenta y deja constancia en la bitácora
UPDATE dbo.RefreshTokens SET RevokedAt = SYSUTCDATETIME() WHERE IDUser = @IDUser AND RevokedAt IS NULL;
INSERT INTO dbo.AuditLog (Module, EntityName, EntityKey, Action, NewValue)
VALUES (N'Users', N'UserSecondFactor', CAST(@IDUser AS NVARCHAR(40)), N'Deactivate', N'{"Confirmed":false}');
COMMIT;
```

### Ownership of the proofs volume

`proofs-init` runs before the .NET API and gives the volume to the user of the .NET image (1654), including the files stored before the upload moved there. A backup restored into the volume needs the same owner: start the stack again, or run `docker compose run --rm proofs-init`.

### Payment proofs in Supabase Storage

1. Create a project that holds nothing but the proofs, and in it a bucket that is **not** public.
2. In the storage settings, turn on the S3 connection and create an access key. Note the endpoint and the region shown there.
3. Set the five `PAYMENT_PROOFS_S3_*` values ([reference](configuration-reference.md)) as secrets of the deployment and restart the API.
4. Upload a proof from a test order, open it from the panel and check that the object appears in the bucket.

One bucket serves one environment: the orphan sweep of another environment would remove its files. The free plan takes no backups of the files, and a project without activity for a week is paused: uploads and downloads fail until it is resumed. To move a deployment from the volume to a bucket, copy the files first, keeping each name.

### Orphan payment proofs

The job `OrphanProofSweep` removes the stored files that no payment uses (ADR-0018). If it logs that there are too many, it has removed nothing: check that the database is the one that matches the proofs volume or bucket (for example after restoring a backup) before touching any file.

### Data retention

The purge jobs of the .NET API (daily) delete in batches, so they never hold a lock for long, and log how many rows they removed. The periods are rows of `Configuration` ([reference](configuration-reference.md)), applied by the `VW_Purge_*` views with the clock of the database; a value that is missing, not a number or below 1 falls back to the default.

| What is deleted | Default | Rule |
|---|---|---|
| Idempotency keys | 24 h (`IdempotencyKeyHours`) | Past their expiry, including the ones abandoned in progress |
| Refresh tokens | 30 days (`RetentionRefreshTokenDays`) | A whole family, once its last token expired that long ago. Never part of a family: a token still valid keeps its family and the reuse detection |
| Received webhooks | 90 days (`RetentionWebhookDays`) | |
| Guest carts | 30 days (`RetentionGuestCartDays`) | Without activity; the carts of customers are never purged |
| Reservations | 90 days (`RetentionReservationDays`) | Released or expired and never linked to an order |
| Guest accounts | 30 days (`RetentionGuestAccountDays`) | Without orders, a standing or recent reservation, a live session or a recently used cart, with their addresses, carts and abandoned reservations |

Not purged, by design: the history of schema changes (the application account cannot delete it), the audit log, the inventory ledger, the financial ledger and the status histories are append-only. Archiving them is a business decision; do it by date range into another database, never with `DELETE` (the triggers refuse it).

### Job metrics

The meter `ShopCart` is exported with the other metrics when a collector is configured.

| Metric | Tags | What it says |
|---|---|---|
| `shopcart.job.runs` | `job`, `outcome` | Runs of each background job, `succeeded` or `failed`. A run that did nothing because another replica held the lock counts as succeeded |
| `shopcart.job.duration` | `job`, `outcome` | Seconds each run took |
| `shopcart.job.failed_items` | `job` | What a run could not do without failing: an order not cancelled, a charge not reconciled, orphan proofs kept because there were too many |
| `shopcart.purge.deleted` | `data` | Rows or files the purges removed |

A job with no successful run for longer than its period is the thing to alert on.

### Isolation, blocking and deadlocks

The database runs with `READ_COMMITTED_SNAPSHOT`: a reader sees the last committed version of a row and never waits for a writer. Writers still wait for each other, and every procedure that decides on data takes `UPDLOCK` first. `npm run db:verify` fails if the option is off.

```sql
-- Who is waiting for whom right now
SELECT r.session_id, r.blocking_session_id, r.wait_type, r.wait_time, LEFT(t.text, 120) AS statement
FROM sys.dm_exec_requests AS r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) AS t
WHERE r.blocking_session_id <> 0;
```

```sql
-- The last deadlocks, with their graphs (the system_health session records them without any setup)
SELECT TOP (10) n.x.value('(@timestamp)[1]', 'datetime2') AS occurred_at, n.x.query('.') AS graph
FROM (SELECT CAST(st.target_data AS XML) AS d FROM sys.dm_xe_session_targets AS st
      JOIN sys.dm_xe_sessions AS s ON s.address = st.event_session_address
      WHERE s.name = N'system_health' AND st.target_name = N'ring_buffer') AS t
CROSS APPLY t.d.nodes('RingBufferTarget/event[@name="xml_deadlock_report"]') AS n(x)
ORDER BY occurred_at DESC;
```

A deadlock victim is retried by the .NET API (the retry strategy of EF Core), and answers 503 `SERVICE_BUSY` if it cannot, so one deadlock in the log is normal and a stream of them is a defect to report with its graph.

Row versions live in `tempdb`. Watch them if a transaction stays open for a long time:

```sql
SELECT CAST(SUM(version_store_reserved_page_count) * 8 / 1024.0 AS DECIMAL(18,1)) AS version_store_mb
FROM tempdb.sys.dm_db_file_space_usage;
SELECT COUNT(*) AS open_snapshot_transactions FROM sys.dm_tran_active_snapshot_database_transactions;
```

### Slow queries

Query Store is on and keeps the plans and the runtime of every query. To find what costs the most:

```sql
SELECT TOP (10) q.query_id, SUM(rs.count_executions) AS executions,
       CAST(SUM(rs.avg_duration * rs.count_executions) / 1000.0 AS DECIMAL(18,1)) AS total_ms, LEFT(qt.query_sql_text, 100) AS statement
FROM sys.query_store_query AS q
JOIN sys.query_store_query_text AS qt ON qt.query_text_id = q.query_text_id
JOIN sys.query_store_plan AS p ON p.query_id = q.query_id
JOIN sys.query_store_runtime_stats AS rs ON rs.plan_id = p.plan_id
GROUP BY q.query_id, qt.query_sql_text
ORDER BY total_ms DESC;
```

After a change to a list or a report, check its plan and its logical reads at volume, as [performance](performance.md) describes.

### Growth

The biggest tables at 50,000 orders are `RefreshTokens` and `AuditLog`. Size per table:

```sql
SELECT TOP (10) OBJECT_NAME(object_id) AS table_name, SUM(row_count) AS rows, CAST(SUM(used_page_count) * 8 / 1024.0 AS DECIMAL(18,1)) AS used_mb
FROM sys.dm_db_partition_stats
WHERE index_id IN (0, 1) AND OBJECTPROPERTY(object_id, 'IsUserTable') = 1
GROUP BY object_id ORDER BY used_mb DESC;
```

## Rotating the access token key

The access token is signed with `JWT_ACCESS_SECRET` and its header carries a `kid`, the id of that key (eight characters derived from it). Both backends accept a second key, `JWT_ACCESS_SECRET_PREVIOUS`, that only verifies. Rotating moves the current key there, so nobody is signed out. Do it on a schedule and whenever the secret may have leaked.

1. Generate a new secret of at least 24 characters. Keep it out of the shell history, for example with `node -e "console.log(require('crypto').randomBytes(32).toString('base64url'))"`.
2. Set `JWT_ACCESS_SECRET_PREVIOUS` to the **old** value of `JWT_ACCESS_SECRET`, and `JWT_ACCESS_SECRET` to the new one. Both services (`backend` and `dotnet-api`) must get the same pair.
3. Restart both services. The .NET API signs with the new key from now on; tokens signed with the old key keep working until they expire.
4. Wait longer than `ACCESS_TOKEN_MINUTES` (15 by default) and empty `JWT_ACCESS_SECRET_PREVIOUS`. Restart both services again. The old key no longer verifies anything.

If the old key leaked, do not wait: leave `JWT_ACCESS_SECRET_PREVIOUS` empty in step 2. Every access token is refused at once and the browsers renew them from their refresh cookie, so people do not sign in again, but a token an attacker holds stops working.

A service that gets a previous key shorter than 24 characters, or equal to the current one, does not start. The refresh token does not change: it is not signed, only hashed with `JWT_REFRESH_PEPPER`.

## Reading and enforcing the content policy

The edge enforces a `Content-Security-Policy` ([ADR-0041](../adr/0041-content-security-policy-enforced.md)): browsers block what it does not allow and report it to the .NET API, which logs one warning per violation under the category `ShopCart.Security.CspReports`.

Reading the reports:

```powershell
docker compose logs dotnet-api | Select-String "CSP violation"
```

Each line gives the disposition, the directive, what was blocked and the page: `CSP violation (enforce): img-src blocked https://cdn.example/a.png on https://shop.example/catalogue`.

| What you see | What it means |
|---|---|
| `blocked` is `chrome-extension:`, `moz-extension:` or `safari-extension:` | A browser extension of the visitor. Noise: ignore it |
| `inline` or `eval` for `script-src` | Code in the page that is not from the bundle. Find where it comes from; a real one is a defect, or an injection |
| An HTTPS address for `img-src` | Allowed by the policy. It only appears if the policy is narrowed |
| `font-src` or `style-src` for a `data:` address | The policy needs that source. Add it to the policy and to the nginx test |
| A directive the policy does not list (`frame-src`, `media-src`) | It falls back to `default-src`. Decide whether the page needs it and add the directive |

If something legitimate is blocked, switch to report-only while it is fixed; nothing is rebuilt:

```powershell
$env:CSP_MODE = 'report-only'; docker compose up -d nginx
```

Set `CSP_MODE=report-only` in `.env` to keep it that way, and remove it to enforce again. After the first deployment, read the reports during the first week: until then the policy has only been exercised by the browser tests.

### Behind a TLS terminator

Tell nginx which address to trust, or every visitor shares the address of the terminator and one rate limit for the whole shop. Copy `docker/nginx/trusted-proxy.example.conf`, write the address or network of the terminator in both of its lines, set `TRUSTED_PROXY_CONF` to the copy and restart `nginx`. Never trust a network that a client can connect from, and do not publish the port of nginx to the internet beside the terminator. To check it, sign in with a wrong password from two networks: each has its own limit, and the access log shows two addresses.

The TLS terminator in front of this nginx must send `X-Forwarded-Proto: https`; nginx then adds `Strict-Transport-Security: max-age=31536000`. Without that header nothing is sent, as on a local stack over plain HTTP. `includeSubDomains` and `preload` are left out: they bind the whole domain and are hard to undo, so add them in the terminator only once every subdomain serves HTTPS.

## Reconciliation

`VW_Reconciliation_Amounts` and `VW_Inventory_Reconciliation` must return zero rows. A daily job records any difference in the audit log; investigate it before anything else.

## Releasing

Tag with SemVer, build the images with the same tag, and keep `info.version` in the OpenAPI document aligned. Rollbacks are forward-only: ship a compensating migration.

Deploy `edge` with the .NET API, for example with `docker compose up -d --build`. The nginx routes live in its image, so a new backend behind an old edge does not receive the routes that the old edge sends elsewhere.

## Notices that do not arrive

The notices wait in `dbo.Outbox` ([ADR-0050](../adr/0050-notices-through-an-outbox.md)). `LastError` says why one is not sent: `NotConfigured` means there is no `MAIL_SMTP_HOST`; any other value is the type of the failure, and the log of the API has the same. After five attempts a notice is left alone; to try it again once the cause is fixed, an operator of the database sets `Attempts = 0` and `DueAt = SYSUTCDATETIME()` on it.

```sql
SELECT Kind, Attempts, LastError, CreatedAt FROM dbo.Outbox WHERE SentAt IS NULL ORDER BY IDOutbox;
```
