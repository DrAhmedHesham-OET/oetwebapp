# SESSION STATE

Session: recalls-word-lists-2026-12-01
Goal: Owner (30 Nov 2026 PDF "Listening Recalls Implementation Updates"): accurate filter counts, merge repeated words, add Compound Words and Hyphenated Words, preserve all data and access; ship, apply, verify live, report.
Mode: execute
Updated: 2026-11-30T20:00:00Z
Branch: main
HEAD: 57f1a7fa7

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

- [ ] AC-1 Every filter number equals the list it opens (live check on a paid and a free test account).
- [ ] AC-2 Recommended duplicate pairs merged; per-set occurrences unchanged; learner data on the kept word.
- [ ] AC-3 Compound and Hyphenated Words live; access tables unchanged; report given to the owner.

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
| build | build-images.yml | .github/workflows/build-images.yml | PENDING |
| deploy | production-deploy.yml | .github/workflows/production-deploy.yml | PENDING |

## Blockers

- None.

## Next action

1. Commit explicit paths, `node scripts/ship/ship.mjs`, then run `recalls-learner-check` with word_lists=preview.
