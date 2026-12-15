# SESSION STATE

Session: owner-qa
Goal: Owner QA dashboard, gated intake, isolated browser runs and fix tasks
Mode: execute
Updated: 2026-12-15T21:26:24Z
Branch: main
HEAD: 7b7062374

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

Route every shipped web change to an owner-only inbox. Approved requests run on an isolated copy.

## Acceptance criteria

- [ ] AC-1 Each web change appears once, with owner-only decisions and history.
- [ ] AC-2 Approved runs use a private copy and leave a report or a visible blocked reason.

## Decisions (do not revisit)

- D-1 Owner selected Go Flash high, simulated external services and a separate capped Docker project on the VPS.

## Touched files

| Path | Change |
| --- | --- |
| app/admin/qa, backend, qa, .github/workflows | Dashboard, queue and isolated browser worker |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | NOT RUN | NOT RUN |
| deploy | production-deploy.yml | NOT RUN | NOT RUN |

## Blockers

- None.

## Next action

1. Verify the build, promotion, intake and runtime installation for the committed revision.
