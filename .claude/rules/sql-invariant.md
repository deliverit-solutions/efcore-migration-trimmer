---
paths:
  - "src/**/*.cs"
  - "src/**/*.csproj"
---

# SQL invariant (tool source)

- The output of `trim` must generate byte-identical SQL for every migration, up and down,
  compared with the baseline. When in doubt, keep the full Designer file.
- Decisions come from the SQL diff, not from static analysis. Static analysis may only
  propose candidates or explain a "kept" reason.
- Never open a `DbConnection`, never call `Database.Migrate()`/`EnsureCreated()`. SQL comes
  from `IMigrator.GenerateScript` (or `dotnet ef migrations script`) only.
- Up(N) differs or throws → keep Designer N. Down(N) differs or throws → keep Designer N-1.
  The newest `--keep-last` files (default 3, minimum 2) are never candidates.
- The Roslyn rewriter removes only `modelBuilder.Entity(...)` statements in
  `BuildTargetModel`; partial trimming (ADR-0003, ADR-0004) also removes statements directly
  inside kept entity lambdas (properties, indexes, seed data, stale `Navigation("...")` calls). It keeps `[DbContext]`, `[Migration]`, the class, the method,
  `#pragma` lines and model-level calls (annotations, sequences, `ProductVersion`).
  It never touches `Up`, `Down`, the snapshot or non-Designer files.
- All experiments run in a temporary `git worktree`. It gets the committed files, plus the
  tracked files of initialized submodules and the `--include` paths, read from the user's
  tree. The user's tree changes only in the final copy step, and not at all with `--dry-run`
  or `verify`. Clean up worktrees on every
  exit path, including exceptions and Ctrl+C.
- Baseline SQL is generated twice. A script that differs between the runs stops the run with
  exit code 2, unless its migration is one the scanner flags as reading the environment. Such a
  file and the previous one are always kept in full, so the script is left out of every
  comparison, with a warning. `verify` also leaves out differences in those migrations when
  the model the script uses is not trimmed.
- Exit codes are a public contract: 0 ok, 1 SQL differs, 2 usage/precondition, 3 build.
- `designer-trim.json`: sorted keys, one entry per line, `version` field; a manifest
  format change bumps `version` and keeps reading the old one.
- Every claim about EF Core internals in comments cites `dotnet/efcore` `release/11.0`.
