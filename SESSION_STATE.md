# SESSION STATE

Session: recalls-word-lists-2026-12-01
Goal: Owner (30 Nov 2026 PDF "Listening Recalls Implementation Updates"): accurate filter counts, merge repeated words, add Compound Words and Hyphenated Words, preserve all data and access; then add the 1 Oct to 30 Nov 2026 occurrence file without double counting; ship, apply, verify live, report.
Mode: done
Updated: 2026-11-30T21:15:00Z
Branch: main
HEAD: 2fb80f40e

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
- [x] AC-4 Increment applied once: 156 to 119 existing words, 73 to 54 new words (run 46511819208); counts check 336/336 (run 46512418516); learner data and access identical (snapshots).

## Decisions (do not revisit)

- D-1 Owner popup 1 Dec: merge pairs sharing recall set AND category; keep the most recalled form (tie: singular).
- D-2 `sore=sores` kept apart (different meanings), admin tunable.
- D-3 Pre-change backup: VPS /root/oet-backups/recalls-word-lists/recalls-20261130T192521Z.dump.
- D-4 Increment counts are added, never replaced; `antimalaria` on Antimalarial, `vibrates` on vibrate (owner popup 1 Dec). Backup: recalls-20261130T205743Z.dump.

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
| build | build-images.yml | run 46509762662 | PASS |
| deploy | production-deploy.yml | run 46510676236 | PASS |

## Blockers

- None.

## Next action

1. Wait for the owner's screen check of the new counts and words; open decisions are listed in
   `docs/reports/2026-11-30-listening-recalls-counts-duplicates-word-lists-report.pdf`.
