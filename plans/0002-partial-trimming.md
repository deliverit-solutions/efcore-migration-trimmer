# 0002: Partial trimming

- Status: done
- Date: 2026-12-09

## Goal

Files that the whole-file loop keeps (their SQL changes without the full model) still hold
the full model, although EF Core only needs the entities that the migration touches. Keep
only those entities and remove the rest, under the same byte-for-byte SQL proof.

## Measurement (prototype, integration fixtures, Step01 to Step10)

A text-based prototype kept, for every file the loop keeps, the entities mapped to the tables
of Up(N) and Down(N+1) plus their foreign-key principals and TPH relatives, and removed
navigations whose relationships were gone. All 52 scripts per provider (up, down, default and
idempotent) stayed byte-identical on the first try. A negative control (trimming Step10
completely) was detected ("There is no entity type mapped to the table 'shop.Product'").

| Provider | Lines | Whole-file trimming removes | With partial trimming |
|---|---|---|---|
| SQL Server | 2212 | 496 | 1318 |
| PostgreSQL | 2169 | 629 | 1434 |
| SQLite | 2029 | 555 | 1376 |

The fixture model has 5 to 8 entities; larger models should gain more (not measured).

## Scope

In:
- The harness reports the tables of every migration's `UpOperations` and `DownOperations`
  (from typed operations, not from parsing source).
- A Roslyn `PartialTrimmer`: entity to table map from `ToTable`/`SplitToTable`, closure over
  entity names referenced in kept statements (foreign keys, base types, join entities),
  derived types of kept base types, entities that share a table, entities without a table
  mapping always kept; removal of top-level `Navigation("...")` statements whose relationship
  is gone.
- A second pass of the trim loop over the files the first pass restored. A file whose
  partial version changes SQL (or does not build) goes back to its full version.
- `restore` accepts a partially trimmed file (its entity statements must be a subset of the
  full file's); `--no-partial` turns the second pass off.

Out:
- Removing single properties, indexes or annotations inside a kept entity.
- Partial trimming of the newest `--keep-last` files.

## Steps

1. Harness: tables per migration in `migrations.json`; `SqlSnapshot` carries them.
2. `PartialTrimmer` with unit tests (closure, TPH, owned types, navigations, comments).
3. `trim`: second pass, report ("partial: keeps X, Y"), `--no-partial`.
4. `restore`: subset check instead of "no entity statements".
5. Fixtures: TPT and table splitting steps for all providers; integration tests.
6. Docs: README, spec sections 7 and 11, ADR-0003, CHANGELOG, roadmap.

## Acceptance criteria

- All integration tests pass on the three providers; `verify` and `restore` work on partially
  trimmed files; `migrations add`/`remove` still work (SQLite).
- The report shows which entities each partially trimmed file keeps.

## Result (integration fixtures, 18 migrations, Step01 to Step15)

| Provider | Lines | Whole files | Partial | Removed in total |
|---|---|---|---|---|
| SQLite | 3729 | 1111 | 1350 | 2461 (66%) |
| SQL Server | 4116 | 1430 | 1135 | 2565 (62%) |
| PostgreSQL | 3963 | 1497 | 1118 | 2615 (66%) |

All integration tests pass on the three providers, including TPT (Step14) and table splitting
(Step15). Decisions: [ADR-0003](../docs/decisions/0003-partial-trimming.md).

## Risks and open questions

- Mappings the fixtures do not cover (TPC, entity splitting, views, keyless types): the
  closure is conservative and the SQL diff decides; uncovered cases fall back to full files.
- One or two extra build and SQL passes per run.
