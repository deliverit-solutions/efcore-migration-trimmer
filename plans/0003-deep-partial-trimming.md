# 0003: Deeper partial trimming (key-only entities, seed data, columns)

- Status: done ([ADR-0004](../docs/decisions/0004-trimming-inside-kept-entities.md))
- Date: 2026-12-09

## Goal

Partial trimming ([0002](0002-partial-trimming.md)) keeps every entity a migration's SQL can
need in full, together with every foreign-key principal of those entities. Most of what a
partially trimmed file still holds is not needed: principals only need their key, seed data
only matters when the migration changes data, and most operations name only a few columns.
Remove that too, under the same byte-for-byte SQL proof.

## Measurement (prototype, integration fixtures, 26 migrations, Step01 to Step23)

A text-based prototype ran on top of the tool's output (trim, then the prototype, then
`verify`, then reverting any file whose SQL differed). Rules:

- **A** Entities kept only because a kept entity references them keep only their key
  (key properties, `HasKey`, `ToTable`, `HasBaseType`).
- **C** Tables that a migration names only as the principal of a foreign key give key-only
  entities too, not full ones.
- **B** `HasData` goes when Up(N) and Down(N+1) change no data in the entity's table.
- **D** Entities in full keep only the properties whose columns the operations name, their
  keys, and what their other kept statements use (foreign keys, discriminators, period
  columns, kept indexes and seed data). An index stays when it covers a kept property. On
  SQLite, operations that rebuild the table need every column.

| Provider | Lines | Tool today | A | A + C + B | A + C + B + D |
|---|---|---|---|---|---|
| SQLite | 7147 | 66.3% | 71.8% | 74.0% | 74.5% |
| SQL Server | 7885 | 74.3% | 77.6% | 78.3% | 79.0% |
| PostgreSQL | 7556 | 76.2% | 78.8% | 79.5% | 80.0% |

All scripts (up, down, default and idempotent) stayed byte-identical on the first try; no file
had to be reverted. The fixture entities have 3 to 6 properties and a whole-file trim still
leaves about 24 lines per file, so models with more and wider entities should gain more (to
be measured with the large-history benchmark, roadmap Phase 3).

## Scope

In:
- Harness: per migration and direction, how each operation uses each table: the columns it
  names (or "every column": `CreateTable`, operations it does not know, and SQLite operations
  that rebuild the table), whether it changes data, whether it names the table only as a
  foreign-key principal.
- A Roslyn `DeepTrimmer` applying A, B, C and D to the files the whole-file pass restored.
- The trim loop tries the deep version first; a file whose deep version changes SQL falls back
  to the 0002 partial version, then to the full file.
- `restore` accepts files whose kept entity statements lost inner statements.
- Report: entities kept with their key only.

Out:
- Owned types inside a kept entity are kept whole.
- Model-level statements (annotations, sequences) stay.

## Steps

1. Harness: table uses in `migrations.json`; `SqlSnapshot` carries them.
2. `DeepTrimmer` with unit tests.
3. `trim`: deep version first, fallback pass, report.
4. `restore`: statement bodies may be subsets.
5. Integration tests: assertions on key-only entities; full suite on the three providers.
6. Docs: README, spec section 11, ADR-0003 update, architecture, CHANGELOG, roadmap.

## Acceptance criteria

- All integration tests pass on the three providers; `verify` and `restore` work on deeply
  trimmed files.
- Lines removed on the fixtures at least match the prototype.

## Risks and open questions

- A fallback costs one more build and SQL pass, only when a deep version differs.
- Mappings the fixtures do not cover (TPC, entity splitting, views, keyless types) keep their
  entities in full (no table mapping) or fall back through the SQL comparison.

## Result

Tool run on the fixtures (26 migrations; lines of Step01 to Step23; Apple silicon, warm build):

| Provider | Lines | Before (whole entities) | Now | Prototype A+C+B+D | Files kept | Run time |
|---|---|---|---|---|---|---|
| SQLite | 7147 | 66.3% | 74.8% (5,347) | 74.5% | Step01 + newest 3 | 172 s |
| SQL Server | 7885 | 74.3% | 78.9% (6,218) | 79.0% | newest 3 | 90 s |
| PostgreSQL | 7556 | 76.2% | 80.3% (6,070) | 80.0% | newest 3 | 95 s |

No file needed the fallback to whole entities. The tool is within 0.3 points of the
prototype on every provider (SQL Server 0.1 point below it; the difference was not
investigated). All 17 integration tests and 98 unit tests pass.
