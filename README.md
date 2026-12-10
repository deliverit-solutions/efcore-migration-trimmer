# efcore-migration-trimmer

A .NET global tool that shrinks old EF Core migration `*.Designer.cs` files without
changing the SQL any migration generates, and proves it by diffing the SQL.

> **Status: `1.0.0`.** `trim`, `verify` and `restore` are tested on
> SQL Server, SQLite and PostgreSQL fixtures and were used on a large real-world history.
> Commands, options and the manifest format follow [Semantic Versioning](https://semver.org/):
> a breaking change needs a new major version. See the [roadmap](https://github.com/deliverit-solutions/efcore-migration-trimmer/blob/main/plans/roadmap.md) and the
> [specification](https://github.com/deliverit-solutions/efcore-migration-trimmer/blob/main/docs/specification.md).

## Why

Every EF Core migration ships with a `*.Designer.cs` file. Its `BuildTargetModel`
method holds a **full copy of the model** as it was at that migration. With a large
model (hundreds of tables) and a long migration history, these files can make up most of
your source code and most of your compile time, even though EF reads almost none of
that model for old migrations.

`efcore-migration-trimmer` removes the entity definitions from old Designer files and
keeps a file only where EF actually needs it. It does not decide by reasoning about
the code. It decides by **generating the SQL for every migration, up and down, before
and after trimming, and comparing the bytes.**

### What it does not do

- It does not squash, merge or delete migrations
- It does not edit `Up()` or `Down()`
- It does not touch `__EFMigrationsHistory` or any database
- It does not delete Designer files; trimmed files keep their attributes and class
- It does not replace EF Core's scaffolder or SQL generator

A database at any point in your history upgrades exactly as before.

## Requirements

- .NET 11 SDK
- EF Core 11, with a startup project that `dotnet ef migrations script` already works with
  (host-based setup or `IDesignTimeDbContextFactory`); like `dotnet ef`, the startup project
  must reference `Microsoft.EntityFrameworkCore.Design`
- A provider: SQL Server, SQLite or PostgreSQL (Npgsql)
- C# migrations in a **git** repository, with a clean working tree. Git is not optional:
  the tool builds in a temporary git worktree and restores full files from git history
  (see [Git](#git) under Limitations)

## Installation

Install from nuget.org:

```bash
# global
dotnet tool install --global EfCore.MigrationTrimmer

# or local to the repository
dotnet new tool-manifest   # once
dotnet tool install EfCore.MigrationTrimmer
```

The command is `dotnet ef-trim`.

## Quick start

> **Try it on a copy or a branch first**, and review the diff before you merge.

```bash
git switch -c trim-designers

# 1. See what would be trimmed, without changing files
dotnet ef-trim trim --project src/MyApp.Data --startup-project src/MyApp --dry-run

# 2. Trim
dotnet ef-trim trim --project src/MyApp.Data --startup-project src/MyApp

# 3. Check that full and trimmed files generate identical SQL
dotnet ef-trim verify --project src/MyApp.Data --startup-project src/MyApp

git add -A && git commit -m "chore: trim old migration designers"
```

## Commands

### `trim`

```
dotnet ef-trim trim --project <migrations project> [--startup-project <app project>]
                    [--context <DbContext>] [--keep-last 3] [--exclude <migration>...]
                    [--dry-run] [build options] [-- <args for the app>]
```

| Option | Description |
|---|---|
| `-p`, `--project` | Project that contains the migrations (folder or `.csproj`) |
| `-s`, `--startup-project` | Project EF uses to create the `DbContext` (host or `IDesignTimeDbContextFactory`). Defaults to `--project` |
| `-c`, `--context` | `DbContext` to use when the project has migrations for more than one (name or full name) |
| `--keep-last` | Newest Designer files to leave untouched. Default `3`, minimum `2` |
| `--exclude` | Migrations never to trim: full id, name or timestamp. Repeatable (see [Limitations](#limitations)) |
| `--dry-run` | Run the full analysis and report, but do not change files |
| `--no-partial` | Trim whole files only; skip the second pass that keeps just what a kept file needs |
| `--verbose` | Show each comparison pass and list every file: trimmed whole, trimmed partially (with the entities it keeps) or kept (with the reason, grouped and explained). On `verify` it lists the trimmed files with the commit of their full version and the scripts it left out; on `restore` the restored files |
| `-- <args>` | Arguments passed to the application, as with `dotnet ef` |

Build options, shared with `verify`:

| Option | Description |
|---|---|
| `--configuration` | Build configuration. Default `Debug` |
| `--framework` | Target framework, when the startup project targets several |
| `--build-arg` | Extra argument for `dotnet build`, e.g. `--build-arg=-p:Flag=true`. Repeatable |
| `--include` | A file or folder the build needs that git does not track (ignored or not committed), copied into the temporary worktree, e.g. `--include src/MyApp/appsettings.Development.json`. Only untracked files are copied: tracked ones come from the commit, even when you edited them. Folders are copied without `bin/`, `obj/`, `.vs/` and `.git`. Repeatable |
| `--main-branch` | Branch that must contain the full Designer files. Default: the upstream of the branch you are on (`origin/develop` when you work on `develop`), then `origin/HEAD`, then `main`, then `master`. An `origin/HEAD` that names a branch which no longer exists stops the run (exit code 2): run `git remote set-head origin --auto` or give `--main-branch` |

In a terminal each step is one line with a spinner, a progress bar while SQL is generated
(`412/1620`) and the time it took; the step ends with a check mark and its result. When the
output is not a terminal (a file, a pipe, a CI log with `CI` set, `TERM=dumb`) each step writes a line when
it starts and one when it ends, without colors or animation. `NO_COLOR` turns colors off.
On Windows the animated line is used in Windows Terminal only.

At the end, `trim` prints statistics:

```
Trimmed    806 of 810 Designer files · 748 whole, 58 partial
Removed    6,361,530 lines · 221.6 MiB
Kept       4 in full · 3 newest (--keep-last), 1 needed for SQL
Manifest   src/MyApp.Data/Migrations/designer-trim.json · commit it with the trimmed files
Done in    9m 41s · --verbose lists every file and why
```

With `--verbose` it first lists every file, in groups, with what each group means:

```
Trimmed whole (748)
  Every entity is removed; the file keeps its attributes, class and model-level settings.
  20240101120000_Initial     -540 lines
  ...
Trimmed partially (58)
  Removing every entity changed their SQL, so they keep the entities it reads: ...
  20240301120000_WidenName   -486 lines  keeps Customer; keys only: Region
  ...
Kept in full (4)
  needed for SQL (1)
    Without the full file EF Core generates different SQL for them, or none: an operation reads the model (...).
    20240401120000_AddSku  down() of 20240501120000_DropLegacy SQL differs; a partial trim changed SQL too
  newest (--keep-last) (3)
    The newest files stay in full, so `dotnet ef migrations add` and `remove` work as before.
    20240601120000_Reviews  newest 3 (--keep-last)
    ...
```

Entity names are shown without their namespace, unless two entities share a name.

A file is kept for one of these reasons:

| Reason in the report | Why |
|---|---|
| `newest 3 (--keep-last)`, `excluded (--exclude)` | Options |
| `up() SQL differs`, `down() of <next> SQL differs` (or `throws`, `no longer throws`, `throws differently`; `(idempotent script)` for the idempotent script) | Trimming changed the SQL |
| `build error CS…` | The trimmed file did not compile |
| `environment-dependent: <what it reads>`, `environment-dependent next migration (<id>)` | `Up`/`Down` reads something outside the model (see [Limitations](#migrations-and-models)) |
| `baseline up() throws`, `baseline down() of <next> throws` | SQL generation already fails without trimming |
| `full version is not on <branch> yet` | See [Git](#git) |
| `<file> holds more than one migration`, `no Designer file found` | File layout |
| `no entity statement can be removed safely (...)` | Hand-edited file (see [Limitations](#migrations-and-models)) |
| `Trimming produced invalid C#: ...` | A file shape the rewriter does not handle; please report it |

When the partial pass was tried for a file and given up, the reason ends with
`; a partial trim changed SQL too`, `; its partial trim did not compile` or
`; partial trimming was skipped`.

The statistics group the kept files by these reasons: `newest (--keep-last)`,
`excluded (--exclude)`, `needed for SQL` (SQL differs or throws), `did not compile`,
`environment-dependent`, `SQL generation throws`, `not on <branch> yet`,
`several migrations in one file`, `no Designer file`, `nothing removable safely`,
`unexpected file shape`.

With `--dry-run` the statistics start with "Would trim" and include a "Dry run    no files
were changed" row. Files already listed in a manifest and files without entity statements are
skipped: the statistics count them as `Skipped`, and `--verbose` does not list them.

### `verify`

```
dotnet ef-trim verify --project <...> [--startup-project <...>] [--context <...>] [build options] [--verbose] [-- <args>]
```

Rebuilds the full Designer files from the restore manifest in a temporary worktree,
generates SQL with full and trimmed files under the **EF Core and provider versions
you use now**, and compares them. It never modifies files. Run it in CI and after
every EF Core or provider upgrade. In CI, check out the full history
(`fetch-depth: 0` on GitHub Actions): the full files are read from earlier commits. Pass
`--main-branch origin/main` there too: a CI checkout is usually a detached commit with no
upstream, no local `main` and no `origin/HEAD`, and `verify` checks that every recorded
commit is on the main branch.

When the SQL is identical, `verify` prints
`OK: <n> migrations generate identical SQL with <m> trimmed Designer files.` (followed by the
time it took) and exits 0.
Otherwise it writes `SQL differs in <n> script(s):`, one line per script
(`<id> up: <reason>` or `<id> down: <reason>`) and
`Run 'dotnet ef-trim restore --all' and trim again with the current EF Core version.` to
stderr, and exits 1.

Without a `designer-trim.json` (or with an empty one) `verify` prints "nothing to verify"
and exits 0. Differences in migrations that read the environment (for example
`Guid.NewGuid()` in `Up()`) are left out when the files their SQL uses are not trimmed, and
`verify` says how many it left out.

```yaml
- uses: actions/checkout@v4
  with:
    fetch-depth: 0
- run: dotnet tool restore
- run: dotnet ef-trim verify --project src/MyApp.Data --startup-project src/MyApp --main-branch origin/main
```

### `restore`

```
dotnet ef-trim restore --project <...> (--migration <id>... | --all) [--verbose]
```

Brings back the original Designer file from git history, using the commit recorded in
the manifest (checked against its sha256), and removes its manifest entry. The manifest is
deleted when no entries are left. `restore` needs no build.

`--migration` (`-m`) accepts the full id, the name part or the timestamp, and can be given
more than once. It prints how many files it restored; `--verbose` lists them. If a trimmed file was edited afterwards so that its entity statements no
longer match the full version, `restore` refuses (exit 2) and changes nothing.

### Exit codes

| Code | Meaning |
|---|---|
| `0` | Success |
| `1` | SQL differs: `verify` found a difference, `trim` found one no trimmed file explains, or the list of migrations changed while the tool ran |
| `2` | Usage or precondition error (not a git repository, dirty tree, unreachable commit, bad option, invalid manifest, SQL generation could not start, baseline SQL that is not deterministic), cancellation (Ctrl+C, SIGTERM) or an unexpected failure |
| `3` | `dotnet build` failed |

## How it works

EF Core uses the stored model of old migrations in a few narrow places:

- **Up** of migration N is generated with the target model of N
- **Down** of migration N is generated with the target model of N-1
- `migrations remove` compares the last target model with the snapshot
- SQL Server reads the model to rebuild indexes on `AlterColumn`
- SQLite builds table rebuilds from the model

Because these rules depend on the provider and the operation, the tool does not try
to predict them. Instead it runs this loop:

1. Check preconditions: no uncommitted changes to tracked files. A file whose full version
   is not on the main branch yet is kept as it is.
2. Create a temporary `git worktree`. All experiments happen there; your working tree
   is touched only at the end.
3. Build and generate the baseline SQL for every migration, up and down, both the default
   and the idempotent script. Generate it twice and stop if the output is not deterministic.
   The exception is a script that changes on every run because its migration reads the
   environment (see below). That migration and the one before it keep their full files, and
   the script is left out of the comparison, with a warning.
4. Remove every `modelBuilder.Entity(...)` statement from all candidate files.
5. Build, regenerate the SQL, and compare it byte for byte with the baseline.
6. If up(N) differs or throws, restore Designer N. If down(N) differs or throws,
   restore Designer N-1.
7. Repeat steps 5–6 until nothing differs. A compiler error in a trimmed file restores
   that file.
8. Partial trimming (skipped with `--no-partial`): every file step 6 restored keeps only
   what Up(N) and Down(N+1) can need: the entities mapped to the tables they work on (with
   their base types, entities on the same table and entities without a table), and in those
   only the properties whose columns the operations name, the keys, and what the kept
   statements use (foreign keys, discriminators, indexes on kept columns); seed data never
   stays. Entities these point at, such as foreign-key principals, keep only their key
   property, without its facets. Steps 5–7 run again for these files; a file whose version
   still changes the SQL is tried again keeping whole entities, and then goes back to its
   full version.
9. Check that HEAD and your tracked files did not change while the tool ran, then update
   the manifest and copy the result to your tree (skipped with `--dry-run`).

SQL is generated through EF Core's own `IMigrator`, so no database connection is ever
opened.

### What a trimmed file looks like

The file keeps everything except entity definitions:

```csharp
[DbContext(typeof(ShopContext))]
[Migration("20240101120000_AddOrders")]
partial class AddOrders
{
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
#pragma warning disable 612, 618
        modelBuilder
            .HasAnnotation("ProductVersion", "11.0.0")
            .HasAnnotation("Relational:MaxIdentifierLength", 128);

        SqlServerModelBuilderExtensions.UseIdentityColumns(modelBuilder);
#pragma warning restore 612, 618
    }
}
```

## Restore manifest

Every migration set gets a `designer-trim.json` file next to it. Commit it together
with the trimmed files:

```json
{
  "version": 1,
  "files": {
    "20240101120000_AddOrders.Designer.cs": { "commit": "3f1c9e…", "sha256": "9b2d4a…" }
  }
}
```

It records where the full version of each trimmed file lives in git history (the full
commit hash and the sha256 of the file as git stores it at that commit, before line-ending
conversion). A manifest whose `commit` is not a full hex hash (40 or 64 digits) or whose
`sha256` is not 64 hex digits is rejected (exit 2). Keys are sorted and there is one
entry per line, so merges stay simple. The commit must stay reachable from your main branch: squash merges and rebases drop branch
commits, so trim on a branch based on main and keep the recorded commit on main.

## Performance

On a generated made-up history with 300 migrations and 30 entity types (14-core Arm64 machine):

| Provider | Designer lines before | after | removed | `trim` | `verify` |
|---|---|---|---|---|---|
| SQLite | 363,010 | 23,337 | 93.6% | 41 s | 22 s |
| SQL Server | 378,370 | 22,230 | 94.1% | 44 s | 25 s |
| PostgreSQL | 373,810 | 22,110 | 94.1% | 44 s | 24 s |

After trimming, a full build of the 300-migration project takes 1.4 s instead of 4.8 to
5.4 s, and the assembly shrinks from about 3.4 MB to 0.35 MB.

Most of the time goes to building your project and generating its SQL. The tool's own work
(git, Roslyn, writing files) takes about 3.5 s. Results for 100 migrations, the time of each
phase, build times and how the history is generated: [docs/performance.md](https://github.com/deliverit-solutions/efcore-migration-trimmer/blob/main/docs/performance.md).

## Limitations

### Git

The tool works only in a git repository, and the trimmed files stay tied to its history:

- **No git, no tool.** `trim`, `verify` and `restore` stop with exit code 2 outside a git
  repository. A copy of the project without `.git` (a source export, a zip) cannot be
  trimmed, verified or restored.
- **Clean working tree.** `trim` refuses to run with uncommitted changes to tracked files,
  and checks again before it writes anything.
- **Full versions must be on the main branch.** A file is trimmed only when the commit with
  its full version is reachable from the main branch (`--main-branch`; default: the upstream
  of the branch you are on, then `origin/HEAD`, then `main`, then `master`). Run `trim` on
  a long-lived branch (`main`, `develop`) after the migrations are pushed: files whose full
  version is only in local commits are kept. Do not trim on a feature branch that will be
  squash-merged and deleted: the recorded commits would disappear with it. The trim commit itself may be squash-merged
  or rebased: the manifest points at commits already on the main branch.
- **Full history in every clone that runs `verify` or `restore`.** The full files are read
  from the commits recorded in `designer-trim.json`. In a shallow clone `verify` and `restore`
  stop and ask for the full history; in CI use `fetch-depth: 0`.
- **Do not rewrite the main branch's history** after trimming (`git filter-repo`, BFG, a
  forced push that drops commits). The recorded commits would disappear and `verify` and
  `restore` could no longer find the full files. If you must, run `restore --all` first and
  trim again afterwards.
- **Do not move or rename trimmed files.** `restore` and `verify` read each full file from
  the recorded commit at the file's current path. To move migrations, run `restore --all`,
  move them, commit, and trim again.
- **Builds run in a temporary worktree** in the system temp directory, checked out at
  `HEAD`. It contains the committed files, the tracked files of initialized submodules
  (copied from your tree; each must be at the commit the repository records, without
  uncommitted changes) and the untracked files you give with `--include`. Untracked or ignored
  files your build needs (for example a local `appsettings.Development.json`, or a project
  folder listed in `.gitignore`) must be passed with `--include`; `Directory.Build.props` or
  `NuGet.config` files above the repository root cannot be. When the build fails there,
  the tool names the referenced projects the worktree lacks and why, the ignored files in
  the projects' folders, and such files above the root.

### Migrations and models

- **Environment-dependent migrations.** A SQL diff on one machine cannot prove
  migrations whose `Up`/`Down` depend on configuration, environment variables,
  `ActiveProvider` or database contents. The tool keeps the ones it can detect (and the
  migration before them) and lists them as warnings. It looks only at the code written
  directly in `Up` and `Down`, for `ActiveProvider`, `Environment`, `IConfiguration`, `ConfigurationManager`, `File`, `Directory`, `Random`, `DateTime.Now`/`UtcNow`, `DateTimeOffset.Now`/`UtcNow` and `Guid.NewGuid`; methods they call are not
  followed. Exclude other migrations with `--exclude`.
- **Code that reads old target models.** The proof covers the SQL EF Core generates. Your
  own code that reads `Migration.TargetModel` of an old migration (custom tooling, tests)
  sees the trimmed model.
- **Hand-edited Designer files.** An entity statement with a comment or directive in front
  of it, or sharing a line with other code, is left in place. A file that holds more than
  one migration class is kept.
- **Encoding.** Designer files are read as UTF-8 (a byte-order mark is kept). A file that
  is not valid UTF-8 (a legacy code page) is read as Latin-1, so every byte outside the
  removed lines is written back unchanged.
- **The newest files stay.** The newest `--keep-last` files (at least 2) are never trimmed,
  so `migrations add` and `migrations remove` keep working.
- **One context per run.** Run the tool once per `DbContext` (`--context`).

### Platform

- **EF Core 11 only** in v1, with SQL Server, SQLite or PostgreSQL (Npgsql). One provider per
  migration set; multi-provider migration sets in one project are not supported.
- **C# only.** No VB.NET or F# migrations.
- **Upgrading EF Core.** The proof holds for the EF Core and provider versions it ran
  with. Run `verify` after every upgrade; if it fails, `restore --all` and trim again.
- **Build time and disk.** `trim` builds the project several times in a full checkout of
  the repository, so it needs the disk space and the NuGet access of a normal build.

## Undoing a trim

```bash
dotnet ef-trim restore --project src/MyApp.Data --all
```

Or revert the commit that trimmed the files. Both give you the original files back.

## Compared with other tools

| Project | Approach |
|---|---|
| [EfMigrationPack](https://github.com/OliveInnovations/EfMigrationPack) | Packs migrations |
| [designerless-migrations](https://github.com/moberghr/designerless-migrations) | Does not generate Designer files for new migrations |
| [msbuild.entityframeworkcore.removedesignercompilation](https://github.com/michelz/msbuild.entityframeworkcore.removedesignercompilation) | Excludes Designer files from compilation |

`efcore-migration-trimmer` works on your **existing** history and proves equivalence
with a SQL diff on SQL Server, SQLite and PostgreSQL.

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](https://github.com/deliverit-solutions/efcore-migration-trimmer/blob/main/CONTRIBUTING.md) and the
[Code of Conduct](https://github.com/deliverit-solutions/efcore-migration-trimmer/blob/main/CODE_OF_CONDUCT.md). Report security issues as described in
[SECURITY.md](https://github.com/deliverit-solutions/efcore-migration-trimmer/blob/main/SECURITY.md), not in public issues.

## License

[MIT](https://github.com/deliverit-solutions/efcore-migration-trimmer/blob/main/LICENSE) © deliverIT Solutions sp. z o.o.
