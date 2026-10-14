---
name: "security-review"
description: "Security and AI-grounding review of a diff, PR or area. Findings only, no edits."
agent: "OET Orchestrator"
argument-hint: "Diff, commit range, PR or area to review"
---

security-review: ${input:target:current changes}

Review only. Call the Reviewer with `focus=security` on this target. Cover auth and authorization, secrets and runtime settings, uploads and storage, AI grounding and prompt injection, provider routing, billing and entitlements, admin access, and auditability. Report findings by severity with file:line and a suggested fix. Do not edit.
