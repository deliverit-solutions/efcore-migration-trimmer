---
name: add-fixture
description: Adds an integration fixture case (a new step of the made-up shop model plus regenerated migration histories) that exercises one EF Core migration scenario on SQL Server, SQLite and PostgreSQL. Use when the MigrationOperation coverage test fails, when a bug report needs a regression case, or when asked "add a fixture for temporal tables / TPH / AlterColumn ...".
argument-hint: "<scenario, e.g. alter-indexed-column>"
---

# /add-fixture

## 1. Define the scenario
- Name it in kebab-case (`alter-indexed-column`). State in one sentence which EF Core code
  path it exercises and cite `dotnet/efcore` `release/11.0` (file and type).
- Use a made-up domain (shop, library, blog). No real product schemas.

## 2. Build the history
- The fixtures share one model: `tests/Integration/Fixtures/Shared/ShopModel.cs`. Add the
  scenario as a new `FIXTURE_STEP` (raise `LatestStep`), so each provider's history
  (`Shop.SqlServer`, `Shop.Sqlite.Data`, `Shop.Npgsql`) gets one new migration.
- The scenario's migration must end up older than the newest `--keep-last` (3), so it is a
  trim candidate: add follow-up steps if needed.
- Regenerate the histories with `tests/Integration/Fixtures/generate-migrations.sh`
  (`dotnet ef migrations add` per step, ~25 min), never by hand. Commit generated files
  unchanged, except the patches the script documents (`Sql()`, `DropSchema`).

## 3. Assertions
- Per provider (existing `TrimTests`): `trim` gives zero SQL diff (up and down, default and
  idempotent), `verify` passes, `restore` gives byte-identical files.
- SQLite additionally (`DatabaseTests`): an empty database migrates to the latest, a
  part-way database with rows upgrades and rolls back, `migrations add`/`remove` work.
- If the scenario forces a file to be kept, assert the "kept" reason in the report.
- Check the kept count in `Trim_keeps_sql_identical_and_restore_brings_back_the_original_files`.

## 4. Coverage
- `OperationCoverageTests` reads the operations from the committed fixture migrations; it
  needs no table. Remove an operation from `NotYetCovered` once a fixture covers it.
- Run the integration tests:
  `dotnet test --project tests/Integration/MigrationTrimmer.IntegrationTests.csproj`
  (~7 min, no database or containers). In the Claude Code sandbox run the test assembly
  directly and filter with `-class` / `-method`:
  `dotnet tests/Integration/bin/Debug/net11.0/MigrationTrimmer.IntegrationTests.dll -class "MigrationTrimmer.IntegrationTests.TrimTests"`.

## Result
List the files added, the operations covered and the test output (pass/fail per provider).
