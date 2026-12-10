# Quality gates

Status: enforced by [`.github/workflows/ci.yml`](../.github/workflows/ci.yml).

## Blocking every PR

| Gate | Command | Pass |
|---|---|---|
| Build | `dotnet build MigrationTrimmer.slnx -c Release` (warnings are errors) | no warnings, no errors |
| Format | `dotnet format MigrationTrimmer.slnx --verify-no-changes` | no changes |
| Unit tests | `dotnet test --project tests/Unit/...` | all pass |
| Integration (SQLite, SQL Server, PostgreSQL) | `dotnet test --project tests/Integration/...` | trim → zero SQL diff, `verify` passes, `restore` gives byte-identical files; SQLite databases (empty and part-way with data) upgrade and roll back; `migrations add`/`remove` work |
| Operation coverage | reflection test over `MigrationOperation` subclasses | every operation has a fixture case or is in the explicit backlog list |
| Pack smoke test | `dotnet pack`, install from local feed, `dotnet ef-trim --help` | exit code 0 |
| Locked restore | `dotnet restore --locked-mode` | lock files match |

CI runs build and unit tests on Linux, Windows and macOS, integration tests on Linux. No
containers are needed: SQL is generated without a database connection.

## Blocking a release

All of the above, plus the items below. The maintainer checks them with `/release-check`
before pushing the tag. The release workflow then checks that the tag matches the version,
restores in locked mode, checks format and vulnerable packages, builds, runs the unit and
integration tests, packs and publishes.

- `dotnet list package --vulnerable --include-transitive` reports nothing
- `CHANGELOG.md` has the version section; README status banner is correct
- Package contents checked (`/release-check`)
- Publishing only from CI with nuget.org Trusted Publishing, triggered by a `v*` tag
