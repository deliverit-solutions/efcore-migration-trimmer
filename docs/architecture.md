# Architecture

Status: implemented (`1.0.0`). Behavior is defined in [specification.md](specification.md);
SQL generation in [ADR-0002](decisions/0002-sql-generation.md).

## Components

| Component | Responsibility |
|---|---|
| CLI (`TrimmerApp`) | Commands `trim`, `verify`, `restore`; options, exit codes, report |
| `Infrastructure/GitRepository` | Clean-tree check, temporary worktrees, file versions at a commit, reachability from main |
| `Infrastructure/Concurrent` | Runs independent per-file work (git reads, parsing, rewriting) in parallel, results and errors in input order |
| `Infrastructure/ProcessRunner` | The one wrapper for `git` and `dotnet` processes: arguments without a shell, stdout/stderr, exit code, cancellation |
| `Reporting/` | Console output: `Terminal` (what stdout can show), `Reporter` (steps with spinner, progress bar and duration, or plain lines; `--verbose` details), `TrimReportWriter` (statistics, per-file groups with explanations) |
| `Infrastructure/Paths` | File path comparison as the file system does it (case-insensitive on Windows and macOS); the temp folder with symbolic links resolved, where worktrees and SQL output go (a worktree under macOS's `/var` → `/private/var` link loses transitive project references in restore) |
| `Infrastructure/DotnetBuild` | `dotnet build`, compiler-error parsing, project outputs via `dotnet msbuild -getProperty` |
| `Designers/SourceFile` | Reads and writes source files byte for byte (UTF-8 with or without BOM, Latin-1 for files that are not valid UTF-8) |
| `Designers/DesignerRewriter` | Roslyn-based: removes `modelBuilder.Entity(...)` statements from `BuildTargetModel` as whole lines, nothing else |
| `Designers/PartialTrimmer` | Roslyn-based: keeps the entities of given tables and their closure, removes the other entity statements and stale `Navigation(...)` calls |
| `Designers/DeepTrimmer`, `Designers/ModelNeeds` | Roslyn-based: from the columns and principal tables the operations need, keeps full entities with only the needed properties, key-only principals, and removes the rest ([ADR-0004](decisions/0004-trimming-inside-kept-entities.md)) |
| `Designers/MigrationSourceScanner` | Finds Designer files (`[Migration]` + `BuildTargetModel`) and environment-dependent `Up`/`Down` code |
| `Sql/HarnessRunner` | Starts the harness with the startup project's deps.json/runtimeconfig.json; reads the scripts |
| `MigrationTrimmer.Harness` | Runs inside the user's project: `DbContextActivator` + `IMigrator.GenerateScript` per migration and direction; lists the tables of each migration's operations and how each operation uses them (columns, data, principal) |
| `Sql/SqlSnapshot`, `Commands/RestorePlanner` | Byte-for-byte comparison; up(N) → keep N, down(N) → keep N-1 |
| `Commands/Workspace` | The temporary worktree: build, generate SQL, map paths; removed on dispose |
| `Commands/WorktreeInputs` | Copies the files of initialized submodules and the `--include` paths into the worktree; explains a build that fails there |
| `Commands/TrimCommand` | Planning (keep-last, exclude, environment, baseline errors, main branch), trim loop, apply |
| `Manifest/TrimManifest` | Reads and writes `designer-trim.json` (sorted, one entry per line, versioned) |

## Data flow (`trim`)

```
user tree ──(preconditions)──► temp git worktree
                                  │
                                  ├─ build + harness → baseline SQL (×2, determinism check)
                                  ├─ rewriter: trim every candidate
                                  ├─ loop: build → SQL → diff → restore offenders
                                  ├─ deep trimmer: restored files keep only needed entities,
                                  │    properties and keys
                                  ├─ loop again for those files
                                  └─ files that still differ: partial trimmer (whole entities), loop
                                  │
user tree ◄──(copy trimmed files + manifest, unless --dry-run)──┘
```

## Boundaries

- The tool runs the user's design-time code (startup project, `IDesignTimeDbContextFactory`)
  in a separate process, never in its own process.
- No database connection anywhere. SQL generation uses EF's migrator in script mode only.
- The user's working tree changes only at the final copy step of `trim` and in `restore`.

## Failure handling

- Any exception, Ctrl+C or non-zero child process: remove the temporary worktree, leave the
  user's tree untouched, return exit code 2 or 3 (1 when SQL differs and no trimmed file
  explains it).
- Build error in the loop: restore the file named in the compiler output and continue.
- Non-deterministic baseline: stop with exit code 2 and show the differing migration, unless
  the migration reads the environment (its file and the previous one are kept; the script is
  left out of the comparison with a warning).

## SQL generation

Decided in [ADR-0002](decisions/0002-sql-generation.md): a prebuilt harness, shipped in the
tool package under `harness/`, started with the startup project's dependency context.
