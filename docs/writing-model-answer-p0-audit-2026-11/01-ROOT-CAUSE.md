# A - Root cause: why WR-0130 passed

Owner handover "Writing Model Answers: Full Accuracy and GP-Recipient Audit" (6 Nov 2026). Everything below comes from the production database, the deployed code and live configuration, read on 6-7 Nov 2026. Letter and case-note text stays out of this repository.

## What the two screenshots show

| Evidence | Finding |
|---|---|
| Live row for WR-0130 before this work | Text imported 3 Nov 2026 22:58 UTC, 1,384 characters, 183 body words, status Ready, validator `writing-rules.cross-profession.2026-09-19.1`. This is screenshot A ("discharged today" with the stand-alone Crohn's sentence). |
| Per-submission copies on two graded letters from 2 Nov 2026 | 1,489 characters, the same compressed opening, plus the long-background paragraph. This is screenshot B's version: the text before the 3 Nov import. |
| Conclusion | The two screenshots are the same letter before and after the 3-4 Nov targeted repair. It is not a caching fault. The repair removed the background paragraph and left everything else. |

## Which checks ran, and which were advisory or off

| Check | State when WR-0130 was approved | Effect |
|---|---|---|
| Deterministic validator | Ran and passed | Checks form, not reasoning. |
| Reader rule (`reader.knownBackground`) | Advisory by design, and it missed the Crohn's sentence because the note line had no section label | Nothing could hold the letter. |
| Semantic review (Jev) | **Enabled in production** (`TypeSafe__Enabled` and `TypeSafe__WritingModelReviewEnabled` are true; the docs said off by default) but **never reached**, because every import passed `includeSemantic: false` under the $0 rule | No semantic check ever saw these letters. |
| Jev known-reader item | Not mirrored: the code comment said a new item needed calibration first | A gap even if the review had run. |
| `discharge_language_unsupported` | Stands down whenever the catalogue says LT-DG | A catalogue code could carry unproven discharge wording. |
| `closure_request_paragraph` with `no_duplicated_request` | Demanded a closure request and also that it differ from the introduction | **This is the main cause of invented requests.** A letter with one documented action had to invent a second one to pass. The rules document even listed "encourage Mrs Meadows to attend her endocrinologist's appointment" as a correct closure. |
| Independent review, 3-4 Nov | Reviewer B round 2 said FINAL-APPROVE after a targeted repair scoped to known-reader content | Evidence of an edit, not of a whole-letter review. |
| Publishing | `ApproveAsync` required Ready, the current validator version and no source conflict | Nothing required anyone to have read the source. |

So WR-0130 passed because every check that ran was a form check, the one semantic layer was bypassed by the import flag, and the validator itself required the invented closure.

## Version and caching

| Surface | Finding | Stale text possible? |
|---|---|---|
| Candidate result, web | `GET /v1/writing/submissions/{id}/assessment-v11` reads the task's live row on every request (`LoadVerifiedTaskModelAnswerAsync`) | No |
| Service worker | `WRITING_RELEASE_API` bypasses `/v1/writing/submissions`, so it is never cached | No |
| Android, iOS, desktop | Same web bundle and same API by design | Not opened on a device: **not tested - owner QA** |
| Per-submission copy (`WritingAssessmentModelAnswers`) | Written at grading time. 179 of 385 differ from the live answer. Read only by the admin `assessment-v11/reports` endpoint, never by a candidate path | Admin only |
| Answer-sheet PDF | **15 tasks show a separate sample PDF** on the candidate's result page, beside the Model Answer. It was never reviewed and is not house style | Yes, and it is a second, different answer. Owner decision in report 03 (admin switch `writing.results_show_answer_sheet`) |

## Source disagreements

The stored notes differ from the original page in ways that matter. The extraction often turned a plan into a completed action ("Discharge patient" became "patient discharged"; "Refer to ..." became "Referral for ..."), which is how letters came to state planned actions as done. Report 02 lists every repair. Ten or more "Extra" PDFs are themselves retyped OCR with corrupted lines and no clean original available: those are listed individually in report 03.

## What changed in the code

| Fix | Where |
|---|---|
| Separately recorded, source-grounded sign-off; publishing refuses without a current one (admin switch `writing.model_answer_signoff_required`) | `WritingModelAnswerSignOffs.cs`, `ApproveAsync`, table `WritingModelAnswerSignOffs` |
| Editorial flags: review aids that need a written disposition, never a keyword hard-fail, outside the validator so no stored answer is hidden | `WritingModelAnswerEditorialCheck.cs` |
| Rules 43, 44, 45: discharge opening, one justified request, relevance test. Generator, paid validator and Jev updated together | `WritingRev8HouseStyle.cs`, `WritingModelAnswerSemanticValidator.cs`, `JevWritingModelReview.cs` |
| Jev items `known_reader` and `closure_unsupported_request` added and calibrated. A discharge-tense item failed calibration and was removed; the editorial check holds that rule | `tools/typesafe/fixtures/writing-modelreview-reader.json` |
| False findings that forced bad wording, removed (each only removes a finding, so `ValidatorVersion` is unchanged and no stored answer can start to fail) | `WritingRuleEngine*.cs`, `WritingModelAnswerService.cs` |
| Auditable diff: every change to a stored answer writes both texts to an audit row | `AddTextChangeAudit` |
| Register on Admin > Writing, with CSV export and the owner's own sign-off | `writing-model-answer-register.tsx` |
| Regression matrix T01-T15 in the Validator self-check | `WritingModelAnswerEditorialSelfCheck.cs` |
| The ship gate now skips untracked files over 50 MB (another session's 712 MB archive had crashed it) | `scripts/ship/pre-push-gate.mjs` |
