# SESSION STATE

Session: reading-listening
Goal: Complete Reading and Listening exam generation and independent acceptance
Mode: blocked
Updated: 2026-12-19T19:29:25Z
Branch: main
HEAD: accdb632b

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
| Reading review intake | owner Admin API | 50456461141, both papers in review | HIDDEN |
| Missing review evidence | production-deploy.yml | 50457294905, web and API serving b0faa2312 | LIVE |
| Reading review readback | owner Admin API | 50471616045, six source versions on hold with no sign-offs | HIDDEN |
| Reading corrections | owner Admin API | 50472617473, six edits saved as four separate held versions | HIDDEN |
| Admin and tutor response labels | production-deploy.yml | 50474008352, serving 647109bda | LIVE |
| Part A printable layout | production-deploy.yml | 50475235696, web and API serving 950ed6fc8 | LIVE |
| Fresh print copies | owner Admin API | 50475658333, both text booklets span two pages, all six versions still held | HIDDEN |
| Factory reviews, score sheets and Reading access | production-deploy.yml | 50517149301, web and API serving a20bb9eb5 | LIVE |
| Dependency and namespace repair | production-deploy.yml | 50517266385 built 9e82149bb, serving descendant bdf8f069f in 50518115842 | LIVE |
| academic | Independent review | Pending source and pilot validation | NOT RUN |

## Blockers

- Both new Reading papers are in review with all 84 questions in AcademicReview. Do not submit again or restart the failed writer. Independent private reviewer assignments remain open.
- The trial Listening corrections are held separately. Fresh independent solves, blind reviews, difficulty evidence and editorial decisions on patterns and duplicate sources are pending.
- The four approved recording digests matched the controlled manifest. Rights, cast and cue mapping, source reconciliation, provider balances, independent ratings and technical sign-offs remain open.

## Next action

Use the private closeout-19 execution register and the returned answer sheet on page 17. Match DEC-101 through DEC-105 to ACC-01 through ACC-05. Confirm the assigned reviewers and their isolation before routing R2. No permission to send packets, spend or release follows from a suggested route.

1. Use the private R2 review packets for the latest proposed forms. The earlier assemblies retain their original versions. Do not transfer results between editions. Reconcile provider charges before paid rechecks. Verify Listening derivatives and casting sources before new production.
