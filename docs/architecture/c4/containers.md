# C4 · Containers

```mermaid
flowchart TB
  browser["Browser<br/>React 18 SPA"]
  subgraph compose["Docker Compose"]
    nginx["nginx edge<br/>limit_req, security headers, routing"]
    frontend["frontend<br/>static files (nginx-unprivileged)"]
    api["dotnet-api<br/>ASP.NET Core"]
    migrate["db-migrate<br/>runner V/R/S"]
    db[("db<br/>SQL Server 2022")]
    proofs[("payment-proofs volume")]
  end

  browser -->|HTTPS| nginx
  nginx -->|/| frontend
  nginx -->|/api, /webhooks, /health, /sitemap.xml| api
  api -->|SQL| db
  api -->|stores and serves proofs| proofs
  migrate -->|migrations, objects, seeds| db
```

Compose profiles: default (`db`, `db-migrate`, `proofs-init`, `dotnet-api`, `frontend`, `nginx`), `quality` (SonarQube) and `observability` (OpenTelemetry collector).
