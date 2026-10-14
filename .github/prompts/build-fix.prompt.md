---
name: "build-fix"
description: "Diagnose and fix a failed GitHub Actions run (compile, typecheck, lint or guard failure) and ship until it is green."
agent: "OET Orchestrator"
argument-hint: "Run URL or id, or paste the failure"
---

build-fix: ${input:failure:Run URL or id, or paste the failure}

Call the Explorer with `mode=ci` to find the root cause in the run logs. Fix it through the normal phases for its tier, then ship with `pnpm run ship`. Never build, test or lint on this machine or the VPS; compilation happens in `Build images`. If the run fails again, repeat. Stop after 3 rounds and report exactly what still fails.
