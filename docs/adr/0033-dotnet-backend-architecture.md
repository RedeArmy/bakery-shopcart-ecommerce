# ADR-0033: Architecture of the .NET backend

- **Status:** Accepted
- **Date:** 2026-12-15

## Context

[ADR-0032](0032-move-the-backend-to-dotnet-and-out-of-the-database.md) moves the backend to .NET. The owner asked for domain-driven design, test-driven development, hexagonal architecture, vertical slices, design patterns, clean code and Clean Architecture. Applied naively these overlap and produce many layers and projects.

## Decision

Each idea answers a different question:

| Idea | Question it answers here |
|---|---|
| Domain-driven design | What to model: bounded contexts, ubiquitous language, aggregates, value objects, domain events |
| Clean Architecture | Which way dependencies point: always inwards (domain, application, adapters, host) |
| Hexagonal | How the outside is isolated: ports in the application, adapters for EF Core, gateways, storage, clock and HTTP |
| Vertical slice | How the application layer is organised: by use case, not by technical type |
| Test-driven development | How code is written: red, green, refactor, from the outside in |

**Structure.** A modular monolith with one solution (`dotnet/`). Each bounded context has two projects: `ShopCart.<Context>.Domain`, which is pure and cannot reference ASP.NET Core or EF Core, and `ShopCart.<Context>`, which holds the application slices, the infrastructure and the endpoints, organised by feature. `ShopCart.Host` composes the contexts and is the only project that knows all of them. `ShopCart.SharedKernel` has no dependencies. Contexts talk only through public contracts and domain events.

**Use cases.** A handler interface per command and per query (`ICommandHandler`, `IQueryHandler`) with a chain of decorators for authorisation, validation, idempotency, transaction and tracing. No mediator library: MediatR moved to a commercial licence from version 13, and fewer dependencies is part of the maintainability goal.

**Data access.** EF Core with hand-written `IEntityTypeConfiguration` classes over the existing schema. EF migrations are not used; the SQL scripts remain the only source of the schema. A drift test compares the model with `INFORMATION_SCHEMA` after migrating. Queries are projections without change tracking; commands use change tracking. Contended counters use `ExecuteUpdateAsync`.

**Rules enforced by tests.** Architecture tests (NetArchTest) check that the shared kernel and each domain depend on no framework, that a context never depends on the host, that handlers are internal, and that slices do not depend on each other. A self-test proves the rules can fail. Compiler settings treat warnings as errors, nullable references are enabled, and packages are versioned centrally with lock files.

**Tests.** xUnit v3 on Microsoft.Testing.Platform, Shouldly for assertions (a permissive licence), Testcontainers for a real SQL Server, and `WebApplicationFactory` for acceptance tests through the real pipeline. Mutation testing on the domain and application layers is planned.

## Consequences

- The compiler protects domain purity; the architecture tests protect the rest of the layering.
- Adding a use case means adding one folder; nothing else changes.
- Two projects per context keep the solution small: nine contexts are about eighteen projects.
- The decorator chain has to be written and maintained by the project instead of coming from a library.

## Alternatives considered

- One project per layer per context: a stronger compiler guarantee but about forty projects for little extra protection.
- A single project with folders: too easy to cross layers by accident.
- MediatR or another mediator library: a licensing risk and one more dependency for something a short interface and a decorator achieve.

## Links

- [ADR-0001](0001-modular-monolith-with-vertical-slices.md)
