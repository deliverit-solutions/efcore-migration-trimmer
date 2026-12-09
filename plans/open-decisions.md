# Open decisions

## Technical

| # | Decision | Options | Recommendation | Status |
|---|---|---|---|---|
| 1 | SQL generation | A. generated harness calling `IMigrator.GenerateScript`; B. `dotnet ef migrations script --no-build` | Prebuilt harness in the startup project's context | **decided**: ADR-0002 |
| 2 | EF Core 10 support | v1 EF 11 only; add EF 10 later; multi-target from the start | Decide after the `0.x` cycle | open |
| 3 | How users upgrade client databases (affects which paths `verify` must cover) | `Migrate()`, migration bundle, idempotent SQL script | Cover all three in fixtures if feasible | open |
| 4 | Typical migration count per provider (performance target for the loop) | n/a | Collect from early users; aim for 500+ migrations | open |
| 5 | CLI parser library | System.CommandLine; Spectre.Console.Cli; hand-written | System.CommandLine (Microsoft) | **decided** |
| 6 | Real-database upgrade tests for SQL Server and PostgreSQL | containers (Testcontainers) in CI; rely on the byte-identical SQL proof | Add containers only if a provider-specific upgrade bug appears; SQLite covers real upgrades today | open |
| 7 | Stable `1.0` criteria | n/a | One release cycle on nuget.org without data-affecting bugs | open |
| 8 | Restricted development sandbox without local sockets or outbound .NET TLS | allow local sockets / trust store; keep workarounds (`-m:1`, run test dlls directly, restore outside the sandbox) | Keep workarounds | open |
| 9 | Designer files written by EF Core 1.x and 2.x | test their shapes like 3.1 to 10; leave untested | Tests cover the shapes cited from the `v3.1.0` to `v10.0.0` tags; older shapes are untested (the SQL comparison still protects them) | open |
| 10 | Model-level calls in kept files (annotations, identity defaults, sequences, collation) | remove the ones a migration does not use; keep all | Keep all: removing them gave 0.4 points on the fixtures and changed the SQL of four files (plan 0004) | **decided**: keep |

## Project data

- Enable GitHub private vulnerability reporting in the repository settings (SECURITY.md
  offers it next to contact@deliverit.pl).
- Trusted Publishing policy on the nuget.org organization "deliverIT" for this repository's
  release workflow (package ID `EfCore.MigrationTrimmer` was free on 2026-12-08).
- Package icon: add `icon.png` (128×128 or larger) at the repository root; the csproj picks it
  up automatically.
