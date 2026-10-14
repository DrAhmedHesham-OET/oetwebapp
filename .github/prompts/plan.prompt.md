---
agent: agent
description: Create a phased implementation plan before writing any code
---

# Implementation Planner

Before writing any code for this feature/task, produce a structured plan.

## Steps

1. **Clarify the goal** — restate the requirement in one sentence; flag any ambiguities.
2. **Research first** — identify existing utilities, libraries, or patterns in the codebase that can be reused. Do not reinvent what already exists.
3. **Identify dependencies** — list external packages, APIs, environment variables, or database changes needed.
4. **Break into phases** — structure work as ordered phases, each independently shippable:
   - Phase 1: Core data model / schema changes
   - Phase 2: Business logic
   - Phase 3: API / integration layer
   - Phase 4: UI / consumer layer
5. **Identify risks** — note anything that could block progress or cause regressions.
6. **Define done** — list the exact acceptance criteria the owner can check by hand on the live product, plus: compiles in Build images, live health green after Deploy production, docs updated. This repo has no tests (owner directive): never plan one, and write "not tested - owner QA".

## Output Format

```
## Goal
[One-sentence summary]

## Reuse Opportunities
- [Existing utility/pattern]

## Dependencies
- [Package / API / env var]

## Phases
### Phase 1 — [Name]
- [ ] Task A
- [ ] Task B

### Phase 2 — [Name]
...

## Risks
- [Risk and mitigation]

## Definition of Done
- [ ] Compiles in Build images; live health green after Deploy production
- [ ] Owner-checkable acceptance criteria listed; report says "not tested - owner QA"
- [ ] Typecheck and lint clean in the CI `language-checks` job (never run locally)
- [ ] Docs updated if public API changed
```

Follow `AGENTS.md` and the matching `.github/instructions/` files throughout; reuse existing helpers and patterns.
