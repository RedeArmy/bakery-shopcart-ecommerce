# Deployment on free tiers

The first tests in production: the web on Vercel, the API on Azure Container Apps, the database on Azure SQL and the payment proofs in Supabase Storage ([ADR-0048](../adr/0048-the-api-behind-a-proxy-that-is-not-nginx.md)). This has not been run end to end yet: treat the first deployment as its test.

The Hobby plan of Vercel is for personal, non-commercial use: a shop that sells needs another plan.

## What you need

Accounts in Azure, Supabase and Vercel. Keep every secret in the settings of each service, never in the repository or in a chat. This command prints a random value; run it once for each of `JWT_ACCESS_SECRET`, `JWT_REFRESH_PEPPER`, `MFA_ENCRYPTION_KEY` and `EDGE_PROXY_SECRET`. Keep a copy of the first three in a password manager: without them a restored database is of little use.

```powershell
$bytes = New-Object byte[] 48; (New-Object Security.Cryptography.RNGCryptoServiceProvider).GetBytes($bytes); [Convert]::ToBase64String($bytes)
```

## 1. Database

Create it and migrate it as the [runbook](runbook.md#azure-sql-database) says. Let the API reach the server: the simplest rule, "allow Azure services and resources", also lets in anything else that runs in Azure, so the password of the application account is what protects it.

## 2. Payment proofs

Create the bucket and its S3 key as the [runbook](runbook.md#payment-proofs-in-supabase-storage) says.

## Photos and mail

- Create a second private bucket for the product photos and set the five `PRODUCT_IMAGES_S3_*` values: the disk of the container is lost at each restart.
- Take the SMTP data of a mail provider and set `MAIL_SMTP_HOST`, `MAIL_SMTP_USER`, `MAIL_SMTP_PASSWORD` and `MAIL_FROM`. Without a domain of its own most providers only deliver to the address of the account, and the rest lands in spam.

## 3. Image of the API

A push to `main` that passes every job publishes `ghcr.io/<owner>/shopcart-api`, tagged with the commit and with `latest`. The package is private the first time. Either make it public in its settings on GitHub, which cannot be undone, or give the container app a token that can read packages.

## 4. API

A container app with that image, tagged with the commit to deploy:

- Ingress: external, HTTP, target port 8080, insecure connections off.
- Scale: minimum 0, maximum 1.
- Probes: liveness on `/health/live`. Leave readiness as the platform sets it: `/health/ready` asks the database, and a probe every few seconds would keep it from pausing.
- Variables, the secrets as secrets of the app:

| Variable | Value |
|---|---|
| `DB_HOST`, `DB_PORT` | `<server>.database.windows.net`, `1433` |
| `DB_NAME`, `DB_APP_USER`, `DB_APP_PASSWORD` | The database and the account the migrator created |
| `DB_TRUST_SERVER_CERTIFICATE` | `false` |
| `JWT_ACCESS_SECRET`, `JWT_REFRESH_PEPPER`, `MFA_ENCRYPTION_KEY` | The random values |
| `EDGE_PROXY_SECRET` | The fourth random value |
| `APP_PUBLIC_URL` | `https://<project>.vercel.app` |
| `PAYMENT_PROOFS_S3_*` | The five values of the [reference](configuration-reference.md) |

The card stays off.

## 5. Web

Import the repository in Vercel, with the root directory left at the root of the repository: `vercel.json` says how to build. Set two variables for production:

| Variable | Value |
|---|---|
| `API_ORIGIN` | `https://<app>.<region>.azurecontainerapps.io`, with no final slash |
| `EDGE_PROXY_SECRET` | The same value as in the API |

A preview deployment without them serves the web but not the API.

## Check the deployment

1. `https://<project>.vercel.app/health/ready` answers `ok`. The first call can take a minute or more while the API and the database wake.
2. `https://<app>.<region>.azurecontainerapps.io/api/v1/categories` answers `403` with `DIRECT_ACCESS_REFUSED`.
3. The API sees each customer by their own address. Run the command twice, then once more from another network (for example the connection of a phone): `RateLimit-Remaining` goes down on the first network and starts again on the second. If it does not, stop: customers would share their limits.

```powershell
curl.exe -s -D - -o NUL https://<project>.vercel.app/api/v1/categories
```

4. Sign in, place an order paid by deposit and upload a proof close to 5 MB. Vercel does not document the largest body it forwards: if the upload fails, lower `PAYMENT_PROOF_MAX_BYTES` in the API.
5. Reload a page other than the home page, and search in a panel list, to see that routes and query strings arrive.

## 6. Watch and back up

Set the repository variable `SHOP_URL` to the address of the web and run the `uptime` workflow once by hand. Then follow the [backups](runbook.md#backups-of-a-deployment-on-free-tiers) and do the restore drill.

## Limits of this setup

- The API sleeps without traffic and the database pauses: the first visit is slow.
- Background jobs run only while the API runs.
- The free database has about 55 hours a month of use at its smallest size, and any request to the API, a bot included, keeps it on for at least 15 minutes. When the month is used up, the shop stops until the next one (TD-53).
- Backups of the proofs and exports of the database run by hand, and the only alerts are those of the `uptime` workflow (TD-39, TD-40).
