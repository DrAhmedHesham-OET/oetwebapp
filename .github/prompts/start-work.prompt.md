---
name: "start-work"
description: "Turn a goal into an execution-ready plan and TASKS.json rows. Plans only, no implementation."
agent: "OET Orchestrator"
argument-hint: "Goal or rough feature idea"
---

start-work: ${input:goal:Describe the goal}

Plan only. Run `pnpm run ax:next` to see what is already queued, then apply Ledger ownership. Call the Explorer first if open questions remain, then the Planner with `mode=plan`. Add one `TASKS.json` row per slice (owner = your session slug, with `files` and `verify` filled in) and set the next action in `SESSION_STATE.md` if you own it. Make `pnpm run ax:check` pass. Do not implement.
