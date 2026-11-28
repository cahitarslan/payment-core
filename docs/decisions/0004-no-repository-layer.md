# 4. No repository or mediator layer

## Context

Many .NET samples wrap EF Core in repositories and route every call through a
mediator. This service has a few aggregates and a handful of use cases.

## Decision

Application services use `DbContext` directly. The domain project has no
dependency on EF Core or ASP.NET Core and owns all business rules; the services
only load, lock, call the domain and save.

## Consequences

- Fewer files and no pass-through abstractions to maintain.
- The locking query (`FOR UPDATE`) and `ON CONFLICT` are PostgreSQL-specific on
  purpose. Tests run against real PostgreSQL, so hiding the database behind an
  interface would not make them more trustworthy.
- If the service grows several entry points (HTTP plus message consumers) that
  share use cases, extracting an application layer becomes worthwhile.
