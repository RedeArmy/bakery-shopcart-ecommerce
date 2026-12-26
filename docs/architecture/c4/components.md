# C4 · Backend components

```mermaid
flowchart TB
  subgraph dotnet["dotnet-api (ASP.NET Core)"]
    host["ShopCart.Host<br/>composition root"]
    contexts["Contexts<br/>Audit, Branches, Cart, Catalogue, Coupons, Dashboard,<br/>Identity, Inventory, Orders, Payments, Platform, Pricing"]
    kernels["SharedKernel, PersistenceKernel, WebKernel"]
  end
  subgraph express["backend (Express)"]
    modules["modules<br/>audit (system), dashboard (export)"]
    platform["platform<br/>http, db, jobs, storage"]
  end
  host --> contexts
  contexts --> kernels
  modules --> platform
```

Contexts do not call each other: they meet through the database and through what the shared kernels offer. `Pricing` is pure code with no web or data layer. The structure of each backend is in the [low-level design](../03-backend-lld.md).
