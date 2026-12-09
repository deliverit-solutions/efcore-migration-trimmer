# ADR-0002: SQL generation through a harness started in the user's startup project

- **Status:** accepted
- **Date:** 2026-12-08

## Context

The tool must generate up and down SQL for every migration of a project it cannot reference at
compile time (docs/specification.md, section 8). The spike in `plans/0001-bootstrap.md` compared:

- **A.** a generated console project that references the user's projects, and
- **B.** `dotnet ef migrations script <from> <to> --no-build` per migration.

A third option came out of the spike: ship a small prebuilt harness and start it the way
`dotnet ef` starts `ef.dll`, inside the startup project's dependency context:

```
dotnet exec --depsfile <startup>.deps.json --runtimeconfig <startup>.runtimeconfig.json \
            --additionalprobingpath <NuGetPackageRoot> MigrationTrimmer.Harness.dll ...
```

## Decision

| Area | Decision | Rejected alternatives |
|---|---|---|
| SQL generation | Prebuilt harness (`src/MigrationTrimmer.Harness`), run with the startup project's deps.json and runtimeconfig.json | A: a generated project needs an extra restore and build per run and must copy the user's build settings; B: two process starts per migration |
| Context creation | `DbContextActivator.CreateInstance` (Microsoft.EntityFrameworkCore.Design): the same factory/host/constructor logic as `dotnet ef` | Own discovery logic |
| Context selection | Context types taken from `[DbContext]` on the `[Migration]` classes of the migrations assembly; `--context` by name or full name | Scanning all DbContext types |
| Scripts | `IMigrator.GenerateScript(previous, id)` for up and `GenerateScript(id, previous)` for down, each with `MigrationsSqlGenerationOptions.Default` and `Idempotent`; one file per script, compared as raw bytes | Comparing only one kind; transaction-less scripts |
| Failures | A throwing migration is written as `<id>.<direction>.error`. Two failures are equal only with the same first line (exception type and message); a failure never equals a script. A migration whose default script throws in the baseline keeps its Designer files (N for up, N-1 for down). Idempotent failures are only compared: SQLite throws `NotSupportedException` for every idempotent script (`dotnet/efcore` `release/11.0`, `src/EFCore.Sqlite.Core/Migrations/Internal/SqliteHistoryRepository.cs`, `SqliteHistoryRepository.GetEndIfScript`; observed in the fixture run), and the same error before and after trimming is equal | Aborting the run |
| Tables per migration | The harness also writes, per migration, the table names of `UpOperations` and `DownOperations` (typed operations; null when building them throws), used by partial trimming ([ADR-0003](0003-partial-trimming.md)), and how each operation uses each table ([ADR-0004](0004-trimming-inside-kept-entities.md)) | Parsing `table: "X"` from the migration source |
| EF Core version | Harness compiled against EF Core 11.0.0; at run time the user's 11.x assemblies are loaded (assembly version 11.0.0.0 for all patches) | Shipping EF Core with the tool |

## Measurements (fixtures, 13 migrations, Apple silicon, warm build)

| Fixture | Setup | Harness run |
|---|---|---|
| SQLite | generic host, migrations in a separate project | ~0.5 s for 26 scripts |
| SQL Server | `IDesignTimeDbContextFactory`, class library | similar |
| PostgreSQL | `IDesignTimeDbContextFactory`, class library | similar |

Two runs produced byte-identical output on all three providers.

## Consequences

- The startup project must reference `Microsoft.EntityFrameworkCore.Design`, as `dotnet ef` requires.
- A class-library startup project has no runtimeconfig.json; the harness's own is used, and
  dependencies come from the NuGet package root.
- The tool package contains no EF Core assemblies; a new EF Core major needs a harness build
  against it (and a new tool version).
