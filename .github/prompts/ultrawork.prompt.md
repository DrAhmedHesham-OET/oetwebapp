---
name: "ultrawork"
description: "Run the full OET loop for one goal without check-ins: understand, plan, build, review, ship until live, record."
agent: "OET Orchestrator"
argument-hint: "Goal to complete end to end"
---

ultrawork: ${input:goal:Describe the goal}

Run the full autonomous loop for this goal. Triage it, call the specialists its tier needs, ship with `pnpm run ship` until the deploy for your SHA is live, then run the Record phase. Do not stop at a plan or ask whether to continue. Ask the owner only when a wrong guess would be costly to undo, as one question with a recommended option.
