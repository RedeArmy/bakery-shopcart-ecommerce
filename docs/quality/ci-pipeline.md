# CI pipeline

GitHub Actions on Linux, plus one Windows job for native dependencies and checksum normalisation. The workflow is [`.github/workflows/ci.yml`](../../.github/workflows/ci.yml).

## Jobs

All of them run on every pull request, on `main` and weekly, and all are required checks of the ruleset of `main`.

| Job | Runs |
|---|---|
| `lint` | `npm run lint`: ESLint, Prettier, cspell, British spelling, README sync and figures, SQL file names |
| `typecheck` | `tsc` and `npm run api:check` (the generated client matches the contract) |
| `unit` | Vitest suites |
| `dotnet` | Build, format and every .NET test, with SQL Server |
| `architecture` | `npm run arch:check`, including the deliberate-violation self-test |
| `sql-lint`, `sql-tests` | SQL names and versions; migrate from scratch, `db:verify`, tSQLt, concurrency, coverage |
| `integration` | Express HTTP flows against SQL Server |
| `e2e` | The whole stack and the Playwright suite |
| `compose-validate`, `images` | Compose configuration; build and Trivy scan of the five images |
| `secrets`, `audit` | `gitleaks` over the history; dependency audit |
| `sonarcloud` | Analysis and quality gate |
| `windows-smoke` | Install, unit tests and `sql:lint` on Windows |

## Gates

- Any failing job blocks the merge.
- `db:verify` runs before tSQLt is installed, so the verified database never contains test code.
- A procedure that changed without raising its header `Version` fails the SQL lint.
- The SonarCloud quality gate blocks the merge. The local SonarQube profile (`quality`) is optional.

## Local equivalents

```bash
npm run lint
npm run typecheck
npm run api:check
npm test
npm run arch:check
```
