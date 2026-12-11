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

## Read-only revision / answer-data export (pre-release package RPA-2026-12-09-v1, gate G3)

`GET /v1/admin/reading/revision-export?paperIds=a,b,c` (omit `paperIds` for every Reading paper; at most 300 per request;
permission `AdminAssessmentResultsRead`; `Services/Reading/ReadingRevisionExportService.cs`). Snake_case JSON in the envelope the
offline comparator expects:

- `export_context`: environment (`production` / `staging` / `synthetic`), source, `captured_at`, `read_only: true`,
  `multiple_blanks_mode: "unverified"` (the export never claims a mode it did not prove), counts, the row-hash formula,
  `questions_sha256`, and `paper_ids_not_found`.
- `questions[]`: the exact `question_id`, `paper_id`, `question_number`, `paper_revision_id` (the live
  `ContentPaper.PublishedRevisionId`), `paper_status`, `visibility` (`visible` / `hidden` from `CandidateVisible`), `stem`,
  `type`, `key` (decoded) and `key_raw` (stored JSON), `variants` (the stored ORDERED array, never split or normalised) and
  `variants_raw`, `points`, `evidence`, `question_status`, plus `part`, `part_id`, `section_id`, `options_json`,
  `case_sensitive` and `row_sha256`.
- `paper_revisions[]`: the current revision and every retired revision that has a stored answer-key snapshot: snapshot present,
  `snapshot_sha256`, question count, captured time, and for the current one `snapshot_matches_current_rows` (anything but `true`
  on a published paper means its rows changed in place) and `current_rows_sha256`.
- `attempt_counts[]`: attempts per paper, pinned revision, status and held flag. **Counts only: no learner, answer, score or
  credit data appears anywhere in the export.**

**V2 shape (package RPA-2026-12-09-v2, input of `stage_guarded_plan.py`):** `?format=rpa_v2`, or
`POST /v1/admin/reading/revision-export` with `{ "paperIds": [...], "questionIds": [...], "format": "rpa_v2" }` (the POST form
exists only so the 807 package question ids fit; it is just as read-only). It returns `context` (format
`RPA_REVISION_AWARE_EXPORT_V2`, `environment`, `read_only: true`, `isolated`, `contains_learner_records: false`, `operator`,
`captured_at` to the second, `evidence_ref` = the audit event of this export), `papers[]` (`paper_id`, `revision_id`, `status`,
`visibility`) and `questions[]` (`question_id`, `paper_id`, `question_number`, `revision_id`, `paper_status`, `visibility`,
`question_status`, `stem`, `type`, `key`, `raw_key_json`, `variants` (ordered array, or null for SQL NULL), `raw_variants_json`,
integer `points`, verbatim `evidence`). With `questionIds`, only those questions and the papers that hold them are listed (the
planner rejects out-of-scope rows); `question_ids_not_found` lists any id that is not a Reading question. Save the response bytes
unchanged: the planner binds its gate to the SHA-256 of the exact export bytes. `environment` is the truth about where it ran:
the planner accepts only `staging`, so an export taken from production is correctly refused by it, and `isolated` is derived from
the environment name only (the operator still has to verify the real isolation of the runtime).

It writes one `AuditEvent` (`reading.revision_export`) and nothing else, calls no provider and never runs on a schedule or in CI.
It is the "targeted authoring export joined by immutable exact question id and authoritative live paper revision" the package asks
for; the hash-verified pre-apply copy is this response saved unchanged by the person who runs it.

## Status against the 9 Dec 2026 pre-release package (G1-G4)

- **G3:** the export above exists (after the deploy that ships it).
- **G2 (partly built):** attempts are marked from the answer keys, points, types, options and accepted answers of the revision they
  started on (snapshot), an attempt with no usable snapshot is held and never marked from newer keys, and a held attempt keeps its
  answers, time and credits. **Not built:** the learner player, resume, autosave membership checks and the post-submit review still
  read the CURRENT paper rows, so they are not pinned to the original revision, and there is no isolated staging environment to run
  the package's 14-test regression matrix on. See the open decisions in the hand-off.
- **G1:** unchanged (no re-mark is triggered by any of this; `reading.authored_variant_remark_enabled` is untouched).
- **G4:** nothing is authorised by this work; no historical grade is changed and no academic correction is published.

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

## Guarded dry run of the V2 corrections (10 Dec 2026)

`POST /v1/admin/reading/correction-dry-run` (`ReadingCorrectionDryRunService`, admin only, snake_case) takes `{ "rows": [...] }`, the
rows of `APPROVED_BASE_PROPOSALS.jsonl` verbatim (the 21 `precondition` rows are reported `held`, the 20 `hidden` rows are only
checked hidden and unpublished). It reads the live data through the exact-id revision-aware export and, per question, returns
`would_change` (with the changed fields, the exact current revision and the raw key / variants text for rollback), `already_at_target`,
or `blocked` with the reason (`revision_moved`, `old_value_differs: <field>`, status or visibility mismatch, question not found, id
and ordinal mismatch). It mirrors the guards of the package's `stage_guarded_plan.py` (no silent rebase, SQL NULL variants equal to `[]`).

It has no apply path: every result says `apply_allowed: false`, `applied_writes: 0`, and the result names the environment it ran in.
It writes only the export audit row and one `reading.correction_dry_run` row. It does not satisfy the package's isolated-staging, G2 or
owner-approval gates, and a clean dry run is not permission to apply. Not tested - owner QA.

## Final verification, 9 Dec 2026: the six outstanding requirements (status 10 Dec 2026)

Source: "Reading final verification" (9 Dec 2026, checked live read-only) and package RPA-2026-12-09-v2. **Nothing of the V2
corrections is applied, no grade or credit was touched, and none will be until the owner approves in writing.**

| # | Requirement | Status |
| --- | --- | --- |
| 1 | Which build production runs, with the commit id | Production runs `b2b2055d2` (`Deploy production` run 48517534988, success, 10 Dec 2026 09:43 UTC). The fix commits `6b03ddfb8` (snapshot marking, hold, release), `8cbdb7e77` + `2effd4cb8` (export) and `cbb1912f1` (dry run) are ancestors of it and are on `origin/main` of the private repository `DrAhmedHesham-OET/oetwebapp` (a verifier without access to the private repository sees an older or empty main; send them the commit ids). |
| 2 | Isolated staging + read-only export | **Not built.** The repository rules forbid a second rollout path or any VPS-side build, so an isolated staging environment needs the owner to lift that rule and choose the infrastructure. The read-only export exists on production: `POST /v1/admin/reading/revision-export` with `{ "questionIds": [...], "format": "rpa_v2" }` (stable ids, live revision, exact stored key, ordered variants, points, no learner data). It reports `environment` = production, so the package planner correctly refuses it as staging evidence. |
| 3 | One republish while an attempt is open, paid and free | **Not run.** Needs staging, or one controlled republish of a test paper with a test attempt open on the owner's written authorisation. Not built: the learner player, resume, autosave and post-submit review still read the CURRENT paper rows (G2 is only partly met), so the safe rule is to republish only a paper with no open attempt. |
| 4 | A publish stores the snapshot | Built (9 Dec). `GET /v1/admin/reading/revision-safety` (10 Dec) now lists, for every published Reading paper, whether a snapshot of its current revision exists, plus open, moved-revision and held attempt COUNTS. A paper gets its snapshot on its next publish or unpublish; attempts started before the fix have none and are released only with a reviewed key per answered question. |
| 5 | Immutable hash-verified backup + rehearsed rollback | **Backup path exists, rollback not rehearsed.** Save the bytes of the V2 export response unchanged and record their SHA-256 (the planner binds to it). The dry run returns the exact raw key and variants text of every row that would change. No apply and no rollback function exists on purpose; building them needs staging first. |
| 6 | Automatic re-marking effectively OFF in the running instance | Fixed 10 Dec: the built-in default of `reading.authored_variant_remark_enabled` was ON, so a missing or unreadable admin row would have switched it on at the next ai-worker start (every deploy). The default is now OFF. `GET /v1/admin/reading/revision-safety` and every dry-run result report `automatic_remarking`: the stored admin value, the value this process effectively resolves and where it comes from. The manual admin "Run re-mark" button is unchanged and is never automatic. |

Also new on 10 Dec: the dry run reports a would-change row as **blocked** with `open_attempts_present: N` when its paper still has
an in-progress attempt (active-learner protection); `summary.papers_with_open_attempts` counts them.

Still held, exactly as the package says: the 21 Atlas 09 / Jayden rows, the 20 Reading Sample 1 rows (verify hidden and
unpublished, never edit), and the three multiple-blank items, plus every V2 row until staging, G2 proof, a hash-verified backup and
the owner's separate written approval. Not compiled or tested locally (owner QA).


## Final admin decisions, 10 Dec 2026: R1-R10 and gates G1-G4 (status as built)

Owner document "Final Admin Decisions and QA Authorisation" (10 Dec 2026). The team owns QA for these two subjects (see the scoped
exception in AGENTS.md). Status labels keep CODE / BUILD / DEPLOY / TESTED / LIVE apart: a row is only "TESTED" when a real run id
supports it.

| Decision | What exists now | What is still open |
| --- | --- | --- |
| R1 guarded apply, backup, rollback | `POST /v1/admin/reading/correction-apply` (`ReadingCorrectionApplyService`): re-runs the dry run, **mismatch-stop** on any blocked selected row or any Sample 1 row not hidden and unpublished, preview by default with a `plan_hash`, typed confirmation `APPLY READING CORRECTIONS`, per paper ONE transaction (no in-progress attempt; the retiring revision must hold a complete stored copy; an immutable `reading_correction_backup` row of the before-values; changed fields only, never points; a NEW revision id with its own stored copy). `POST .../correction-rollback` restores the backup into another new revision and refuses when the paper was republished or a corrected row was edited since. **OFF by default**: needs `reading.guarded_apply_enabled` ON **and** the same non-blank `reading.guarded_apply_approval_ref` as the request. A paper titled `[RRH TEST ...` AND slugged `rrh-test-...` (the synthetic republish-rehearsal copy) is the only exception, so the same code path can be rehearsed. | Production apply = the owner's SEPARATE WRITTEN G4 approval (not requested, not given). |
| R3 full revision pinning | A snapshot now also stores a display copy (part code, stem, skill tag, section/text ids) and the learner view JSON of its revision (`ReadingLearnerView`, the one builder behind both the live structure endpoint and the stored copy). Player: `GET /v1/reading-papers/papers/{id}/structure?attemptId=` serves the stored view of the revision the attempt started on, and answers 409 `reading_attempt_revision_content_unavailable` (never the current rows) when none is stored. Autosave membership, the question count and the post-submit review (stems, options, keys, PDFs; `revisionMoved` / `contentPinned` in the response) read the stored copy. Submit still marks from the stored keys or holds. | A revision stored before 10 Dec has keys only: it is pinned for marking but cannot be re-displayed (the review says so). `POST /v1/admin/reading/revision-snapshots/backfill` upgrades/creates the current revision's copy only when the rows are proven unchanged since publish. |
| R4 / G2 isolated staging, 14-test matrix | The `reading-republish-rehearsal` workflow now also checks pinning (PIN1-PIN4) and rehearses apply + rollback (G1-G11) on a synthetic `[RRH TEST` copy with disposable learners, in production, labelled as such. | Not an isolated staging environment; the 14-test matrix is not complete (G2-01..04, G2-05..08 timing/corruption cases, RPA-01..04). |
| R5 held attempts | `GET /v1/admin/reading/revision-hold/plan`: one row per held attempt (ids, states, counts, next step, category; no learner identity, no batch release). Each release stays one reviewed, audited action. | The per-attempt review of the correct historical key is a person's decision. |
| R6 Atlas 09 (21 rows) | Excluded; reported held by the dry run. | Authoritative exports + academic decisions, separate written approval. |
| R7 re-marking OFF | Built-in default OFF; `revision-safety` reports `automatic_remarking.effective_enabled`. | Re-verify after each deploy (harness phase `safety`). |
| R8 release follow-ups | After an admin release: assignment completion, achievement check and Error DNA evidence (each idempotent) and one notification (`LearnerReadingResultReleased`, keyed by attempt). The score release already expires the learner's readiness mirror. | The Daily Learning Streak derives from recorded study and is not written by a release. |
| R9 Listening | Same exposure confirmed by code reading: pinned `PublishedRevisionId`, nulled on Unpublish, refused at submit, no stored copy and no release path. `GET /v1/admin/listening/integrity/revision-risk` counts the attempts exposed. | Listening: a stored copy like Reading's is **NOT BUILT**; instead `UnpublishAsync` now refuses (`listening_unpublish_blocked_open_attempts`) to unpublish a Listening paper while any learner attempt is in progress, so a republish can no longer change the key under an open attempt (prevention, not pinning). |
| R10 visibility | Verified with `node scripts/ship/ship.mjs --status` after each release. | - |

Harness (manual dispatch only, workflow `reading-correction-dryrun`): `safety`, `backfill-preview`, `backfill-apply` (writes only
stored revision copies), `apply-preview` (the 807-row reconciliation; never applies). Not compiled or tested locally (owner QA);
see the closeout report for run ids.
