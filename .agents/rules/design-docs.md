---
trigger: always_on
description: Design doc location and change process to prevent drift
---

# Design docs

## Locations

- Canonical design: `docs/design.md` (Japanese pair `docs/design.ja.md`). English is the source of truth; update both in the same PR
- Roadmap: `docs/roadmap.md` (open work only)
- Conventions: `docs/conventions.md`
- Language: `docs/language.md`
- Gap matrix: `docs/competitive-gap.md` (English only)
- Caller notes: `docs/graft-core.md` (English only)
- `.dev/` is local scratch and is gitignored. Do not put lasting decisions there

## Changing the design

- **Contract / public API / semantics:** open a Design Issue and update the canonical design doc first; merge before implementation issues
- **Docs-only clarifications** (typos, wording, examples): may ship in the same PR as code
- Do not implement first and update the design later

When implementing, follow the canonical design doc. If code and design conflict, stop and fix the design via the process above.

## Judge the current optimum

The design doc records a decision made at that time. It is not proof that the decision is still the best one.

When proposing or defending a design:

- Recommend the best solution for the problem as it stands now
- Do not cite an existing sentence as the reason to keep that shape
- Do not add public API only so an older shape can stay
- If the written decision is no longer the best one, say so and change the design doc through the process above
