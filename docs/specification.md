# efcore-migration-trimmer: specification

Status: **implemented as `1.0.0`.** Partial trimming (section 11)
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
- C# migrations in a git repository (required, see below)

Git requirements. All three commands stop with exit code 2 outside a git repository.

- `trim` needs a clean tree of tracked files and builds in a temporary `git worktree` at
  `HEAD`, created in the system temp directory. The worktree gets the committed files, the
  tracked files of initialized submodules (copied from the user's tree: `git worktree add`
  leaves them empty; a submodule that is not at the recorded commit or has tracked changes
  stops the run with exit code 2) and the untracked files of the paths given with
  `--include` (inside the repository; tracked files always come from the commit; folders
  without `bin/`, `obj/`, `.vs/`, `.git`). A failed build there lists the compiler errors,
  MSBuild and NuGet problems without a location (MSB9008, NU…), project references the
  worktree lacks (ignored, not committed, outside the repository, missing), ignored files in
  the projects' folders, and files above the repository root that the user's build uses:
  every `NuGet.config`, and the nearest `Directory.Build.*` or `Directory.Packages.props`
  when no file of that name lies between the project and the root. The explanation is best
  effort and never replaces the build error (exit code 3)
- A candidate's full version must be in a commit reachable from the main branch; other
  files are kept ("full version is not on <branch> yet"). The main branch is `--main-branch`, else
  the upstream of the current branch, else `origin/HEAD`, else local `main`, else `master`. An `origin/HEAD` naming a branch that no
  longer exists stops the run before the build (exit code 2)
- `verify` and `restore` read each full file from the commit recorded in the manifest at
  the file's current path, so they need the full history (no shallow clone), recorded
  commits that still exist (no history rewrite), and files that were not moved or renamed
  after trimming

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
statements are removed (and, in partial trimming, statements inside kept entities; section 11).

Files are read as UTF-8, keeping a byte-order mark; a file that is not valid UTF-8 is read
as Latin-1. Either way every byte outside the removed lines is written back unchanged.

## 6. CLI

```
dotnet ef-trim trim    --project <migrations> [--startup-project <app>] [--context X]
                       [--keep-last 3] [--exclude <id>...] [--dry-run] [--no-partial]
                       [--configuration Debug] [--framework <tfm>] [--build-arg <arg>...]
                       [--include <path>...] [--main-branch <branch>] [--verbose] [-- <args for the app>]
dotnet ef-trim verify  --project <migrations> [--startup-project <app>] [--context X]
                       [build options] [--main-branch <branch>] [--verbose] [-- <args>]
                       # full vs trimmed SQL; never modifies files; exit 0 without a manifest
dotnet ef-trim restore --project <migrations> (--migration|-m <id|name|timestamp>... | --all) [--verbose]
```

Exit codes: `0` ok, `1` SQL differs, `2` usage or precondition error, `3` build error.

Output: progress and results go to stdout, errors to stderr. Each step has a title, a
result and its duration. In an interactive terminal the running step is one redrawn line
(spinner, status, progress bar of the SQL generation, time); otherwise (redirected output,
`CI` set, `TERM=dumb`, the classic Windows console) each step writes a start line and an end
line, without colors or animation. `NO_COLOR` turns colors off. By default `trim` ends with
statistics; `--verbose` adds the comparison passes and every file with its reason, grouped by
reason with an explanation of each group. `verify --verbose` lists the trimmed files with the
commit of their full version and the scripts left out as environment-dependent;
`restore --verbose` lists the restored files. The SQL harness reports progress through a `progress`
file in its output folder (`<done> <total>` migrations).

## 7. Algorithm (`trim`)

1. Preconditions: clean git tree; full versions of candidates reachable from the
   main branch
2. Create a temporary `git worktree`; all experiments happen there
3. Build; generate baseline SQL per migration, up and down, default and idempotent
   scripts. Generate twice and stop if the output is not deterministic, unless the unstable
   script belongs to a migration flagged as environment-dependent (section 10): its file and
   the previous one stay in full, and the script is left out of the comparison with a
   warning. A migration whose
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
10. Report: statistics (trimmed whole and partially, kept by reason group, skipped, lines
    and bytes removed); with `--verbose` also every file: trimmed (partial ones with the
    entities they keep, and those kept with their key only) and kept (with reason). Kept reasons: `newest N (--keep-last)`,
    `excluded (--exclude)`, `<file> holds more than one migration`,
    `environment-dependent: <reason>`, `environment-dependent next migration (<id>)`,
    `baseline up() throws`, `baseline down() of <id> throws`, `no Designer file found`,
    `no entity statement can be removed safely (...)`, `Trimming produced invalid C#: ...`,
    `full version is not on <branch> yet`,
    `build error <code>`, `up() <difference>`, `down() of <id> <difference>`; after a failed
    partial pass with `; a partial trim changed SQL too`, `; its partial trim did not compile`
    or `; partial trimming was skipped`. Files listed in a manifest under the project and
    files without entity statements are skipped: counted in the statistics, not listed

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
    "20240101120000_Name.Designer.cs": { "commit": "<full commit hash>", "sha256": "..." }
  }
}
```

- Sorted keys, one entry per line
- Location: the deepest directory common to all Designer files of the context (usually
  `Migrations/`); `verify`, `restore` and `trim` find every manifest under the migrations
  project (`bin/` and `obj/` excluded)
- Keys are `.cs` paths relative to the manifest's directory, with `/`; no `..`
- `commit` is the full hash (40 hex digits, or 64 in a SHA-256 repository) and `sha256` 64
  hex digits; any other value is rejected (exit 2) before it reaches git;
  `sha256` hashes the file as git stores it at that commit (the raw blob, before
  line-ending conversion). `verify` and `restore` write the file as a checkout would
- The commit must be reachable from main (squash merges and rebases drop branch hashes)
- `restore` removes the entry; it refuses (exit 2, nothing written) when a trimmed file's
  entity statements were edited after trimming
- `verify` materializes full files from the manifest in a temporary worktree and
  compares SQL under the **current** EF and provider versions. A difference in an
  environment-dependent migration is left out when the model its script uses (N for up, N-1
  for down) is not trimmed, because trimming cannot have caused it

## 10. Exclusions

Migrations whose `Up`/`Down` depend on environment, configuration, `ActiveProvider`
or database contents: detect what is possible, list them, and support an explicit
`--exclude`. A SQL diff on one machine cannot prove these.

Detection looks at identifiers in the bodies of the overridden `Up` and `Down` only (never
inside string literals, never in methods they call): `ActiveProvider`, `Environment`, `IConfiguration`, `ConfigurationManager`, `File`, `Directory`, `Random`, `DateTime.Now`/`UtcNow`, `DateTimeOffset.Now`/`UtcNow` and `Guid.NewGuid`. Such a
migration and the previous one are kept in full, with a warning.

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
- Per provider: zero SQL diff, `verify` passes, `restore` gives byte-identical files
- SQLite additionally (real databases in memory): an empty database migrates; a part-way
  database with data upgrades and rolls back; `migrations add`/`remove` work after trimming.
  SQL Server and PostgreSQL are covered by the byte-identical SQL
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
- First release `1.0.0`; from then on SemVer: a breaking change to the CLI or the manifest
  format needs a new major version
- Published versions can be unlisted, not deleted

## 15. Prior art

- https://github.com/OliveInnovations/EfMigrationPack (packs migrations)
- https://github.com/moberghr/designerless-migrations (no Designer for new ones)
- https://github.com/michelz/msbuild.entityframeworkcore.removedesignercompilation

Differentiator: trims existing history and proves equivalence by SQL diff on three
providers.
