# Roadmap

## Phase 0: Spike and bootstrap ([0001](0001-bootstrap.md)) — done
- [x] SQL-generation spike: harness in the startup project's context ([ADR-0002](../docs/decisions/0002-sql-generation.md)); host and design-time factory
- [x] Solution, `Directory.Build.props`, central package management, lock files
- [x] CI: build, format, unit tests on Linux/Windows/macOS; integration; pack smoke test
- [x] Fixtures (made-up shop model) for all three providers, 41 migrations each

## Phase 1: MVP `trim` (all or nothing per file) — done
- [x] Preconditions and git worktree handling
- [x] Roslyn rewriter for `BuildTargetModel`
- [x] Baseline with determinism check; trim/diff/restore loop; build errors restore the file
- [x] Report (trimmed, kept with reason, lines and bytes removed)
- [x] `--dry-run`, `--keep-last`, `--context`, `--exclude`, `--configuration`, `--framework`, `--build-arg`, app args
- [x] Integration tests for all three providers
- [x] Operation coverage test
- [x] Fixture cases for renames (column, table, index), DropForeignKey/DropPrimaryKey, TPT, table splitting
- [x] Fixture cases for the rest of the coverage backlog: sequences, check and unique
      constraints, AlterDatabase, DropSchema, RenameSequence (`NotYetCovered` is empty)
- [ ] Fixture for a second DbContext in one project

## Phase 2: Manifest, `verify`, `restore` — done
- [x] `designer-trim.json` read/write, reachability check from main
- [x] `verify` from manifest in a temporary worktree
- [x] `restore --migration` / `--all`
- [x] Detection and listing of environment-dependent migrations

## Phase 3: First public release (`1.0.0`)
- [x] Large-history tests and timings: generated made-up library history (100 and 300
      migrations per provider), opt-in `LargeHistoryTests`, results in `README.md`
      ("Performance") and [`docs/performance.md`](../docs/performance.md)
      ([plan 0004](0004-coverage-depth-scale.md))
- [ ] Large-history size of 1000 migrations (needs a larger library model)
- [x] Trusted Publishing policy on the nuget.org organization "deliverIT" (repository owner
      `deliverit-solutions`, repository `efcore-migration-trimmer`, workflow file `release.yml`,
      environment `nuget`; scope "Push new packages and package versions", package
      `EfCore.MigrationTrimmer` only); it stays active for 7 days until the first publish
- [ ] After `1.0.0` is on nuget.org: narrow the policy to "Push only new package versions"
- [x] Variable `NUGET_USER` (nuget.org profile name of the policy's creator, not an email)
- [x] GitHub environment `nuget`: required reviewer, no administrator bypass, deployments from `v*` tags only
- [x] Tag ruleset "release tags": only maintainers create, update or delete `v*` tags
- [x] GitHub private vulnerability reporting enabled (offered in `SECURITY.md`)
- [x] GitHub Actions on current majors, pinned to commit SHAs; checkout without stored credentials
- [x] Package project URL points to the GitHub repository; README links are absolute, so they
      work on nuget.org
- [x] Package icon (`icon.png`, 128×128)
- [x] Try on at least one large real-world history (outside this repository): 810 migrations, 806 Designer files trimmed
- [x] Decision: the first release is `1.0.0`, without a `0.x` prerelease cycle (ADR-0001)
- [ ] `v1.0.0` tag; README status banner updated (published)
- [ ] Feedback cycle after `1.0.0`

## Phase 4: Partial trimming — done ([plan 0002](0002-partial-trimming.md))
- [x] Keep selected entities: tables touched by Up(N)/Down(N+1), all entity types on those tables, FK principals and base types
- [x] Remove navigations to dropped entities
- [x] Trim inside kept entities: key-only principals, seed data, columns ([plan 0003](0003-deep-partial-trimming.md), [ADR-0004](../docs/decisions/0004-trimming-inside-kept-entities.md))
- [ ] Measure on a large real-world history (outside this repository)

## Later
- [ ] EF Core 10 support (see open decisions)
- [ ] Machine-readable output (`--json`)
- [ ] Faster loop for large histories: bisect the restore set instead of one pass per difference group
