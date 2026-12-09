---
name: add-fixture
description: Adds an integration fixture (a small made-up model plus a migration history) that exercises one EF Core migration scenario on SQL Server, SQLite and PostgreSQL. Use when the MigrationOperation coverage test fails, when a bug report needs a regression case, or when asked "add a fixture for temporal tables / TPH / AlterColumn ...".
argument-hint: "<scenario, e.g. alter-indexed-column>"
---

# /add-fixture

## 1. Define the scenario
- Name it in kebab-case (`alter-indexed-column`). State in one sentence which EF Core code
  path it exercises and cite `dotnet/efcore` `release/11.0` (file and type).
- Use a made-up domain (shop, library, blog). No real product schemas.

## 2. Build the history
- In `tests/Integration/Fixtures/<scenario>/`, create one migration set per provider.
- The history needs at least `--keep-last + 2` migrations so something is a trim candidate,
  and the interesting migration must be older than the newest `--keep-last`.
- Generate migrations with `dotnet ef migrations add` against the fixture's context, never
  by hand. Commit generated files unchanged.

## 3. Assertions (all providers)
- `trim` then SQL diff is empty (up and down, every migration).
- An empty database migrates to the latest migration.
- A database at a middle migration, seeded with rows, upgrades to the latest.
- `migrations add` and `migrations remove` work after trimming.
- If the scenario forces a file to be kept, assert the "kept" reason in the report.

## 4. Coverage
- Map every `MigrationOperation` subclass the fixture produces in the coverage test's table.
- Run `dotnet test tests/Integration --filter <scenario>`; SQL Server and PostgreSQL need Docker.

## Result
List the files added, the operations covered and the test output (pass/fail per provider).
