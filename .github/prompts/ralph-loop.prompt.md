---
name: "ralph-loop"
description: "Work the ready TASKS.json rows (or a named PRD) one at a time through build, review, ship and record until every task is done or blocked."
agent: "OET Orchestrator"
argument-hint: "Continue, or name the PRD or task ids to work"
---

ralph-loop: ${input:goal:continue the ready tasks}

Run `pnpm run ax:next` and take the ready task. For each task:

1. Set its `TASKS.json` status to `in_progress`.
2. Triage it and route it by tier: build, review, then ship with `pnpm run ship`.
3. Set the status to `done` with the run id as evidence, or to `blocked` with the reason.

If a PRD is named (for example `PRD.md`), read only the sections for the current task. Continue with the next ready task until every task is done or blocked, then report.
