# 02 · High-level design

## Components

```mermaid
flowchart LR
  B[Browser<br/>React 18 + TS] -->|HTTPS| N[nginx<br/>routing, limit_req]
  N --> F[static files]
  N -->|migrated routes and webhooks| D[dotnet-api<br/>ASP.NET Core]
  N -->|the rest of /api| E[backend<br/>Express]
  D -->|EF Core and SQL| DB[(SQL Server 2022)]
  E -->|typed procedures| DB
  D --> V[(Private volume<br/>payment proofs)]
  E -->|sweeps orphans| V
  M[db-migrate<br/>runner V/R/S] --> DB
```

Jobs run inside the two API processes; `sp_getapplock` makes each one single-instance when there are several replicas. The card is offered only when the deployment turns it on ([ADR-0042](../adr/0042-card-payments-behind-a-switch-and-a-provider-port.md)).

## Checkout: confirmation and method choice

```mermaid
sequenceDiagram
  autonumber
  participant U as Customer
  participant API as API
  participant DB as SQL Server
  U->>API: GET /checkout/payment-methods?deliveryDate=
  API-->>U: methods that can be used for that date
  U->>API: POST /checkout/start (15-minute reservation)
  U->>API: POST /checkout/confirm {idReservation, idAddress, deliveryDate, method, idBankAccount} + Idempotency-Key
  API->>API: is the method available? (otherwise 422)
  API->>DB: creates the order (one transaction)
  Note over DB: Atomic transaction: Order (PendingPayment) + lines + coupon<br/>+ Payment (Pending) + reservation linked to the order + audit<br/>Refused if the lines do not add up to the order total
  DB-->>API: IDOrder, IDPayment, deadline
  API-->>U: 201 + bank details, reference = OrderNumber, deadline
```

## Bank deposit

```mermaid
sequenceDiagram
  autonumber
  participant U as Customer
  participant API as API
  participant FS as Private storage
  participant DB as SQL Server
  participant O as Operator
  U->>U: deposits into the account and notes the bank reference
  U->>API: POST /orders/:id/payment/proofs (multipart) + Idempotency-Key
  API->>API: validates size, real type (magic bytes), SHA-256
  API->>FS: saves under a uuid key
  API->>DB: registers the proof (one transaction)
  Note over DB: validates owner, status Pending, unused reference and hash<br/>Payment becomes UnderReview and the reservation stops expiring
  O->>API: GET /admin/payments/deposits?status=UnderReview
  O->>API: GET proof (authenticated stream)
  alt approves
    O->>API: POST /admin/payments/:id/approve
    API->>DB: approves and confirms (one transaction)
  else rejects
    O->>API: POST /admin/payments/:id/reject {reason}
    API->>DB: rejects (Payment Rejected, order stays PendingPayment)
    Note over U: the customer sees the reason and, within the window and up to MaxDepositAttempts,<br/>opens another attempt (POST /orders/:id/payment/attempts) and uploads another proof
  end
```

## Card

Built in .NET and off by default. The Recurrente adapter has not been run against the provider; details in [card payments](../payments/recurrente.md).

```mermaid
sequenceDiagram
  autonumber
  participant U as Customer
  participant R as Card provider
  participant API as API
  participant DB as SQL Server
  U->>R: redirected to checkout_url, pays by card
  R->>API: POST /webhooks/recurrente (Svix-signed)
  API->>API: verifies signature and age (5 minutes)
  API->>DB: records the message (UNIQUE svix-id)
  alt message already processed
    API-->>R: 200 (no effect)
  else new message
    API->>DB: confirms (validates amount, currency, reference)
    Note over DB: Payment Approved, Order Paid, inventory Exit,<br/>reservation Consumed, audit
    API-->>R: 200
  end
  R-->>U: redirects to success_url
  U->>API: POST /orders/:id/payment/verify (if the webhook has not arrived)
  API->>R: GET /api/checkouts/:id (status)
  API->>DB: confirms (idempotent)
```

## Architecture decisions behind the design

1. The database is the authority for critical rules; the backend validates first for good messages (ADR-0002).
2. A reservation is an expiring counter; the conditional `UPDATE` is the cheapest way to avoid overselling (ADR-0007).
3. Idempotency in two levels (ADR-0004).
4. Order snapshots protected by immutability triggers (SKU, name, attributes, price, discount, VAT).
5. The audit entry is written by the procedure inside the same transaction.
6. The API is stateless; the only stateful pieces are the jobs, protected by `sp_getapplock`.
7. Table access is enforced by the engine: the application account reads and writes only through two roles with per-table grants, and cannot change the schema (ADR-0032).
8. Versioning is verifiable: every migration and object has a version, a checksum and a record (ADR-0012).
9. The server never charges a card (ADR-0005).
10. Money is calculated in integers inside the database; the frontend and backend do not calculate amounts (ADR-0019).

## Alternatives rejected

| Alternative | Reason |
|---|---|
| Reservation with `SERIALIZABLE` and a cursor | More contention and deadlock risk |
| Queue (Redis/RabbitMQ) in checkout | Infrastructure with no need at this volume |
| Event sourcing for inventory | The ledger already is a log of movements |
| Redis for reservations | Breaks atomicity with the order |
| GraphQL | REST with OpenAPI is what the brief asks |
| Flyway | Adds Java and another image; the own runner is simpler to defend |
| Unofficial Recurrente SDK | Less control; the own adapter is a few lines |
| Decrement stock at order creation (WooCommerce style) | An abandoned order would create an exit and a compensating entry in the ledger |
| `MONEY` / `FLOAT` | Lose precision; see [money handling](../database/money-handling.md) |
