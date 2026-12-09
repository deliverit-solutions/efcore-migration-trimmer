# efcore-migration-trimmer: specification

Status: **implemented as `0.1.0-preview.1`, not published.** Partial trimming (section 11)
is implemented ([ADR-0003](decisions/0003-partial-trimming.md),
[ADR-0004](decisions/0004-trimming-inside-kept-entities.md)). Open questions are tracked in [`plans/open-decisions.md`](../plans/open-decisions.md).

## 1. Problem

Every EF Core migration has a `*.Designer.cs` whose `BuildTargetModel` is a full copy
of the model. With large models (~300 tables) and many migrations, these files make up
most of the source and dominate compile time.

## 2. Goal and non-goals

Goal: shrink old Designer files **without changing the SQL any migration generates**,
so databases at any point in history keep upgrading as before.

Non-goals: squashing, editing `Up()`/`Down()`, touching `__EFMigrationsHistory`,
deleting Designer files, replacing EF's scaffolder or SQL generator.

## 3. Scope of v1

- EF Core 11 / .NET 11 (EF Core 10 is an open decision)
- SQL Server, SQLite, PostgreSQL (Npgsql); one migration set per provider
- C# migrations in a git repository

## 4. How EF Core uses the model

Checked in `dotnet/efcore`, branch `release/11.0`:

- Up of migration N is generated with `TargetModel` of N (`Migrator.GenerateUpSql`)
- Down of migration N is generated with `TargetModel` of N-1 (`Migrator.GenerateDownSql`)
- `migrations remove` compares the last `TargetModel` with the snapshot and restores
  the snapshot from the previous one (`MigrationsScaffolder`)
- SQL Server reads the model to rebuild indexes on `AlterColumn`
- SQLite builds table rebuilds from the model; if the table is missing, the rebuild
  is skipped

Consequences:

- The newest 3 Designers stay intact (hard minimum 2)
- All entity types mapped to one table are kept or removed together
- Static reasoning is not enough: the SQL diff decides

## 5. What a trimmed file keeps

`[DbContext]`, `[Migration]`, the class and method, and all model-level calls
(`ProductVersion`, annotations, sequences). Only `modelBuilder.Entity(...)`
statements are removed.

## 6. CLI

```
dotnet ef-trim trim    --project <migrations> [--startup-project <app>] [--context X]
                       [--keep-last 3] [--exclude <id>...] [--dry-run] [--no-partial]
                       [--configuration Debug] [--framework <tfm>] [--build-arg <arg>...]
                       [--main-branch <branch>] [-- <args for the app>]
dotnet ef-trim verify  --project <migrations> [--startup-project <app>] [--context X]
                       [build options] [--main-branch <branch>] [-- <args>]
                       # full vs trimmed SQL; never modifies files; exit 0 without a manifest
dotnet ef-trim restore --project <migrations> (--migration|-m <id|name|timestamp>... | --all)
```

Exit codes: `0` ok, `1` SQL differs, `2` usage or precondition error, `3` build error.

## 7. Algorithm (`trim`)

1. Preconditions: clean git tree; full versions of candidates reachable from the
   main branch
2. Create a temporary `git worktree`; all experiments happen there
3. Build; generate baseline SQL per migration, up and down, default and idempotent
   scripts. Generate twice and stop if the output is not deterministic. A migration whose
   baseline script throws keeps Designer N (up) or N-1 (down); a file that holds more than
   one migration class is kept
4. Remove all entity statements from every candidate
5. Build, regenerate, compare byte for byte
6. up(N) differs or throws: restore Designer N.
   down(N) differs or throws: restore Designer N-1
7. Repeat 5–6 until there are no differences. A build error restores the named file
8. Unless `--no-partial`: trim the files restored in step 6 partially (section 11) and run
   5–7 again for them; a file whose version differs is tried once more with whole entities
   (ADR-0003 version), and is restored in full if that differs too
9. Unless `--dry-run`: check that HEAD and the tracked tree did not change during the run,
   then write the manifest and copy the results to the real tree
10. Report: trimmed (partial ones with the entities they keep, and those kept with their key
    only), kept (with reason), lines and bytes removed

Never open a database connection.

## 8. SQL generation (main technical risk)

A published tool cannot reference the user's projects at compile time. Options:

- **A. Generated harness (preferred):** write a temporary console project that
  references the migrations and startup projects, calls
  `IMigrator.GenerateScript(from, to)` per migration and captures exceptions
- B. Shell out to `dotnet ef migrations script <from> <to> --no-build`: simpler,
  but two process starts per migration

Spike this first. It must support `IDesignTimeDbContextFactory` and host-based setup.

**Decided** ([ADR-0002](decisions/0002-sql-generation.md)): a prebuilt harness started with the
startup project's deps.json and runtimeconfig.json, the way `dotnet ef` starts ef.dll.

## 9. Restore manifest

`designer-trim.json` next to each migration set, committed with the trimmed files:

```json
{
  "version": 1,
  "files": {
    "20240101120000_Name.Designer.cs": { "commit": "<full 40-character hash>", "sha256": "..." }
  }
}
```

- Sorted keys, one entry per line
- Keys are `.cs` paths relative to the manifest's directory, with `/`; no `..`
- The commit must be reachable from main (squash merges and rebases drop branch hashes)
- `restore` removes the entry; it refuses (exit 2, nothing written) when a trimmed file's
  entity statements were edited after trimming
- `verify` materializes full files from the manifest in a temporary worktree and
  compares SQL under the **current** EF and provider versions

## 10. Exclusions

Migrations whose `Up`/`Down` depend on environment, configuration, `ActiveProvider`
or database contents: detect what is possible, list them, and support an explicit
`--exclude`. A SQL diff on one machine cannot prove these.

## 11. Partial trimming

For a file the whole-file pass had to keep, keep selected entities instead of the whole file:

- tables touched by Up(N) and Down(N+1), as the harness lists them from the typed operations
- all entity types on those tables (TPH, table splitting, owned types, join tables)
- FK principals (any entity named in a kept entity's statements) and base types, recursively;
  derived types of kept base types; entities without a table mapping
- remove top-level `Navigation("...")` calls whose relationship was removed
- inside kept entities ([ADR-0004](decisions/0004-trimming-inside-kept-entities.md)): the
  harness also lists, per operation, the columns it names, whether it changes rows and
  whether a table is only a foreign-key principal. Principals (and tables named only as
  principals) keep their key only. Full entities keep the properties of named columns (all
  of them when an operation needs every column: `CreateTable`, unknown operations, SQLite
  table rebuilds), keys and whatever their kept statements name; indexes covering a kept
  property; never `HasData` (data operations carry their values). Key-only entities keep
  their key properties bare (`b.Property<int>("Id");`) and no table configuration lambdas
- a file whose deeper version differs falls back to whole entities, then to the full file
- the SQL comparison decides; `restore` accepts a file whose entity statements match
  statements of the full file with some body statements removed

## 12. Tests

- Reflection test over concrete `MigrationOperation` subclasses: fail when one has
  no fixture case and is not in the explicit backlog list (`NotYetCovered`)
- Fixtures: AlterColumn on an indexed column, Insert/Update/DeleteData, SQLite
  rebuild, TPH, TPT, table splitting, owned types, many-to-many, temporal table, custom
  schema, `Sql()`, renames (column, table, index), check and unique constraints added and
  dropped, sequences (create, alter, restart, move to another schema, drop), `DropSchema`,
  `AlterDatabase` (collation, PostgreSQL extension and enum), comments, computed columns and
  default SQL, complex properties, primitive collections, JSON columns, keyless view mappings,
  TPC, entity splitting, triggers, HiLo, provider index and key options (SQL Server included
  columns, clustering, fill factor, sparse columns, memory-optimized tables; PostgreSQL index
  methods, included columns, `NULLS NOT DISTINCT`)
- Designer files written by older EF Core versions (identity as annotations in 3.1, chained
  calls in 5, type-qualified calls on the builder expression in 6 to 10): the fixture files
  are rewritten into those shapes and trimmed
- A deep proposal that changes the SQL falls back to whole entities (forced through an
  internal test hook)
- Per provider: zero SQL diff; an empty database migrates; a part-way database with
  data upgrades; `migrations add`/`remove` work after trimming
- Large history (opt-in, `EF_TRIM_LARGE_HISTORY=<migrations>`): a generated made-up library
  model with up to 300 migrations per provider (`tests/Integration/Fixtures/Library`) is
  trimmed and verified; the test writes lines and bytes removed and the time of each phase

## 13. Repository layout

```
efcore-migration-trimmer/
  src/MigrationTrimmer/          # CLI, Roslyn rewriter, git, manifest, SQL comparison
  src/MigrationTrimmer.Harness/  # prebuilt SQL generator (ADR-0002)
  build/Harness.targets          # packs the harness into the tool
  tests/Unit/
  tests/Integration/             # fixtures per provider (Fixtures/)
  docs/  plans/
  README.md  LICENSE  CHANGELOG.md  SECURITY.md  CONTRIBUTING.md  CODE_OF_CONDUCT.md
  Directory.Build.props  Directory.Packages.props
  .github/workflows/ci.yml  .github/workflows/release.yml
```

Package settings:

```xml
<PropertyGroup>
  <PackAsTool>true</PackAsTool>
  <ToolCommandName>dotnet-ef-trim</ToolCommandName>
  <PackageId>EfCore.MigrationTrimmer</PackageId>
  <PackageLicenseExpression>MIT</PackageLicenseExpression>
  <PackageReadmeFile>README.md</PackageReadmeFile>
</PropertyGroup>
```

## 14. Public release

- Copyright owner: deliverIT Solutions sp. z o.o. (see `LICENSE`); package owner: the
  nuget.org organization "deliverIT"; contact: contact@deliverit.pl
- No names, models or migrations from commercial products in code or fixtures
- README: limitations, "verify on a copy first", how to restore
- Publish from CI with nuget.org Trusted Publishing:
  https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing
- Start as a `0.x` prerelease; go stable after a real release cycle without issues
- Published versions can be unlisted, not deleted

## 15. Prior art

- https://github.com/OliveInnovations/EfMigrationPack (packs migrations)
- https://github.com/moberghr/designerless-migrations (no Designer for new ones)
- https://github.com/michelz/msbuild.entityframeworkcore.removedesignercompilation

Differentiator: trims existing history and proves equivalence by SQL diff on three
providers.
