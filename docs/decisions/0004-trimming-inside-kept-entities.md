# ADR-0004: Trimming inside kept entities

- **Status:** accepted
- **Date:** 2026-12-09

## Context

Partial trimming ([ADR-0003](0003-partial-trimming.md)) keeps every entity a migration's SQL
can need in full, with every foreign-key principal of those entities, also in full. A
prototype on the fixtures ([`plans/0003-deep-partial-trimming.md`](../../plans/0003-deep-partial-trimming.md))
showed that principals only need their key, seed data only matters when the migration
changes rows, and most operations name only a few columns: the SQL of every migration stayed
byte-identical with all of that removed.

## Decision

| Area | Decision | Rejected alternatives |
|---|---|---|
| What the operations need | The harness writes, per migration and direction, one entry per operation and table: the columns it names (null for "every column"), whether it changes rows (`InsertData`/`UpdateData`/`DeleteData`), and whether it names the table only as a foreign-key principal. `CreateTable` and operations the harness does not know need every column; so do the operations SQLite runs by rebuilding the table, `AddColumn` with a comment, and `RenameIndex`, which SQLite replaces by an index built from the model (`dotnet/efcore` `release/11.0`, `src/EFCore.Sqlite.Core/Migrations/SqliteMigrationsSqlGenerator.cs`, `SqliteMigrationsSqlGenerator.RewriteOperations`). `DropIndex` and `RenameIndex` are not `ITableMigrationOperation` and may have no table. The analysis lives in `OperationTables.cs`; when it throws, the tool warns and that migration's files keep whole entities | Parsing the migration source; treating every operation as "every column" (no gain on SQL Server and PostgreSQL) |
| Full entities | Entities mapped to a table the operations work on (not only as a principal), their base types, entities sharing those tables, entities without a table mapping | As in ADR-0003 |
| Key-only entities | Entities a full entity names (foreign-key principals, join entities), entities on tables named only as a principal, and their base types keep `HasKey`, `HasAlternateKey`, the table and hierarchy mapping (`ToTable` with a table name, `HasBaseType`, `HasDiscriminator`, `Use*MappingStrategy`, ...) and the properties those statements name, written bare (`b.Property<int>("Id");`: no facets, value generation or provider calls). Table configuration lambdas (`ToTable(t => ...)`: temporal tables, comments, triggers, check constraints) go | Keeping principals in full (ADR-0003); keeping their property facets |
| Properties of full entities | Properties whose column (`HasColumnName` or the property name) an operation names, every property when an operation needs every column, key properties, and every property a kept statement names (foreign keys, discriminators, temporal period columns, seed data). Alternate keys always stay (a relationship's `HasPrincipalKey` may need them); an index stays when it covers a kept property, and then keeps all its properties. SQL generation reads exactly these parts of the model: `MigrationsSqlGenerator.GetColumnType` (keys, foreign keys and indexes containing the column) and `GetPropertyMappings` (a property per column of a data operation) in `src/EFCore.Relational/Migrations/MigrationsSqlGenerator.cs`; `SqlServerMigrationsSqlGenerator.Generate(AlterColumnOperation)` (indexes on the column) | Per-property experiments (one build per property) |
| Seed data | `HasData` never stays: data operations carry their values, and SQL generation reads only the columns from the model (`MigrationsSqlGenerator.GetPropertyMappings`) | Keeping it on tables whose rows change (the first version of this ADR) |
| Statements | Only statements directly in an entity lambda are removed. `var x = b.Property(...)` and the following calls that use `x` (`UseIdentityColumn(x)`; `CSharpSnapshotGenerator.AppendChainedBuilderHeader` in `src/EFCore.Design/Migrations/Design/CSharpSnapshotGenerator.cs`) are one unit; so are a statement and the type-qualified calls that EF Core 6 to 10 wrote on the same builder expression (`SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("Id"))`; `CSharpSnapshotGenerator.GenerateAnnotations` at tags `v6.0.0` to `v10.0.0`). Owned types and nested lambdas are kept or removed whole. A trimmer that throws on an unexpected file gives no candidate and a warning | Rewriting nested builders |
| Safety | The SQL comparison decides. A file whose deeper version differs falls back to the ADR-0003 version, then to the full file (one more build and SQL pass, only when needed) | Trusting the analysis |
| Restore | `restore` accepts a file whose entity statements match statements of the full file: the same text outside the lambda body and a subset of its body statements, compared token by token; a body statement may also be the bare form (`b.Property<T>("X");`) of a full property statement. As before, only entity statements are compared: `restore` replaces the whole file, so edits elsewhere in it are lost | Storing the trimmed hash |

## Consequences

- On the fixtures (26 migrations, Step01 to Step23) lines removed went from 66.3% to 74.8%
  (SQLite), 74.3% to 78.9% (SQL Server) and 76.2% to 80.3% (PostgreSQL); every file except the
  newest three (and Step01 on SQLite) is trimmed, and no file needed the fallback. Run time did
  not change.
- The report lists key-only entities: `(partial: keeps A, B; keys only: C)`.
- Bare key properties and no seed data were measured first (plan 0004, step 4) on the 41
  fixture migrations: +1.6 points of lines removed on SQL Server, +1.4 on SQLite, +1.2 on
  PostgreSQL, with no SQL difference. Removing model-level calls (annotations, identity
  defaults, sequences, collation) gave 0.4 points and changed the SQL of four files, so the
  model-level calls stay.
- `--no-partial` turns off both kinds of partial trimming.
