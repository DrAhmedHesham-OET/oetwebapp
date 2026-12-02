# SESSION STATE

Session: writing-speaking-final-audit-2026-12-01
Goal: Owner (1 Dec 2026 PDF "OET Writing and Speaking Final Quality Audit and Acceptance Requirements"): implement every fix in sections 01-09 (owner rules W-01..W-09, letter assessment, Writing Factory, Speaking Factory, one-screen workflow, cost ledger and budgets), record evidence per gate, ship, verify live.
Mode: verify
Updated: 2026-12-02T12:00:00Z
Branch: main
HEAD: d3893a758

<!--
The current run's working memory. This is layer 2 of three:
  1. AGENTS.md / .github/instructions/**  permanent rules
  2. SESSION_STATE.md + TASKS.json         this run        <- you are here
  3. VERIFICATION.md / git / Actions runs  objective truth

Rules
- Header keys are required, and `Mode` must be plan | execute | verify | blocked | done.
- The seven H2 sections below are required and the order is load-bearing
  (`pnpm run ax:check` enforces it).
- Never tick a gate without evidence. A `PASS` row needs a run id, a workflow
  file, or `local:<command>`. Record real runs with `pnpm run ax:record`.
- Keep it short. It is working memory, not a history file.
- Two sessions writing this at once? Take the newer `Updated:` block wholesale —
  do not hand-merge. The durable, merge-safe ledger is PROGRESS.md.
-->

## Objective

Close the 1 Dec 2026 final quality audit in code; the owner runs Gates A-F on production.

## Acceptance criteria

- [x] AC-1 W-01..W-09 are registry rows WA-05..WA-13 in all 13 packs; firewall, guard, validator and self-check rows updated.
- [x] AC-2 Letter assessment: 0-word read fixed, transcript check, classifications, letter-only without score, spend estimate.
- [x] AC-3 Writing Factory and Speaking Factory fixes of sections 05-07 built.
- [x] AC-4 One-screen workflow and cost ledger with budgets built.
- [ ] AC-5 Build images and Deploy production green for this SHA; live health green.

## Decisions (do not revisit)

- D-1 Owner rules keep the audit labels W-01..W-09 as registry ids WA-05..WA-13 (WA-nn already marks global owner rules).
- D-2 WA-12 removes the introduction full-name allowance (OA3-01/OA2-04/OA-03); validator version not bumped, published answers listed by the read-only revalidation report.
- D-3 Cost optimisation (batch, cheaper routing, cache tuning) not built: needs a benchmark and owner approval.

## Touched files

| Path | Change |
| --- | --- |
| backend Services/Rulebook/**, Services/Writing/**, Services/AiCommandCentre/**, endpoints, tunables, migration 20270321090000 | edit + new |
| components/domain/admin/ai-command-centre/**, lib/api/ai-command-centre.ts, aicc-*.ts | edit + new |
| docs/canonical-rules/**, rulebooks/writing/*/rulebook.v1.json, scripts/rulebooks/build-canonical-writing-rulebooks.mjs | edit |
| docs/WRITING-SPEAKING-FINAL-AUDIT-2026-12-01.md, docs/ai-command-centre/02-REQUIREMENTS-REGISTER.md, AGENTS.md, docs | new + edit |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | NOT RUN | NOT RUN |
| build | build-images.yml | NOT RUN | NOT RUN |
| deploy | production-deploy.yml | NOT RUN | NOT RUN |

## Blockers

- None.

## Next action

1. Ship, confirm Deploy production and live health for this SHA, then the owner runs the guide in
   `docs/WRITING-SPEAKING-FINAL-AUDIT-2026-12-01.md` section 8.
