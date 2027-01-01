# ShopCart documentation

All documents are British English. The only Spanish files are the root `README.md` and the original inputs in `design/source/`. See [ADR-0024](adr/0024-language-and-spelling-conventions.md).

## Start here

| Document | Purpose |
|---|---|
| [progress/STATUS.md](progress/STATUS.md) | Where the project is right now |
| [progress/ROADMAP.md](progress/ROADMAP.md) | Phases done and pending, in order |
| [glossary.md](glossary.md) | Spanish design terms ↔ British English code |
| [adr/README.md](adr/README.md) | The architecture decision records |

## Architecture

| Document | Purpose |
|---|---|
| [01-system-overview](architecture/01-system-overview.md) | Context, concerns and their mechanisms, quality targets |
| [02-hld](architecture/02-hld.md) | Components and the checkout, deposit and card sequences |
| [03-backend-lld](architecture/03-backend-lld.md) | The two backends: structure, data access, jobs, errors |
| [04-state-machines](architecture/04-state-machines.md) | Order and payment states and transitions |
| [05-security](architecture/05-security.md) | Authentication, authorisation, uploads, webhooks, secrets |
| [06-frontend-lld](architecture/06-frontend-lld.md) | Frontend structure, state, screens |
| [security/threat-model](security/threat-model.md) | What can go wrong in each critical flow, what stops it and the open gaps |
| [security/asvs-l2-checklist](security/asvs-l2-checklist.md) | Status against OWASP ASVS level 2, by chapter |
| [c4/](architecture/c4/context.md) | C4 context, containers and components (Mermaid) |

## Database

| Document | Purpose |
|---|---|
| [er-diagram](database/er-diagram.md) | Entity-relationship diagram and migration order |
| [naming-standard](database/naming-standard.md) | Naming rules for every object |
| [versioning](database/versioning.md) | Migrations, objects, seeds, runner, drift detection |
| [migration-register](database/migration-register.md) | Controlled register of every migration: content, checksum, risk, rollback, tests, approval |
| [stored-procedure-catalogue](database/stored-procedure-catalogue.md) | Every procedure, view and function |
| [money-handling](database/money-handling.md) | Half-even policy, formulas, worked example |

## API, payments, quality, operations

| Document | Purpose |
|---|---|
| [api/conventions](api/conventions.md) | Errors, idempotency, pagination, money as strings |
| [api/openapi/openapi.yaml](api/openapi/openapi.yaml) | The contract (source of truth) |
| [api/postman](api/postman/README.md) | Postman collection that verifies the delivery: 38 requests, 66 assertions, in English and Spanish |
| [payments/overview](payments/overview.md) | Payment methods and flows |
| [payments/bank-deposit](payments/bank-deposit.md) | Deposit flow, proofs, review |
| [payments/recurrente](payments/recurrente.md) | Card payments through Recurrente |
| [payments/availability-rule](payments/availability-rule.md) | When each method is offered |
| [quality/acceptance-criteria-map](quality/acceptance-criteria-map.md) | Each acceptance criterion of the brief, what enforces it and the test that proves it |
| [quality/test-strategy](quality/test-strategy.md) | Test types and scenarios |
| [quality/technical-debt](quality/technical-debt.md) | Current and coming debt, security review and next steps |
| [quality/sql-testing-tsqlt](quality/sql-testing-tsqlt.md) | tSQLt layers, rules and cases |
| [quality/definition-of-done](quality/definition-of-done.md) | When work counts as done |
| [quality/ci-pipeline](quality/ci-pipeline.md) | CI jobs and gates |
| [quality/technical-audit-stage-2](quality/technical-audit-stage-2.md) | Dated audit of November 2026, kept as a record; the current debt is in the register below |
| [operations/runbook](operations/runbook.md) | Running, resetting and troubleshooting |
| [operations/environment-windows-linux](operations/environment-windows-linux.md) | Windows and Linux setup |
| [operations/deployment-free-tier](operations/deployment-free-tier.md) | Deploying on the free tiers of Vercel, Azure and Supabase |
| [operations/configuration-reference](operations/configuration-reference.md) | Every environment variable |
| [operations/performance](operations/performance.md) | Database figures at 50,000 orders, what was changed and rejected, and how to repeat it |
| [operations/baseline-measurements](operations/baseline-measurements.md) | API latency, bundle size and Lighthouse before the move to .NET, and how to repeat them |
| [operations/test-accounts](operations/test-accounts.md) | Test accounts and how their passwords are generated |
| [operations/demo-data](operations/demo-data.md) | The demo shop: catalogue, stock, coupons and bank accounts, and how to see each coupon message |
| [operations/branch-protection-and-sonarcloud](operations/branch-protection-and-sonarcloud.md) | Ruleset for `main` and SonarCloud setup |

## Original inputs (read-only)

- `design/source/DISENO_SHOPCART_v3.md`: consolidated design, in Spanish.
- `design/source/TechChallenge360-RetoShopCart-Enunciado.pdf`: the original brief.
