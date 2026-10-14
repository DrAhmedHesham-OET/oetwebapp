# SESSION STATE

Session: ship-visibility-fix
Goal: The ship verifies its private flip and fails loudly with a GH_TOKEN hint, prunes dead same-host holders, the stale test lines are gone, the local .claude commands follow the repo rules, and the repo ends PRIVATE with holders [].
Mode: execute
Updated: 2026-10-15T00:00:00Z
Branch: main
HEAD: 96ee8052f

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

The owner said "fix all issues you found" after the agent consolidation. Three issues remained. The repo stayed
PUBLIC after ships: a dead holder, `DESKTOP-ISMR85K#5232` (cleared 2026-10-14T21:58:38Z), blocked the flip, and an
injected non-admin `GH_TOKEN` made the private flip fail silently with HTTP 404. Five stale "tests" lines sat in the
always-on instructions. Six local `.claude/commands` files broke repo rules.

## Acceptance criteria

- [x] AC-1 `pnpm run ship` verifies the private flip; on failure it prints `SHIP_VISIBILITY_FLIP_FAILED` with the admin-login hint and exits non-zero.
- [x] AC-2 `acquireLease` prunes only dead same-host `host#pid` holders and prints `SHIP_REMOTE_HOLDER_PRUNED`; other hosts and other holder shapes are never touched.
- [x] AC-3 The public-flip error and `scripts/agent/README.md` explain the `GH_TOKEN` 404 and the prune.
- [x] AC-4 The five stale test lines in `AGENTS.md`, `.github/copilot-instructions.md` and the agentic-workflow instructions are removed.
- [x] AC-5 The six `.claude/commands` files follow the repo rules (local only: that folder is gitignored).
- [ ] AC-6 After the ship the repo is PRIVATE and `PUBLIC_WINDOW_HOLDERS` is `[]`.

## Decisions (do not revisit)

- D-1 Holder `#5232` was verified inactive (Jev 0.82) and cleared (0.97); the root-cause fix is a same-host dead-PID prune (0.91).
- D-2 Remove all five stale test lines (Jev 0.97). This supersedes D-4 of the agent-consolidation run.
- D-3 `.claude/commands`: rewrite `new-migration` per ADR 0001 (0.98) and `deploy-status` without SSH (0.97); mark `start-dev`, `api-logs`, `db-shell` and `prod-logs` owner-only (0.83-0.95).
- D-4 Unset `GH_TOKEN` only in the shell that runs the ship, never inside `ship.mjs` (Jev 0.97); verify the flip and fail loudly (0.98).
- D-5 A `--self-test` case for the prune is paused for the owner (Jev 0.58).

## Touched files

| Path | Change |
| --- | --- |
| scripts/ship/ship.mjs | edit: flip verification, dead same-host holder prune, admin-login hint |
| scripts/agent/README.md | edit: prune, GH_TOKEN 404, self-test note |
| AGENTS.md, .github/copilot-instructions.md, .github/instructions/agentic-workflow.instructions.md | edit: stale test lines removed |
| .claude/commands/ (6 files) | rewrite, local only (gitignored) |
| SESSION_STATE.md, TASKS.json, PROGRESS.md | ledger |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |

## Blockers

- None.

## Next action

1. Commit the eight owned paths by explicit path (never `git add -A`).
2. Run `pnpm run ship` with `GH_TOKEN` and `GITHUB_TOKEN` unset so the admin `gh` login drives the visibility flip.
3. Confirm the watcher ends green and prints `SHIP_VISIBILITY_PRIVATE`, then record the run ids with `pnpm run ax:record` and close AC-6.
