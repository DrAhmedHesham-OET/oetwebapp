# SESSION STATE

Session: reading-listening
Goal: Complete Reading and Listening exam generation and independent acceptance
Mode: execute
Updated: 2026-12-18T14:10:54Z
Branch: main
HEAD: 464487e0f

## Objective

Generate validated, original exam papers from the verified private reference materials.

## Acceptance criteria

- [ ] AC-1 Verify the masters and complete rule coverage and correction evidence.
- [ ] AC-2 Validate two papers per skill, with a single new recording and independent reviews.

## Decisions (do not revisit)

- D-1 Reuse the current platform. No separate pilot system. Keep the four existing recordings unchanged.

## Touched files

| Path | Change |
| --- | --- |
| backend, components/domain/admin/ai-command-centre, lib/api | Validation, spending controls, audio and review gates |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| initial release | production-deploy.yml | 50287005976, web and API serving 464487e0f | LIVE |
| duplicate check across papers | production-deploy.yml | Awaiting release evidence | PENDING |
| academic | Independent review | Pending source and pilot validation | NOT RUN |

## Blockers

- Source checksum verification and independent academic, clinical, voice and technical sign-offs remain open.

## Next action

1. Verify source package integrity in an authorised private environment before supervised generation. See docs/ai-command-centre/02-REQUIREMENTS-REGISTER.md.
