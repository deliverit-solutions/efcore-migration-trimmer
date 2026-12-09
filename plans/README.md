# Plans

`plans/` describes the **future**: what we intend to do and what is still undecided.
The current state lives in [`../docs/`](../docs/).

| File | Contents |
|---|---|
| [roadmap.md](roadmap.md) | Phases with checkboxes |
| [open-decisions.md](open-decisions.md) | Undecided questions |
| [0001-bootstrap.md](0001-bootstrap.md) | First execution plan: SQL-generation spike and repo bootstrap |
| [0002-partial-trimming.md](0002-partial-trimming.md) | Keep only the entities a kept Designer file needs |
| [0003-deep-partial-trimming.md](0003-deep-partial-trimming.md) | Trim inside kept entities: key-only principals, seed data, columns |
| [0004-coverage-depth-scale.md](0004-coverage-depth-scale.md) | Older Designer formats, provider coverage, depth experiments, large history, speed |

## Plan template (`NNNN-name.md`)

```md
# NNNN: <Title>
- Status: draft | accepted | in progress | done
- Date:

## Goal
## Scope (in / out)
## Steps
## Acceptance criteria
## Risks and open questions
```

When a plan is done, its decisions become ADRs in `docs/decisions/` and the docs are updated.
