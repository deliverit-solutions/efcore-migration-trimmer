# 0004: Designer formats, provider coverage, trimming depth, large histories, speed

- Status: done
- Date: 2026-12-09

## Goal

Make sure trimming works on what real histories contain, trim a little deeper, measure the
tool on a long history, and then make the trimming itself faster.

## Steps

1. **Older Designer formats.** Histories span EF Core versions; files written by older
   `dotnet ef` tools look different (identity, annotations, relationships). Take each format
   from the snapshot generator tests of the `dotnet/efcore` release branches (cited), add unit
   tests for the rewriter, partial and deep trimmers, and an integration test that rewrites the
   fixture Designers into older formats before trimming.
2. **Provider and extension coverage.** New fixture steps with what the shop model lacks:
   index and key extensions (included columns, clustering, index methods), HiLo, computed and
   default SQL, comments, complex properties, primitive collections, JSON columns, triggers,
   views, keyless types, TPC, entity splitting, PostgreSQL enums.
3. **Fallback test.** An integration test where the deep version changes the SQL and the
   file falls back to whole entities.
4. **Depth experiments** (prototype and measure first, as in plan 0003): key-only entities
   without property facets and temporal mapping, seed data per entity instead of per table,
   model-level calls (needs an ADR: the spec keeps them today).
5. **Large history.** An opt-in test with about 300 migrations, reporting lines and bytes
   removed and the time per phase; results in README and docs.
6. **Speed.** Profile the tool on the large history and shorten the trimming itself (Roslyn
   code first, then the build and SQL loop).

## Acceptance criteria

- All unit and integration tests pass on the three providers; no SQL difference anywhere.
- Every Designer format and extension above is covered by a test, or listed in
  `plans/open-decisions.md` with the reason.
- README has a "Performance" section with the large-history numbers.

## Result

1. Done. The formats are cited from the `v3.1.0` to `v10.0.0` tags, because the
   `release/X.0` branches no longer exist. EF Core 6 to 10 write provider calls as
   type-qualified statements on the builder expression. `DeepTrimmer` attaches them to the
   statement they configure. Unit tests cover the 3.1, 5 and 6–10 shapes for the rewriter and
   both partial trimmers; integration tests cover SQL Server 6–10 and 3.1 and PostgreSQL 6–10.
   EF Core 1.x and 2.x shapes are untested (open decision 9).
2. Done: shop steps 27–41 on all three providers.
3. Done: `FallbackTests` (removing `HasKey` from a deep proposal forces the fallback).
   Changing a column length in the model does not work for this: operations carry their own
   column types.
4. Done ([ADR-0004](../docs/decisions/0004-trimming-inside-kept-entities.md)):
   - Key-only entities keep a bare key property and no table configuration (+0.5 points on
     SQL Server).
   - Seed data never stays (+1.1 points).
   - Together they add 1.2 to 1.6 points on the fixtures, with no SQL difference.
   - Removing model-level calls added 0.4 points and changed the SQL of four files, so it was
     rejected (open decision 10).
5. Done: `LargeHistoryTests` with a generator (`Fixtures/Library`) that writes 300 migrations
   in about 17 s instead of one `dotnet ef migrations add` per step. Results are in
   [docs/performance.md](../docs/performance.md) and the README: 94% of Designer lines
   removed at 300 migrations, `trim` in about 44 s.
6. Done. Profiling showed that Roslyn work is small: across 300 files, each parse or rewrite
   step takes 0.5 to 0.9 s on one thread. The two git reads per file in planning and in
   writing the manifest took 10.1 s and 7.9 s. Git reads, parsing and rewriting now run in
   parallel (`Concurrent.Map`/`MapAsync`), and errors are reported in a fixed order. Planning
   now takes 1.8 s and writing 1.1 s, with the same output. Most of the remaining time is
   building the user's project and generating SQL. A faster SQL loop (bisecting the restore
   set) stays on the roadmap.

## Risks and open questions

- Generating 300 migrations with `dotnet ef migrations add` takes hours (one build per
  migration); the large history may need a generator that calls EF Core's own scaffolding
  services in one process.
- Older-format files are produced by a scripted rewrite of EF Core 11 output, not by older
  tools (those need older packages); the formats are cited from the release branches.
