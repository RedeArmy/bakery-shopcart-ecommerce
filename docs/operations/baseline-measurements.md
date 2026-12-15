# Baseline measurements

What the system does today, measured on 15 December 2026 on `main` at commit `3c60a3a`, before any module moves to .NET ([ADR-0032](../adr/0032-move-the-backend-to-dotnet-and-out-of-the-database.md)). The new backend is compared against these figures, flow by flow, with the same scripts. [Database performance](performance.md) covers the database alone at ten times the volume; this page covers what a client sees.

## Method

| | |
|---|---|
| Machine | Intel Core i7-7500U (2 cores, 4 threads), 24 GiB, Windows 11, Docker Desktop. The load generator runs on the same machine, so absolute numbers are pessimistic and only comparisons made on the same machine mean something |
| Database | SQL Server 2022 in Docker, migrated from scratch with the demo data (60 products, 98 variants). A new database for every run: the checkout flows create orders and the orders list grows with them |
| API under test | The Express backend started with `npx tsx backend/tests/bench/serve-without-rate-limit.ts`, in production mode on the host, without background jobs |
| Rate limiting | Off. The backend allows 5 sign-ins and 5 checkouts a minute, and the edge 300 requests a minute: with them on, the measurement would be of the limiter. The edge (nginx) is not in the path of the API figures |
| Client | `tools/scripts/baseline/measure-api.ts`: 20 warm-up iterations and then 200 measured ones per flow, one request at a time, and again with 8 clients in parallel for the reads (400 iterations). The writes always run one at a time |
| Frontend | The production build served by the nginx of the Compose stack, measured with Lighthouse 13.8.0 in Chrome, median of 3 runs per page |

Each iteration of the checkout flows is one request that is timed. Putting the item in the cart and, for `checkout.confirm`, starting the checkout happen before the timer starts, and `checkout.start` confirms its order afterwards so that no reservation stays open.

## API latency, one client at a time

Milliseconds. `req/s` is what one client achieves, not a capacity.

| Flow | p50 | p95 | p99 | max | req/s |
|---|---:|---:|---:|---:|---:|
| `health.live` | 1.81 | 2.45 | 3.45 | 5.79 | 519 |
| `catalogue.list` | 8.04 | 14.1 | 20.7 | 27.7 | 107 |
| `catalogue.search` | 7.12 | 12.9 | 13.9 | 14.6 | 128 |
| `catalogue.product` | 5.93 | 7.94 | 9.47 | 18.3 | 159 |
| `auth.me` | 5.57 | 7.76 | 9.95 | 19.4 | 170 |
| `cart.get` | 5.81 | 9.55 | 12.8 | 18.5 | 157 |
| `admin.orders.list` | 8.70 | 12.1 | 15.0 | 19.9 | 105 |
| `admin.dashboard.summary` | 5.44 | 7.74 | 9.39 | 10.5 | 176 |
| `admin.dashboard.sales` | 5.89 | 11.0 | 36.6 | 91.8 | 135 |
| `admin.dashboard.top-products` | 5.60 | 7.67 | 18.2 | 27.5 | 167 |
| `admin.audit-log` | 11.6 | 20.1 | 36.8 | 42.0 | 77 |
| `auth.login` | 54.0 | 82.0 | 96.0 | 171 | 17 |
| `cart.put-item` | 31.5 | 39.1 | 59.8 | 61.9 | 33 |
| `checkout.start` | 68.9 | 98.3 | 112 | 158 | 6 |
| `checkout.confirm` | 68.7 | 99.1 | 104 | 121 | 6 |

No request failed.

## API latency, 8 clients at a time

Only the reads run in parallel; the rows for writes repeat the one-at-a-time behaviour.

| Flow | p50 | p95 | p99 | req/s |
|---|---:|---:|---:|---:|
| `health.live` | 6.99 | 13.5 | 19.1 | 1017 |
| `catalogue.list` | 23.8 | 45.5 | 99.7 | 293 |
| `catalogue.search` | 26.3 | 48.8 | 58.4 | 281 |
| `catalogue.product` | 16.0 | 31.5 | 35.4 | 444 |
| `auth.me` | 19.8 | 38.1 | 46.9 | 361 |
| `cart.get` | 20.9 | 36.2 | 43.8 | 352 |
| `admin.orders.list` | 44.0 | 80.7 | 109 | 169 |
| `admin.dashboard.summary` | 20.7 | 40.5 | 51.9 | 349 |
| `admin.dashboard.sales` | 22.5 | 48.2 | 85.1 | 296 |
| `admin.dashboard.top-products` | 21.5 | 47.4 | 55.7 | 314 |
| `admin.audit-log` | 50.8 | 90.7 | 132 | 148 |

## Frontend bundle

`npm run build -w frontend` and then `tools/scripts/baseline/measure-bundle.ts`.

| Group | Files | Raw KiB | gzip KiB | brotli KiB |
|---|---:|---:|---:|---:|
| Loaded when the page opens | 2 | 588.6 | 183.6 | 159.6 |
| Loaded on demand | 47 | 610.6 | 189.4 | 161.4 |
| Total | 49 | 1199.3 | 373.0 | 321.0 |

The page that opens loads one script of 553 KiB (176 KiB gzip) and one style sheet of 35 KiB. The largest lazy chunk is the dashboard, 435 KiB (126 KiB gzip); the rest are under 20 KiB each. The build itself warns that a chunk is above 500 KiB.

## Lighthouse

Median of 3 runs, Lighthouse 13.8.0, against the Compose stack.

Mobile (the default: simulated slow 4G and a slowed CPU):

| Page | Perf. | Access. | Best practices | SEO | FCP s | LCP s | TBT ms | CLS | TTI s |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Home | 72 | 100 | 100 | 82 | 0.91 | 0.91 | 2002 | 0.001 | 4.99 |
| Catalogue | 55 | 100 | 100 | 82 | 0.90 | 4.92 | 1658 | 0.001 | 4.92 |
| Product | 44 | 98 | 100 | 82 | 0.91 | 4.94 | 1754 | 0.231 | 4.97 |
| Sign in | 75 | 96 | 100 | 82 | 0.91 | 0.91 | 1016 | 0.000 | 4.84 |

Desktop:

| Page | Perf. | Access. | Best practices | SEO | FCP s | LCP s | TBT ms | CLS | TTI s |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Home | 92 | 100 | 100 | 82 | 0.25 | 0.25 | 226 | 0.002 | 0.95 |
| Catalogue | 82 | 100 | 100 | 82 | 0.24 | 0.95 | 420 | 0.000 | 0.95 |
| Product | 99 | 98 | 100 | 82 | 0.26 | 0.97 | 2 | 0.000 | 0.97 |
| Sign in | 83 | 96 | 100 | 82 | 0.24 | 0.24 | 383 | 0.000 | 0.68 |

## Lighthouse findings fixed

Measured on 15 December 2026 on the New York design with these fixes, with the same method (median of 3 runs, mobile). The baseline above is the frontend of `main` before the redesign, so the two tables also carry the effect of the new design. Reading the audits of the redesigned pages before touching anything showed the real causes:

| Finding | Cause | Fix |
|---|---|---|
| The script was sent uncompressed | Neither nginx compressed anything: the application script travelled with its 430 KiB and the style sheet with 46 KiB | gzip at the edge for scripts, style sheets and SVG, not for the API (answers with session data, BREACH). 141 KiB and 9 KiB on the wire |
| Script of 553 KiB that every page downloads | The home page, which loads at once, imported the order lookup form, and with it `zod` and `react-hook-form`, which no other first screen needs | The lookup loads on demand with its place reserved. The script has 430 KiB (588.6 to 474.8 KiB with its style sheet, 183.6 to 146.0 KiB gzip) |
| Product page layout shift (CLS 0.231, 0.421 on the new design) | The loading placeholder was six lines; the page has an image and its data side by side, so the footer jumped when the product arrived | A placeholder with the shape of the page |
| SEO 82 | No meta description, and `/robots.txt` answered the single page app, which is not a valid file | A meta description and a `robots.txt` that keeps the account and staff screens out |
| Accessibility 96 to 98 | On the product page a notice used an `h3` straight under the `h1` | An `h2` |

Mobile, median of 3 runs:

| Page | Performance before | after | LCP before | after | TBT ms before | after | CLS before | after |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Home | 72 | 92 | 0.91 s | 0.78 s | 2002 | 344 | 0.001 | 0.000 |
| Catalogue | 55 | 92 | 4.92 s | 2.79 s | 1658 | 229 | 0.001 | 0.000 |
| Product | 44 | 92 | 4.94 s | 2.78 s | 1754 | 203 | 0.231 | 0.030 |
| Sign in | 75 | 90 | 0.91 s | 3.09 s | 1016 | 219 | 0.000 | 0.000 |

Accessibility, best practices and SEO are 100 on the four pages. On the desktop preset every score is 100. The sign in page shows a worse LCP than the baseline (0.91 to 3.09 s). The audit names a paragraph inside the form card as its largest element, and the time is simulated on a slow network; the cause of the difference with the baseline was not investigated.

What is left: the total blocking time is still 200 to 340 ms on a slowed phone, the work of starting the application and its router (`react-router` is the largest part of the script), and the audit still says that large scripts have no source maps, which is intended in production.

## What the numbers say

- **Reads cost 6 to 12 ms** with one client and a small catalogue, against 1.8 ms for the health check, which is the floor of the HTTP stack. The audit log is the slowest list.
- **Sign-in costs 54 ms** and is almost all hashing (Argon2): the .NET version must use the same parameters or the comparison is unfair.
- **A checkout is about 140 ms of server time** in two requests (reserve and confirm), on top of the cart. This is where the stored procedures do the most work and where the move to .NET changes the most.
- **The first byte is not the problem on the frontend; the JavaScript is.** On mobile the first paint is 0.9 s but total blocking time is 1.0 to 2.0 s, which holds the performance score between 44 and 75. The cause visible in the build is a single 553 KiB script that every page loads.
- **Two defects the audits show and this page does not investigate:** the product page shifts its layout on mobile (CLS 0.231, the limit for good is 0.1), and the sign-in and product pages score 96 and 98 for accessibility. SEO is 82 on every page.
- On mobile the catalogue and the product page paint their largest element at 4.9 s, five times the first paint: it waits for the data.

## Limits of this baseline

- The orders and the audit log are small (hundreds of rows made by the run itself), so the lists look faster than they will with real volume. The database at 50,000 orders is covered by `npm run sql:bench`; an HTTP run on that volume is not part of this baseline.
- The load generator and the server share four threads. The 8-client figures show how the service degrades, not what it can carry.
- One machine, one afternoon. Compare runs made on the same machine, back to back, and treat a difference under 20 % as noise.
- The dashboard reports are cached for 60 seconds by the current backend, so their figures are mostly cache hits. Only the first call of each report in a run reaches the database.

## Repeating the measurement

Start a throwaway database with the demo data and the API without the limiter. Run these from the repository root with the variables of `.env` loaded.

```bash
npm run sql:test:up
```

```bash
DB_HOST=127.0.0.1 DB_PORT=14333 DB_NAME=ShopCart DB_TRUST_SERVER_CERTIFICATE=true SEED_DEMO_DATA=true npm run db:migrate
```

```bash
cd backend && PORT=3100 LOG_LEVEL=silent JOBS_ENABLED=false DB_HOST=127.0.0.1 DB_PORT=14333 DB_NAME=ShopCart DB_TRUST_SERVER_CERTIFICATE=true NODE_ENV=production APP_PUBLIC_URL=http://localhost:8080 CORS_ORIGINS=http://localhost:8080 npx tsx tests/bench/serve-without-rate-limit.ts
```

Then, in another terminal:

```bash
npx tsx tools/scripts/baseline/measure-api.ts --base-url http://127.0.0.1:3100 --label express --iterations 200 --concurrency 1 --out express-c1.json
```

```bash
npx tsx tools/scripts/baseline/measure-api.ts --base-url http://127.0.0.1:3100 --label express --iterations 400 --concurrency 8 --out express-c8.json
```

The bundle and Lighthouse:

```bash
npm run build -w frontend
```

```bash
npx tsx tools/scripts/baseline/measure-bundle.ts
```

```bash
npx tsx tools/scripts/baseline/measure-lighthouse.ts --base-url http://localhost:8080 --runs 3 --preset mobile
```

`measure-api.ts` takes the base URL of the server, so the same command measures the .NET host once a module has moved. The scripts only accept local addresses (`localhost`, `127.0.0.1`, `[::1]`) because a measurement sends hundreds of requests and creates orders; `--allow-remote` is needed to point one at another server, and the cloud metadata address is never accepted. The `--out` file must be a `.json` file inside the working directory. A database that is not new gives different figures: drop it with `npm run sql:test:down` between runs.
