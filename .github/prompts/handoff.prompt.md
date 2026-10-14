---
name: "handoff"
description: "Record the current state so another session can continue: evidence, ledger and next step. No code changes, commit or ship."
agent: "OET Orchestrator"
argument-hint: "Current task or area"
---

handoff: ${input:task:current work}

Run only the Record phase:

1. Run `pnpm run ax:record` so finished Actions runs carry real run ids.
2. Update the ledger following Ledger ownership: goal, touched files, gates with evidence, blockers and the next concrete step.
3. Make `pnpm run ax:check` pass.

Do not change product code, commit or ship. Reply in about 10 lines: goal, done, in progress, evidence, risks, blockers and the next step.
