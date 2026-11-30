# SESSION STATE

Session: recalls-word-lists-2026-12-01
Goal: Owner (30 Nov 2026 PDF "Listening Recalls Implementation Updates"): accurate filter counts, merge repeated words, add Compound Words and Hyphenated Words, preserve all data and access; ship, apply, verify live, report.
Mode: done
Updated: 2026-11-30T20:25:00Z
Branch: main
HEAD: b96f2475b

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

Listening Recalls: counts from the same data as the list, one word once, two new word lists, nothing lost.

## Acceptance criteria

- [x] AC-1 Every filter number equals the list it opens (run 46503308779: 336 passed, 0 failed).
- [x] AC-2 57 pairs merged (run 46503124861); per-set occurrences unchanged; no learner data lost (snapshots).
- [x] AC-3 66 Compound and 23 Hyphenated Words live; access tables identical; Resume checks 34/34 (run 46503644749); report written.

## Decisions (do not revisit)

- D-1 Owner popup 1 Dec: merge pairs sharing recall set AND category; keep the most recalled form (tie: singular).
- D-2 `sore=sores` kept apart (different meanings), admin tunable.
- D-3 Pre-change backup: VPS /root/oet-backups/recalls-word-lists/recalls-20261130T192521Z.dump.

## Touched files

| Path | Change |
| --- | --- |
| backend Services/Recalls/**, VocabularyService, AdminService.ContentAdmin, endpoints, migration 20270319090000 | edit + new |
| app recalls/vocabulary pages, admin vocabulary pages, lib | edit |
| scripts/qa/recalls-word-lists-check.mjs, recalls-learner-check.yml, docs, AGENTS.md | new + edit |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| build | build-images.yml | run 46497918591 | PASS |
| deploy | production-deploy.yml | run 46499839449 | PASS |

## Blockers

- None.

## Next action

1. Wait for the owner's screen check and decisions listed in
   `docs/reports/2026-11-30-listening-recalls-counts-duplicates-word-lists-report.pdf`.
