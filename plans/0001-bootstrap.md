# 0001: SQL-generation spike and repository bootstrap

- Status: done (ADR-0002; solution, tests and CI in place)
- Date: 2026-12-08

## Goal

Prove that a published .NET tool can generate up/down SQL for every migration of a user's
project without referencing it at compile time, then set up the solution and CI around it.

## Scope

In:
- Spike: generated harness (option A) and `dotnet ef migrations script` (option B)
- Solution skeleton, build settings, CI with the PR gates
- Sample apps for SQL Server, SQLite and PostgreSQL (made-up domain)

Out:
- Trim loop, rewriter, manifest (Phase 1–2)
- Publishing to nuget.org

## Steps

1. **Samples.** `samples/Shop.<Provider>`: a small made-up model with ~10 migrations per
   provider. One with host-based setup, one with `IDesignTimeDbContextFactory`.
2. **Spike A (harness).** Generate a console project into a temp folder that references the
   sample's migrations and startup projects; resolve `IMigrator` the way `dotnet ef` does
   (design-time services, host or factory); call `GenerateScript(from, to)` for each
   migration up and down; write one file per migration; capture exceptions per migration.
3. **Spike B (`dotnet ef`).** Same output with `dotnet ef migrations script <from> <to> --no-build`.
4. **Compare.** Byte-identical output between A and B; run time per 100 migrations; works
   with app args (`-- <args>`); behavior on a broken migration.
5. **Decide.** Record the result as ADR-0002; update `docs/architecture.md`.
6. **Solution.** `src/MigrationTrimmer` (tool), `src/MigrationTrimmer.Harness`,
   `tests/Unit`, `tests/Integration`; `Directory.Build.props` (nullable, warnings as errors,
   deterministic, SourceLink), `Directory.Packages.props`, lock files, `global.json`.
7. **Tool packaging.** `PackAsTool`, `ToolCommandName=dotnet-ef-trim`,
   `PackageId=EfCore.MigrationTrimmer`, README and MIT license expression in the package.
8. **CI.** `.github/workflows/ci.yml`: build, format, unit tests on Linux/Windows/macOS;
   integration tests with SQL Server and PostgreSQL containers on Linux; pack + install smoke test.

## Acceptance criteria

- Spike output for all samples is deterministic (two runs, identical bytes).
- Both setups (host, design-time factory) work.
- ADR-0002 records the chosen approach with measurements.
- CI is green on an empty-but-real tool that prints `--help`.

## Risks and open questions

- Loading the user's startup project may need the same MSBuild properties `dotnet ef` uses
  (target framework, runtime config, deps file). The harness may have to copy them.
- Tools pinned to an SDK: decide `rollForward` so the tool runs on newer .NET 11 SDKs.
- Container tests in a restricted development sandbox: see open decisions #6 and #8.
