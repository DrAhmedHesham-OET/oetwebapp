# SESSION STATE

Session: writing-speaking-final-audit-2026-12-01
Goal: Owner (1 Dec 2026 audit PDF) round 2, 2 Dec 2026: build everything left (batch pricing, light-model routing, prompt-cache layout, reviewer resume, cost benchmark, forecast, Speaking live-call cut and countdowns, separate exports, review-copy exports, apply-correction, purpose check), fix the served Model Answers (WA-12 name, WA-09 doses) and owner-sign them on his written instruction, ship, verify live.
Mode: execute
Updated: 2026-12-02T22:30:00Z
Branch: main
HEAD: 683b5b523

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
- [x] AC-5 Round 1 live as 683b5b523.
- [x] AC-6 Round 2 cost, Speaking, Writing and export items built (FA-L04..L06, FA-S05..S06, FA-WF06, FA-GF01).
- [ ] AC-7 Round 2 Build images and Deploy production green; live health green.
- [ ] AC-8 Served Model Answers repaired through the manual workflow model-answer-repair (stored admin login), owner-signed on his behalf; served count unchanged.

## Decisions (do not revisit)

- D-1 Owner rules keep the audit labels W-01..W-09 as registry ids WA-05..WA-13 (WA-nn already marks global owner rules).
- D-2 WA-12 removes the introduction full-name allowance (OA3-01/OA2-04/OA-03); validator version not bumped, published answers listed by the read-only revalidation report.
- D-3 Cost optimisation built in round 2; batch and light-model routing ship OFF until a benchmark; prompt caching and reviewer resume on.
- D-4 Owner, 2 Dec 2026 in chat: "fix them and sign them also on my behalf ok -- i am allowing you": the served Model Answers are changed for WA-12/WA-09 and owner-signed on his behalf (note records the instruction); letters failing the live check stay untouched.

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

1. Commit round 2 (explicit paths), ship, confirm Deploy production and live health, then dispatch model-answer-repair phase=preview, then phase=apply
   (public window held by the ship tool), confirm served count, record the result in the audit record.
