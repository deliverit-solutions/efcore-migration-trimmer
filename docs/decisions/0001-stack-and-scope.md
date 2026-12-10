# ADR-0001: Stack, scope and publishing

- **Status:** accepted
- **Date:** 2026-12-08

## Context

The project starts as a public, MIT-licensed .NET tool. The specification
([../specification.md](../specification.md)) was design only at the time. These decisions
were taken when the repository was set up.

## Decisions

| Area | Decision | Rejected alternatives |
|---|---|---|
| Distribution | .NET tool (`PackAsTool`), command `dotnet ef-trim` | MSBuild task (runs on every build, hard to make safe); library API |
| Package ID | `EfCore.MigrationTrimmer` | `DeliverIT.EfCore.MigrationTrimmer`, `DeliverIT.EntityFrameworkCore.MigrationTrimmer` |
| EF Core versions | EF Core 11 / .NET 11 only in v1 | EF Core 10 + 11 from the start (doubles the matrix before the approach is proven) |
| Providers | SQL Server, SQLite, PostgreSQL (Npgsql) | All providers (no way to prove SQL equivalence without fixtures) |
| Equivalence proof | Byte-for-byte SQL diff, up and down | Static analysis of operations (EF behavior is provider-specific) |
| Language | Everything in English | Mixed languages |
| Copyright and package owner | deliverIT Solutions sp. z o.o. (LICENSE); package owned by the nuget.org organization "deliverIT"; contact@deliverit.pl | n/a |
| Publishing | CI only, nuget.org Trusted Publishing; first release `1.0.0` (amended 2026-12-10: was "`0.x` prereleases first", dropped after a successful run on a large real-world history) | API key in CI secrets; manual publishing |
| Community | Open-source contribution setup: CONTRIBUTING, Code of Conduct, issue and PR templates | Internal-only repo |
| Quality gates | Build + format + unit, integration per provider, pack smoke test | Unit tests only |
| Attribution | No AI attribution in commits, PRs or published content | n/a |

## Consequences

- The SQL-generation spike (harness vs `dotnet ef`) must come first; it decides the architecture.
- Integration tests were expected to need containers for SQL Server and PostgreSQL in CI.
  Superseded: SQL is generated without a database connection
  ([ADR-0002](0002-sql-generation.md)), so CI needs no containers
  ([quality gates](../quality-gates.md)).
- EF Core 10 support stays an open decision (`plans/open-decisions.md`).
