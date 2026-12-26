# C4 · Containers

```mermaid
flowchart TB
  browser["Browser<br/>React 18 SPA"]
  subgraph compose["Docker Compose"]
    nginx["nginx edge<br/>limit_req, security headers, routing"]
    frontend["frontend<br/>static files (nginx-unprivileged)"]
    backend["backend<br/>Node 26 + Express"]
    api["dotnet-api<br/>ASP.NET Core"]
    migrate["db-migrate<br/>runner V/R/S"]
    db[("db<br/>SQL Server 2022")]
    proofs[("payment-proofs volume")]
  end

  browser -->|HTTPS| nginx
  nginx -->|/| frontend
  nginx -->|/api, /webhooks, /health| backend
  backend -->|typed stored procedures| db
  nginx -->|migrated routes| api
  api -->|SQL| db
  api -->|stores and serves proofs| proofs
  backend -->|sweeps orphan proofs| proofs
  migrate -->|migrations, objects, seeds| db
```

Compose profiles: default (`db`, `db-migrate`, `proofs-init`, `backend`, `dotnet-api`, `frontend`, `nginx`), `payments-sandbox` (Recurrente simulator), `quality` (SonarQube) and `observability` (OpenTelemetry collector).
