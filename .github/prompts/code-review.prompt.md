---
name: "code-review"
description: "Findings-first review of a diff, commit range, PR or files for bugs, regressions, broken wiring and OET rule violations. No edits."
agent: "OET Orchestrator"
argument-hint: "Diff, commit range, PR or files to review"
---

code-review: ${input:target:current changes}

Review only. Call the Reviewer with `focus=correctness`. If the target touches auth, secrets, uploads, AI grounding or routing, billing, scoring or deployment, also call it with `focus=security` in parallel. Report findings by severity with file:line: bugs, regressions, broken wiring and OET rule violations. Do not report missing tests; the repo has none by owner directive. Do not edit.
