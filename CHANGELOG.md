# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this
project follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- `dotnet ef-trim trim`: removes entity statements from old migration Designer files and keeps
  every file whose removal changes the generated SQL (up or down, byte for byte), with
  `--keep-last`, `--exclude`, `--dry-run`, `--context`, `--configuration`, `--framework`,
  `--build-arg` and `--main-branch`.
- `dotnet ef-trim verify`: compares SQL from trimmed and full Designer files under the current
  EF Core and provider versions.
- `dotnet ef-trim restore`: brings back full Designer files from git history.
- `designer-trim.json` restore manifest (version 1). Keys are validated (relative `.cs`
  paths below the manifest's directory); `restore` refuses to overwrite a file whose entity
  statements were edited after trimming.
- Both the default and the idempotent scripts are compared, up and down (on SQLite, which
  cannot generate idempotent scripts, the same error before and after counts as equal).
  Migrations whose default script throws and files with more than one migration class are kept.
- Partial trimming: files whose SQL needs their model keep only the entities of the tables
  their migration and the next one's `Down()` touch (with foreign-key principals, base and
  derived types, entities on the same table); the SQL comparison decides. `--no-partial`
  turns it off. `restore` accepts partially trimmed files.
- Partial trimming also trims inside the kept entities: foreign-key principals keep only
  their key, entities keep only the properties whose columns the migration names (with keys,
  foreign keys, discriminators and covering indexes), principals keep a bare key property,
  and seed data never stays (data operations carry their values). A file whose SQL changes
  falls back to whole entities.
- Trimming inside entities also works on Designer files written by EF Core 3.1 to 10
  (identity and other provider calls as annotations, chained calls or type-qualified calls).
- `trim`, `verify` and `restore` parse Designer files and read git history in parallel.
- A second `trim` skips files already listed in any `designer-trim.json` under the project,
  and reports them in neither list.
- `designer-trim.json` entries must hold a full hex commit hash (40 or 64 digits) and a
  64-digit sha256; other values are rejected before they reach git.
- `restore` in a clone without the full history asks for it, like `verify`.
- Designer files that are not valid UTF-8 (a legacy code page) are trimmed too and written back
  byte for byte outside the removed lines; files whose entity statements cannot be removed
  safely are kept with a reason.
- Ctrl+C and SIGTERM stop gracefully and remove the temporary worktree.
- Migrations whose `Up`/`Down` read the environment (`ActiveProvider`, configuration, files,
  the current time, random values) are kept with a warning, together with the previous file.
- Baseline SQL is generated twice; non-deterministic output stops the run, except in
  migrations that read the environment: they keep their full files and the unstable script is
  left out of the comparison with a warning (also in `verify`).
- Arguments after `--` are passed to the application (as with `dotnet ef`).
- Exit codes: 0 ok, 1 SQL differs, 2 usage or precondition, 3 build error.
- Support for SQL Server, SQLite and PostgreSQL (Npgsql) with EF Core 11.
