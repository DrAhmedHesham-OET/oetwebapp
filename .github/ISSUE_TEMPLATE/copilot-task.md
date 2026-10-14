---
name: "Copilot Task"
about: "Give GitHub Copilot (OET Orchestrator) a scoped implementation task"
title: "[copilot] "
labels: ["copilot"]
assignees: []
---

## Goal

## Scope

## Acceptance Criteria

- [ ]

## Constraints

- Follow `AGENTS.md`.
- Builds run on GitHub Actions only; there is no automated QA anywhere (owner directive 2026-10-06: the owner tests manually and reports bugs). `pnpm run ship:gate` and `pnpm run ax:check` are the only local checks.
- Preserve unrelated worktree changes.
- Ask before changing secrets, auth providers, production deploy settings, or broad admin UI patterns.

## Suggested Agent Mode

- [ ] OET Orchestrator / ultrawork (full loop: plan, build, review, ship)
- [ ] OET Orchestrator / start-work (plan only)
- [ ] OET Orchestrator / code-review or security-review (review only)
- [ ] OET Orchestrator / build-fix (failed Actions run)

## Validation Evidence Required

## Notes