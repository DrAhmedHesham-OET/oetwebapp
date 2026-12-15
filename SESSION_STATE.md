# SESSION STATE

Session: owner-qa
Goal: Owner QA dashboard, gated intake, isolated browser runs and fix tasks
Mode: verify
Updated: 2026-12-15T22:44:17Z
Branch: main
HEAD: 21e33cee9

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
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| web and API | build-images.yml | 49655305535 | PASS |
| initial release | production-deploy.yml | 49656577204 | PASS |
| intake | qa-intake.yml | 49657923990 | PASS |
| worker | qa-runtime.yml | 49657609881 | PASS |
| console | agent-console.yml | 49655305635 | PASS |
| final build | build-images.yml | 49659191606 | PASS |
| production serving images | production-deploy.yml | 49660577456 | PASS |
| registration, worker heartbeat and Go configuration | qa-intake.yml | 49661501059 | PASS |
| owner acceptance | Admin > QA | Awaiting owner decision in QA | NOT RUN |

## Blockers

- Browser acceptance and subscription usage are unmeasured until the owner allows a request.

## Next action

1. Only the owner decides which requests to allow in Admin > QA. See docs/ops/OWNER-QA.md for acceptance and docs/ops/OWNER-QA-DELIVERY.md for the static UI review.
