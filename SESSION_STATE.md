# SESSION STATE

Session: reading-listening
Goal: Complete Reading and Listening exam generation and independent acceptance
Mode: blocked
Updated: 2026-12-19T04:01:23Z
Branch: main
HEAD: 1f46babdc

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
| academic | Independent review | Pending source and pilot validation | NOT RUN |

## Blockers

- The second Reading paper lacks Part C. Its failed writer predates batch checkpoints. No duplicate retry within the job ceiling.
- Only the first new Reading draft is assembled and hidden. No independent approval. Proposed changes and evidence are kept privately.
- Source reconciliation, verified original recordings, provider balances, independent ratings and technical sign-offs remain open.

## Next action

1. Check for retained output from the failed second Reading Part C writer and reconcile the job and provider ledger before any paid retry. Use the private owner register dated 19 December and the existing Admin controls. The one-use workflow has been retired.
