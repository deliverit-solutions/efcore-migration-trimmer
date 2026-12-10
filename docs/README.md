# Documentation

`docs/` describes the **current state**. Plans and open questions live in [`../plans/`](../plans/).

| File | Contents |
|---|---|
| [specification.md](specification.md) | Behavior, CLI, algorithm, manifest, tests: the source of truth |
| [project-overview.md](project-overview.md) | Problem, audience, goals, success criteria |
| [architecture.md](architecture.md) | Components, boundaries, data flow, failure handling |
| [quality-gates.md](quality-gates.md) | What blocks a merge and a release |
| [performance.md](performance.md) | Large-history measurements: lines removed, time per phase, build time and assembly size |
| [decisions/](decisions/) | Architecture Decision Records |

When a decision is made, write an ADR in `decisions/` and update the affected docs in the
same PR.
