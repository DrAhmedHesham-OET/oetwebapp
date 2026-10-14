---
name: "scout"
description: "Read-only map of an area: files, ownership, patterns, risks, and how a change there is verified."
agent: "OET Orchestrator"
argument-hint: "What to find or map"
---

scout: ${input:target:Describe what to find}

Investigate only. Call the Explorer with `mode=map`. Return the relevant files with line references, ownership boundaries, existing patterns to reuse, risks, and how a change there is verified. Do not edit.
