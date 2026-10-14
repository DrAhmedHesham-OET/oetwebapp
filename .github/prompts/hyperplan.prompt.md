---
name: "hyperplan"
description: "Adversarial plan for risky work: research and draft in parallel, attack the draft, converge. Plans only, no repository changes."
agent: "OET Orchestrator"
argument-hint: "Risky goal or architecture problem"
---

hyperplan: ${input:goal:Describe the risky goal}

Plan only. Write the plan to the session folder and do not change repository files.

1. In parallel, call the Explorer with `mode=research` (repo code, domain docs, and web docs where library or API behavior matters) and the Planner with `mode=plan`.
2. Give the draft and the research to the Planner with `mode=critique`, and to the Reviewer with `focus=security` to assess the plan's security exposure.
3. Have the Planner merge the findings into one converged plan.

Return: facts gathered (with file:line), assumptions, rejected approaches and why, failure modes, how each slice is verified (Build images compile and live health; everything else "not tested - owner QA"), and the decisions only the owner can make.
