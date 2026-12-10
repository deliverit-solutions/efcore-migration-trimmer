# ADR-0003: Partial trimming of kept Designer files

- **Status:** accepted; extended by [ADR-0004](0004-trimming-inside-kept-entities.md) (trimming inside kept entities)
- **Date:** 2026-12-09

## Context

The whole-file pass keeps a Designer file in full when removing all its entity statements
changes the SQL of Up(N) or Down(N+1). On the integration fixtures those kept files held about
three times as many lines as the pass removed, although EF Core only needs the entities that
the migration's operations touch. The prototype measurement is in
[`plans/0002-partial-trimming.md`](../../plans/0002-partial-trimming.md).

## Decision

| Area | Decision | Rejected alternatives |
|---|---|---|
| Which files | Only files the whole-file pass restored because of a SQL difference; not files restored for a build error, not `--keep-last`, excluded or otherwise kept files | Partial trimming of every file (no gain over whole-file trimming where that works) |
| Tables | From the harness: table names of the typed `UpOperations` of N and `DownOperations` of N+1 (`ITableMigrationOperation`, `CreateTableOperation` with its foreign keys, `RenameTableOperation` old and new name, `AddForeignKeyOperation` principal) | Parsing the migration source (misses helpers, constants and loops) |
| Kept entities | Entities mapped (`ToTable`, `SplitToTable`, also in owned types) to those tables; closed over entity names referenced in kept statements, derived types of kept base types, entities sharing a table, entities without a table mapping | Keeping only the touched entities (breaks relationships); a search over subsets (many more build passes) |
| Navigations | Top-level `b.Navigation("X")` calls are removed when no kept statement defines the navigation (`HasOne`/`HasMany`/`OwnsOne`/`OwnsMany` second argument, `WithOne`/`WithMany` inverse) | Leaving them (the model then fails to build) |
| Safety | The SQL comparison decides, exactly as for whole files; a file that still differs is restored in full. Files the trimmer cannot reason about (non-literal entity names, comments or directives on a statement to remove) are left in full | Trusting the static closure |
| Restore | `restore` accepts a file whose entity statements, ignoring top-level navigations and whitespace, are a subset of the full file's; otherwise it refuses as before | Storing the trimmed hash in the manifest (format change) |
| Opt-out | `--no-partial` | None |

## Consequences

- One or two extra build and SQL passes per run.
- Partially trimmed files are listed with the entities they keep. The manifest format does not
  change; `verify` and `restore` work as for whole-file trims.
- Mappings the fixtures do not cover (TPC, entity splitting, views, keyless types) rely on the
  conservative closure and the SQL comparison.
