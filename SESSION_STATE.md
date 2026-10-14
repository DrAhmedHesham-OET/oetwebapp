# SESSION STATE

Session: agent-consolidation
Goal: The repo has one OET Orchestrator agent plus four hidden specialists with full tool access, every other agent is deleted, and every reference points at the five.
Mode: done
Updated: 2026-10-14T20:18:00Z
Branch: main
HEAD: f5bc6335b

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

The owner said the 28 custom agents (8 repo, 20 user-level) perform "very very average" and asked for one
orchestrator that calls specialists when needed, then for a handful of agents with the rest deleted. This run
keeps five repo agents: OET Orchestrator (the only one in the picker) and hidden OET Explorer, Planner,
Implementer and Reviewer. None has a `tools` key, so each gets every tool. It also fixes stale test guidance.

## Acceptance criteria

- [x] AC-1 `.github/agents/` holds exactly five agents and only OET Orchestrator has `user-invocable: true`.
- [x] AC-2 The four retired repo agents, all 20 user-level agents (backup in the session folder), the `oet-security-reviewer` Codex skill and the `tdd` prompt are deleted.
- [x] AC-3 Prompts, the issue template, the agentic-workflow "Agents" section, the Codex skills and the `AGENTS.md` map point only at the five agents.
- [x] AC-4 Stale test guidance is fixed per the Jev scope call: the workflow loop, the `plan` and `refactor` prompts, and `proxy.ts` in two applyTo lists.
- [ ] AC-5 In a new session the Orchestrator loads and delegates to the specialists: not tested - owner QA.

## Decisions (do not revisit)

- D-1 Five agents: OET Orchestrator plus hidden Explorer, Planner, Implementer and Reviewer (Jev 0.95). Reversing this means restoring from the session backup.
- D-2 No agent has a `tools` key, so each gets every tool, as the owner asked. Approval prompts are a host setting that no agent file controls.
- D-3 The Orchestrator re-goals `SESSION_STATE.md` unless a run is active (Jev 0.76); specialists leave the ledger to their caller (Jev 0.89).
- D-4 Scope (Jev): fix the workflow-loop test line (0.98); rewrite `plan` and `refactor` and delete `tdd` (0.97); add `proxy.ts` to applyTo (0.80); only report `.claude/commands/new-migration.md` (0.83). The test lines in `.github/copilot-instructions.md` stay unchanged for the owner to decide, because Jev was uncertain (0.38).

## Touched files

| Path | Change |
| --- | --- |
| .github/agents/oet-orchestrator.agent.md | new |
| .github/agents/oet-explorer, oet-planner, oet-implementer, oet-reviewer (.agent.md) | rewrite |
| .github/agents/atlas-prime-planner, oet-omo-explorer, oet-omo-oracle, oet-security-reviewer (.agent.md) | delete |
| .github/prompts/ (11 prompts) | edit: 9 bound to OET Orchestrator, plan and refactor rewritten |
| .github/prompts/tdd.prompt.md | delete |
| .github/instructions/agentic-workflow.instructions.md | edit |
| .github/instructions/frontend.instructions.md, security-ai.instructions.md | edit (applyTo proxy.ts) |
| .github/ISSUE_TEMPLATE/copilot-task.md | edit |
| .codex/skills/oet-agent-references, oet-explorer, oet-implementer, oet-planner, oet-reviewer (SKILL.md) | edit |
| .codex/skills/oet-security-reviewer/SKILL.md | delete |
| AGENTS.md | edit (agents map entry) |
| SESSION_STATE.md, TASKS.json, PROGRESS.md | ledger |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| deploy | production-deploy.yml | SHIP-WATCH_NOTHING_TO_DEPLOY RELEASE_NO_DEPLOYMENT_INPUTS f5bc6335b | SKIPPED |

## Blockers

- The repo stays PUBLIC because `PUBLIC_WINDOW_HOLDERS` holds a stale entry, `DESKTOP-ISMR85K#5232`. That PID is not running on this host, and no lease file, lock or session log identifies its owner. It has blocked every ship's private flip since at least 2026-10-12 22:35Z. The owner must clear it; agents may not drop another holder.

## Next action

1. Owner: confirm no ship is running, then run `gh variable set PUBLIC_WINDOW_HOLDERS --repo jerryboganda/oetwebapp --body '[]'`, `node scripts/ship/ship.mjs --may-flip-private` (must exit 0), then flip the repo private.
2. Owner QA: open a new session, pick OET Orchestrator, and confirm it delegates to the four specialists.
3. Owner decides the stale test lines in `.github/copilot-instructions.md` and the wrong project names in `.claude/commands/new-migration.md`.
