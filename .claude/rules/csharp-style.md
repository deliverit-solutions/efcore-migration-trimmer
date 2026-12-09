---
paths:
  - "**/*.cs"
  - "**/*.csproj"
  - "Directory.Build.props"
---

# C# style

- Nullable reference types on, `TreatWarningsAsErrors` on, `ImplicitUsings` on; set in
  `Directory.Build.props`, not per project.
- File-scoped namespaces; `sealed` classes by default; `internal` unless it is a
  deliberate public API (the tool has no public library API in v1).
- Async all the way for process and file I/O; pass `CancellationToken` and honor Ctrl+C.
- External processes (`git`, `dotnet`) go through one wrapper that captures stdout/stderr,
  exit code and timing, and never runs through a shell (no string-concatenated commands).
- Paths: `Path.Combine`/`Path.GetFullPath`; no hard-coded `/` or `\`; tests run on
  Linux, macOS and Windows.
- Console output: human-readable by default, stable and parseable with `--json` (when added).
  Errors go to stderr.
- `dotnet format` must leave no changes.
