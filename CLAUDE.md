# efcore-migration-trimmer: a .NET tool that trims old EF Core migration Designer files

A public, MIT-licensed `dotnet` global tool (`dotnet ef-trim`, NuGet ID `EfCore.MigrationTrimmer`).
It removes entity definitions from old `*.Designer.cs` files and proves, by a byte-for-byte
SQL diff of every migration up and down, that the generated SQL did not change.
**The one invariant behind every decision: the SQL any migration generates must not change.**

Status: `1.0.0`, implemented, tested on fixtures and on one large real-world history;
published to nuget.org from CI by the `v1.0.0` tag.
The source of truth is [`docs/specification.md`](docs/specification.md).

## Stack

- .NET 11 / C#, EF Core 11 (v1 targets EF Core 11 only)
- Providers: SQL Server, SQLite, PostgreSQL (Npgsql)
- Roslyn (syntax rewriting of Designer files), git CLI (worktrees, history)
- xUnit v3 on Microsoft.Testing.Platform; integration fixtures per provider (SQL generated offline, SQLite upgrades in memory)
- GitHub Actions; publishing only from CI via nuget.org Trusted Publishing

## Commands

```bash
dotnet build MigrationTrimmer.slnx
dotnet format MigrationTrimmer.slnx --verify-no-changes
dotnet test --project tests/Unit/MigrationTrimmer.UnitTests.csproj
dotnet test --project tests/Integration/MigrationTrimmer.IntegrationTests.csproj   # ~7 min, no DB needed
EF_TRIM_LARGE_HISTORY=300 dotnet test --project tests/Integration/MigrationTrimmer.IntegrationTests.csproj   # + 300-migration runs
dotnet pack src/MigrationTrimmer/MigrationTrimmer.csproj -c Release -o artifacts
tests/Integration/Fixtures/generate-migrations.sh   # regenerate fixture histories (~25 min)
```

In the Claude Code sandbox: set `DOTNET_CLI_USE_MSBUILD_SERVER=0`, build with `-m:1`, and run
test projects directly (`dotnet tests/Unit/bin/Debug/net11.0/MigrationTrimmer.UnitTests.dll`):
the sandbox blocks the local sockets that MSBuild nodes and `dotnet test` use, and .NET cannot
download new NuGet packages there (ask the user to run `dotnet restore`). It also blocks the
compiler server, and each compile then waits ~20 s for it. Set `UseSharedCompilation=false` in
the environment: the integration tests take ~7 min with it and ~45 min without it.

## Repository layout

```
src/MigrationTrimmer/          CLI (TrimmerApp), Commands/ (trim, verify, restore), Designers/ (Roslyn),
                               Manifest/, Sql/ (harness runner, snapshot diff), Infrastructure/ (git, dotnet)
src/MigrationTrimmer.Harness/  SQL generator run inside the user's startup project (ADR-0002)
build/Harness.targets          copies the harness into the tool's output and package
tests/Unit/                    fast tests, no processes or network
tests/Integration/             fixtures per provider, SQL diff and upgrade tests
tests/Integration/Fixtures/    made-up "shop" model, 41 migrations per provider (generate-migrations.sh);
                               Library/: generated "library" history for the opt-in large-history test
docs/                          current state: spec, architecture, quality gates, ADRs
plans/                         future: roadmap, open decisions, execution plans
```

## Conventions

- Language: everything in English (code, docs, commits, issues).
- Commits: Conventional Commits, branch per change, PR to `main`. **No Claude attribution**:
  no `Co-Authored-By` trailers, no "Generated with Claude Code" in commits, PRs, code or docs.
  Claude is mentioned only in `.claude/` and this file.
- Public repo: no names, models, schemas or migrations from commercial products in code,
  fixtures, samples, tests or issues. Use made-up domains (shop, library, blog).
- Never open a database connection from the tool. SQL comes from `IMigrator` only.
- Never edit `Up()`/`Down()`, never delete Designer files, never touch `__EFMigrationsHistory`.
- Every claim about EF Core behavior cites `dotnet/efcore` `release/11.0` (file and type).
- Facts we do not know go to `plans/open-decisions.md`, never into code or docs as guesses.
- Library versions: latest stable, checked when added; never written from memory.

## Quality gates

Build with warnings as errors, `dotnet format`, unit tests, integration tests per provider
(zero SQL diff), and a pack + install smoke test. Details: [`docs/quality-gates.md`](docs/quality-gates.md).

## Where things are

- Specification (behavior, CLI, algorithm, manifest) → `docs/specification.md`
- Architecture and component boundaries → `docs/architecture.md`
- Decisions (ADRs) → `docs/decisions/`
- Roadmap, open decisions, plans → `plans/`
- User-facing docs → `README.md`, `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`

## Working with Claude

- Rules in `.claude/rules/` load by path; `dependencies-security`, `git-and-public-repo` always.
- Skills: `/add-fixture` (new integration fixture for all providers), `/release-check` (manual pre-release checklist).
- Agents: `sql-invariant-reviewer` (read-only review of changes against the invariants),
  `docs-sync-auditor` (read-only: README/spec/CLI drift).
- `docs` = current state, `plans` = future; a decision becomes an ADR in `docs/decisions/`.
- Claude never publishes: `dotnet nuget push`, release creation and pushes to `main` are denied.
