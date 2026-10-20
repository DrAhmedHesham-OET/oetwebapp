# Agent domain maps

One short map per domain that tells a coding agent (Claude, Codex, OpenCode, Copilot, Gemini) **where the truth
lives** before it touches that domain. Load only the map for your task, then read the sources it names.
A map points; it never restates a rule. If a map and its source disagree, the source wins and the map is the bug.

| Map | Load before touching |
| --- | --- |
| [scoring-and-grounding.md](scoring-and-grounding.md) | scores, pass marks, grades, rulebooks, the grounded AI gateway, grading provider order |
| [writing.md](writing.md) | Writing tasks, grading, validator, Model Answers, Paper-Based, Writing UI |
| [speaking.md](speaking.md) | Speaking grading, rubric, live voice / roleplay, calibration, Speaking UI |

## Which source wins

1. **The item's own source material** (Writing case notes / source PDF) for anything about that item.
2. **Owner directives** in `AGENTS.md` and the rule docs each map names.
3. **What production actually runs**: an admin-saved database row (a published rulebook version, the saved AI
   pipeline order, a runtime setting) overrides the repo default for the same thing. Code defaults only seed it.
4. **Code** in the canonical helpers and services: what the platform does.
5. **Docs that describe behaviour.** When a doc and the code disagree, the code is what runs; when either
   disagrees with an owner directive, report it as a defect instead of picking one.
6. **Dated records** (audits, calibration reports, post-mortems, `*-2026-*.md`): history; check the date.
7. **Generated bundles and indexes** (`repomix-output.*`, the CodeGraph index in `.codegraph/`): navigation aids only,
   never authority. CodeGraph returns current source but can lag an edit by a few seconds (`AGENTS.md` "CodeGraph
   local index exception").

## Keeping the maps true

- `pnpm run ship:gate` runs `scripts/agent/verify-agent-maps.mjs`: every path a map names (a relative link, or a
  code span starting with a top-level folder) must exist, and this index must link every map. A rename that
  breaks a map fails the push, so the agent making the rename fixes the map in the same commit.
- Write a deleted or planned file in plain text, never as a link or code span. All test code was deleted on
  2026-10-08, so `*Tests.cs` names quoted in older docs are history, not files.
- The maps are hand-maintained on purpose. Generating them would be local compute (forbidden by `AGENTS.md`)
  or a CI job writing to `main`, and a generated summary can silently contradict the rule it summarises.
- Add a map only when a domain has authoritative sources an agent would otherwise have to hunt for, and add it
  to the table above.
