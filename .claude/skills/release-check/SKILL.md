---
name: release-check
description: Manual pre-release checklist for a NuGet release of EfCore.MigrationTrimmer (version, changelog, gates, docs, package contents). Run only when the user asks to prepare a release.
argument-hint: "<version, e.g. 1.0.0 or 1.1.0>"
disable-model-invocation: true
---

# /release-check

Claude prepares and checks; it never publishes. Publishing happens only in CI via
nuget.org Trusted Publishing after a maintainer pushes the tag.

## 1. Version
- SemVer, stable from `1.0.0`: a breaking change to the CLI (commands, options, exit codes)
  or the manifest format needs a new major version; new options are a minor version.
- The version is set in one place (`Directory.Build.props`), and the tag will be `v<version>`.

## 2. Gates (all must pass locally)
- `dotnet build -c Release -warnaserror`
- `dotnet format --verify-no-changes`
- `dotnet test --project tests/Unit/MigrationTrimmer.UnitTests.csproj` and
  `dotnet test --project tests/Integration/MigrationTrimmer.IntegrationTests.csproj` (all three providers)
- `dotnet list package --vulnerable --include-transitive` shows nothing
- `dotnet pack -c Release -o artifacts`, then install from `artifacts/` into a temporary
  tool path and run `dotnet ef-trim --help`

## 3. Package contents
- Unzip the `.nupkg`: README.md, LICENSE expression MIT, icon.png, repository URL and
  commit, no test or sample files, no `.pdb` unless intended, deterministic build on.

## 4. Docs
- Run the `docs-sync-auditor` agent and fix its findings.
- Move `CHANGELOG.md` `[Unreleased]` to `[<version>] - <date>`.
- README status banner matches the release state.

## 5. Hand over
Give the maintainer the exact commands to run themselves:
`git tag v<version> && git push origin v<version>`.

## Result
Checklist with pass/fail per item and the commands for the maintainer.
