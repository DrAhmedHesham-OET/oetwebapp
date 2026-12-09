# Reading: republished paper, open attempts and the revision hold (owner incident brief, 8 Dec 2026)

Source: "Reading results not appearing: root cause and fix" (8 Dec 2026). Status: built 9 Dec 2026, **not compiled or tested
locally (owner QA)**. The brief's reference patch (`fix/reading-attempt-revision-hold-v2`, commit `911f5fe`) was not in the
repository or on the remote, so this is a re-implementation from the brief's description of section 3.

## Root cause

A Reading attempt pins `ContentPaper.PublishedRevisionId` when it starts. An **Unpublish -> edit -> Publish** cycle nulls the
id, rewrites the question rows in place and mints a new id (`{paperId[..24]}-{guid}`). `ReadingGradingService.GradeAndPersistAsync`
then refused to mark an attempt whose pinned revision was no longer current (it threw), so the attempt stayed open, no result
appeared, and the learner was blocked from starting another attempt.

## What changed

| Piece | Where | Behaviour |
| --- | --- | --- |
| Answer-key snapshot | `Services/Reading/ReadingRevisionSnapshot.cs` | The keys (type, points, options, key, accepted answers, case rule, distractors) of one published revision, stored as a row of the existing `ContentRevisions` table: `Id` = the published revision id, `ContentItemId` = the paper id, `State` = `reading_answer_keys`. **No schema change, no migration.** Nothing else reads these rows (every other reader filters by a content item id; a Reading paper is not a content item). |
| When it is written | `ContentPaperService` | On **Publish**, in the same `SaveChanges` that mints the revision id (fail-closed: if the snapshot cannot be written the publish fails). On **Unpublish**, before the id is nulled, if none exists: this covers revisions published before the fix, because that is the last moment their rows are unchanged (published Reading content is immutable). |
| Marking from the snapshot | `ReadingGradingService.GradeAndPersistAsync` | An **unmarked** attempt on a moved revision is marked against the stored keys of the revision it started on, never against the current keys. Audit `reading.marking.pinned_revision_used`. |
| The hold | same | No usable snapshot (none stored, or the paper's questions no longer map one-to-one onto it): **no mark is written**, answers / time / credits are untouched, the attempt is flagged `RequiresAdminReview` with `AdminReviewReason` = `paper_revision_changed_no_snapshot` (or `paper_revision_changed_snapshot_unusable`), and one audit row `reading.marking.revision_hold` records the question mapping (answered question id, part, order, type, present in the current paper). The learner is told plainly that the answers are saved and the attempt is held. |
| Admin view | `GET /v1/admin/reading/attempts/{id}/revision-hold` | Revision ids, whether a usable snapshot exists, `canRelease`, and every answered question with the learner's answer, the current key and the stored key (read-only). |
| Admin release | `POST /v1/admin/reading/attempts/{id}/revision-hold/release` | Body `{ "reason": "...", "keys": [{ "questionId", "correctAnswerJson", "acceptedSynonymsJson", "reviewed": true }] }`. Refused unless there is a reviewed key for **every answered question**, every answered question is still in the current paper, the revision really moved, no usable snapshot exists (the normal path marks it then), and the attempt is not marked or abandoned. Never changes the attempt's pinned revision, answers, time or any credit. Audit `reading.marking.revision_hold_released`. Admin permissions: `AdminAssessmentResultsRead` / `AdminAssessmentResultsWrite`. |

Keys are the stored JSON, for example `"B"` **including the quotes**; an omitted `acceptedSynonymsJson` means "no accepted
alternatives" (the view shows the current and stored alternatives to review against).

Unchanged on purpose: an attempt that **already has a result** is never re-marked against the current keys by the plain
re-grade (accepted-answer recalculation, subset re-grade): that stays the controlled re-mark (governed key correction), and a
key-correction re-mark of a moved revision behaves as before.

## Recovering attempts held before this fix

Attempts that were stranded before the fix have **no snapshot** (the revision was retired before snapshots existed), so they
stay held (and keep blocking the learner's next attempt) until an administrator releases them: `GET .../revision-hold`, review
the key of each answered question against the question the learner saw, then `POST .../revision-hold/release`.

## Known residuals

- The post-submit review page shows the CURRENT paper's keys and options, so for an attempt marked against an older revision
  it can disagree with the mark.
- API only: there is no admin screen for the two endpoints yet.
- A release marks through the grader directly, so the submit-time side effects (assignment completion, gamification, error
  DNA) do not run for it.
- The same revision guard exists in Listening (`ListeningGradingService`); the brief does not cover it and it is unchanged.
- The auto-expire sweep can still abandon a held attempt after its deadline when the expiry policy is not `auto_submit_graded`
  (an abandoned attempt cannot be released).

## Verification the owner runs (no automated QA)

1. After the deploy: republish a safe Reading paper (Unpublish -> Publish) while a test learner has an open attempt, then submit
   it: it must mark (check `reading.marking.pinned_revision_used` in the audit log) with no answers lost and no credit charged.
2. A pre-fix stranded attempt must still be refused with `reading_attempt_requires_admin_review` until released through the
   endpoint above.
