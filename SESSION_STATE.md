# SESSION STATE

Session: reading-listening
Goal: Complete Reading and Listening exam generation and independent acceptance
Mode: blocked
Updated: 2026-12-19T04:57:38Z
Branch: main
HEAD: 004018a72

## Objective

Generate validated, original exam papers from the verified private reference materials.

## Acceptance criteria

- [ ] AC-1 Verify the masters and complete rule coverage and correction evidence.
- [ ] AC-2 Validate two papers per skill, with a single new recording and independent reviews.

## Decisions (do not revisit)

- D-1 Reuse the current platform. No separate pilot system. Keep the four existing recordings unchanged.
- D-2 Both factories returned to planned with no outstanding jobs. Do not repeat previously charged work or reuse a review after an edit.

## Touched files

| Path | Change |
| --- | --- |
| backend, components/domain/admin/ai-command-centre, lib/api | Validation, spending controls, audio and review gates |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| initial release | production-deploy.yml | 50287005976, web and API serving 464487e0f | LIVE |
| duplicate check across papers | production-deploy.yml | 50314119460 | LIVE |
| corrections and guarded restoration | production-deploy.yml | 50438657169, 50438855735 | LIVE |
| source and cross-paper review | build-images.yml | 50439914971 | BUILT |
| source and cross-paper review | production-deploy.yml | 50440486621, web and API serving 1f46babdc | LIVE |
| Reading editorial recovery | production-deploy.yml | 50442710177, web and API serving 8629b8bae | LIVE |
| Listening editorial drafts | production-deploy.yml | 50444804388, web and API serving 004018a72 | LIVE |
| academic | Independent review | Pending source and pilot validation | NOT RUN |

## Blockers

- Both new Reading papers have 42 questions and remain hidden. The second Part C reuses saved texts and has replacement items. Never restart the original failed job.
- The trial Listening corrections are held separately. Fresh independent solves, blind reviews, difficulty evidence and editorial decisions on patterns and duplicate sources are pending.
- Source reconciliation, verified original recordings, provider balances, independent ratings and technical sign-offs remain open.

## Next action

1. Use the private 19 December recovery register for exact revisions. Reconcile provider charges before paid rechecks. Preserve earlier assemblies. Verify Listening derivatives and casting sources before new production. Both factories remain planned.
