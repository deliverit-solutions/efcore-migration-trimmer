# Performance

Measured with the opt-in large-history test (`tests/Integration/LargeHistoryTests.cs`, see
`CONTRIBUTING.md`) on 2026-12-09, before the `1.0.0` release (the code was then versioned `0.1.0-preview.1`).

## The history

`tests/Integration/Fixtures/Library` generates a made-up library model, one migration per step,
in one process through EF Core's own scaffolding services. This is the code path
`dotnet ef migrations add` uses, and steps 10 and 20 were compared with it byte for byte. The
model grows to 30 entity types derived from a common base type, each with up to eight
properties. Each entity goes through ten steps:

1. create the table
2. add a column
3. widen a column
4. add a unique index
5. add a foreign key to the previous entity
6. seed rows
7. add another column
8. update a seed row
9. add a decimal column
10. rename a column

Every migration therefore has a small `Up()`, and its Designer file holds the whole model up to
that step.

Real models usually have more properties per entity than this one, so their Designer files are
larger and trimming removes a larger share of them.

## Results

Machine: 14 logical processors, Arm64, macOS. All runs used a Debug build of the tool. Builds of
the measured project ran without the C# compiler server (`UseSharedCompilation=false`), because
the sandbox the measurements ran in blocks it. With the server, rebuilding the 300 trimmed
Designer files took about 1.5 s instead of about 6 s.

| Provider | Migrations | Designer lines before | after | removed | Files trimmed whole / partially / kept | `trim` | `verify` |
|---|---|---|---|---|---|---|---|
| SQLite | 100 | 42,030 | 7,597 | 81.9% | 20 / 75 / 5 | 19.4 s | 12.6 s |
| SQL Server | 100 | 44,150 | 7,270 | 83.5% | 49 / 48 / 3 | 20.8 s | 13.6 s |
| PostgreSQL | 100 | 43,630 | 7,230 | 83.4% | 49 / 48 / 3 | 19.2 s | 13.3 s |
| SQLite | 300 | 363,010 | 23,337 | 93.6% | 60 / 235 / 5 | 41.0 s | 22.1 s |
| SQL Server | 300 | 378,370 | 22,230 | 94.1% | 149 / 148 / 3 | 43.8 s | 24.7 s |
| PostgreSQL | 300 | 373,810 | 22,110 | 94.1% | 149 / 148 / 3 | 43.6 s | 24.2 s |

In bytes, 300 migrations on SQL Server go from 12.5 MB to 0.67 MB (94.6% removed).

The kept files are the newest three (`--keep-last`). On SQLite, two more are kept because the
down script of the next migration already throws with the full files. SQLite keeps more files partially: its table
rebuilds need every column of the rebuilt table.

## Building the project after trimming

The test builds the migrations project in full (`--no-incremental`) three times before
trimming and three times after, and records the median time and the size of the built
assembly. In this model the migrations are almost the whole project, so in an application
with more code the time saved stays the same but is a smaller share of the build.

| Provider (300 migrations) | Build before | after | Assembly before | after |
|---|---|---|---|---|
| SQLite | 4.8 s | 1.4 s | 3.38 MB | 0.36 MB |
| SQL Server | 5.4 s | 1.4 s | 3.49 MB | 0.35 MB |
| PostgreSQL | 4.8 s | 1.4 s | 3.44 MB | 0.35 MB |

These builds also ran without the compiler server, so their absolute times include starting
the compiler. A build that does nothing takes about 0.6 s on this machine.

## Where the time goes

`trim` on SQL Server, 300 migrations:

| Phase | Time |
|---|---|
| Build the project in a temporary worktree (restore and full build) | 13.3 s |
| Generate the baseline SQL twice (1,200 scripts each time: up and down, default and idempotent) | 12.8 s |
| Plan (find Designer files, read git history) and trim 297 candidate files | 1.8 s |
| Build and compare SQL: 178 differences | 2.8 s |
| Restore those files, build and compare again: no differences | 8.1 s |
| Trim the restored files partially (148 files) | 0.6 s |
| Build and compare SQL: no differences | 3.2 s |
| Write the manifest and the files | 1.1 s |
| **Total** | **43.8 s** |

The building and SQL generation of the user's own project takes most of the time. The
tool's own work is planning, rewriting with Roslyn and writing the result, and it takes
about 3.5 s.

Before the trimming code was optimized, planning took 10.1 s and writing the result took
7.9 s on the same history. Both phases read git history once per file, and both now read it
for several files at a time. Designer files are now also parsed and rewritten in parallel.
Across the 300 files, parsing and rewriting with Roslyn takes about 0.5 to 0.9 s per step on
one thread.
