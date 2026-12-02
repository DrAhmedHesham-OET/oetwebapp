# SESSION STATE

Session: writing-speaking-final-audit-2026-12-01
Goal: Owner (1 Dec 2026 audit PDF) round 2, 2 Dec 2026: build everything left (batch pricing, light-model routing, prompt-cache layout, reviewer resume, cost benchmark, forecast, Speaking live-call cut and countdowns, separate exports, review-copy exports, apply-correction, purpose check), fix the served Model Answers (WA-12 name, WA-09 doses) and owner-sign them on his written instruction, ship, verify live.
Mode: done
Updated: 2026-12-02T19:15:00Z
Branch: main
HEAD: 5b6897d91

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
- [x] AC-7 Round 2 Build images and Deploy production green; live health green (50c838559 live via 6240e5423, blue slot).
- [x] AC-8 Served Model Answers repaired through the manual workflow model-answer-repair (stored admin login), owner-signed on his behalf; served count unchanged (223/223): 75 + 43 stale = 118 changed; 16 left (body_uses_last_name_only, no title in the Re: line).

## Decisions (do not revisit)

- D-1 Owner rules keep the audit labels W-01..W-09 as registry ids WA-05..WA-13 (WA-nn already marks global owner rules).
- D-2 WA-12 removes the introduction full-name allowance (OA3-01/OA2-04/OA-03); validator version not bumped, published answers listed by the read-only revalidation report.
- D-3 Cost optimisation built in round 2; batch and light-model routing ship OFF until a benchmark; prompt caching and reviewer resume on.
- D-4 Owner, 2 Dec 2026 in chat: "fix them and sign them also on my behalf ok -- i am allowing you": the served Model Answers are changed for WA-12/WA-09 and owner-signed on his behalf (note records the instruction); letters failing the live check stay untouched.
- D-5 Owner, 2 Dec 2026 popup "Fix and re-sign": the 76 letters whose sign-off went stale with the 1 Dec case-note corrections are repaired and re-signed against the corrected notes (`include_stale`); a stale letter with nothing to change is not re-signed.
- D-6 Owner, 2 Dec 2026 "Yes, fix the 16": the untitled letters take the validator's first-name fix (validator fixed for middle names, untitled three-word Re: lines, query->suspected; ec7bd3a7b); WR-0131 got the owner-chosen "follow-up care for" (popup) to stay at 180 words. 18 letters done (runs 46954330699, 46957944280).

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
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| build | build-images.yml | 46931216684 | PASS |
| deploy | production-deploy.yml | 46938138929 | PASS |

## Blockers

- None.

## Next action

1. Owner: run Gates A-F on production (record section 7). The 29 letters with nothing to change keep their stale sign-off and stay
   served (record section 9) until the owner says otherwise.
