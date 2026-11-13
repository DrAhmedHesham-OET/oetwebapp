# Paper-Based Writing: the repeated transcript-check loop, and the owner's word-level review (13 Nov 2026)

Owner directive: `Document` (PDF, 13 Nov 2026, "Paper-Based Writing: repeated transcript-check loop", with the 11-page "Full repair + reviewer memory" specification and the five candidate screenshots). Items B01-B12, T19-T29 (and T01-T18 of the 12 Nov specification).

Status: built; not tested - owner QA. The pure rules are covered by the admin Paper-Based self-check (section 8); everything that needs real handwriting stays owner UAT (section 9). The incident stays OPEN until the owner accepts it in production.

## 1. What the production rows prove (read-only, 13 Nov 2026)

Two letters were stuck in exactly the reported loop. Nothing below is guessed from the screenshots.

| Attempt | State on 13 Nov | What the rows show |
| --- | --- | --- |
| `c24cacee` (the doctor's letter) | `held`, `AdminHold = true`, "Verification needed / No action is needed" for 17 h | 3 machine rounds, each held on a date or number the two reads disagreed on (`01/06/2020` vs `01/06/2010`, `2014` vs `2011`, `13/06/2020` vs `18/06/2020`); the candidate then corrected 13 words (4%) three times, the same text each time; the photo check judged the same 13 changes "different" three times in a row; after round 3 `writing.paper.confirmation_held` set `AdminHold` and an alert went to admins. Nobody was told to act and nothing was sweeping it. |
| `666f08ef` | `needs_confirmation`, `ConfirmRound = 2`, 4 candidate rounds in the log | 2% corrections rejected twice (a different `since`/`after`, and `episodes,such` / `compliance,as` spacing); the candidate then replaced both pages (a fresh sheet, 14 h later) on the SAME attempt, and the new photos landed on the old counters (`ConfirmRound`, `CandidateRounds`, `SourceChecks`), so the next rejected round would have held it. |

Causes (each one proven from the code and the rows above):

1. **RC-A, a single doubt reached the candidate.** Any one date, number, `[?]` or struck-through reading that the two reads disagreed on went straight to the candidate: no targeted re-read of that word, no memory, no owner. The candidate was asked to judge handwriting against the photograph.
2. **RC-B, the candidate's answer was judged by one model's opinion, over and over.** The photo check compared the candidate's corrections with the machine's own first reading. Identical text gave the identical verdict (temperature 0): three rounds that could never change. After the cap the letter was parked with `AdminHold = true`, which removes it from every sweep, while the candidate saw "No action is needed". That is a false promise with no queue behind it.
3. **RC-C, state was not reset by a fresh upload.** `SubmitAsync` on a `needs_reupload` attempt kept `ConfirmRound`, `CandidateRounds`, `CandidateDraft`, `ConfirmationItems`. A rewritten sheet inherited the old budget and the old draft.
4. **RC-D, doubts without a place.** Items such as `13/06/2020`, `together`, `tophus` were shown "Anywhere in the letter" (page 0) because nothing located them on the photograph.

Matched control: the 8 letters that completed since 5 Nov (`passed` 6, `approved` 8, `corrected` 3, `candidate_confirmed` 4) carry no flag from RC-A..RC-D; the first divergent stage is always the gate's coverage of a clinical token, as above.

## 2. The replacement journey (owner decisions of 13 Nov 2026)

A candidate NEVER checks, edits or confirms a transcript. Gone from every candidate route: "Check your transcript", "Please check these parts first", the 15% allowance, the alternative-word list, the candidate confirmation gate, the retake-instead button and the post-result "Correct a misread word". Kept: "Report transcription error" (a report to admins, not an edit), the objectively-unusable-photo retake (blur, cut-off, blank page), and the read-only transcript.

```
upload -> checking -> reading_handwriting
   read 1 (Mistral) + read 2 (Gemini, line origin + boxes) -> page checks -> gate (booklet text removed by provenance)
   -> photo check (one call, the photographs + the transcript)
        nothing concrete in doubt ................................ -> grade (passed / photo_checked / approved)
        words still in doubt:
           1. verified handwriting memory: the SAME photograph + crop settles itself (exact)
           2. blind re-read of each region (no sight of the transcript's wording), round 1 tight, round 2 wider
           3. the pure resolver (section 3) settles a word only where independent image readings agree
        everything settled ....................................... -> grade (photo_checked)
        words left (at most 12, highest risk first) .............. -> awaiting_word_review
                ONE task on the Admin Home + ONE e-mail (count + sign-in link, no letter, no image)
                owner: Confirm / Enter exactly / Illegible / Not the candidate's writing / Show wider crop
                last word decided ................................ -> the SAME attempt continues by itself:
                     decisions applied to their own spans only, transcript frozen, shared grader + independent reviewers, same charge
```

Candidate wording for every internal review state is one neutral status (`handwriting_review`, stage 3 of 5): "We are reviewing your handwriting to ensure an accurate assessment. No action is needed." It never claims a human assessed the letter. After an owner decision the grader is told, truthfully, that the owner read N word(s) from the photograph and that the decision settles the transcription only (`WritingPaperGraderNote`, verification `owner_confirmed`).

## 3. The pure resolver (`WritingPaperWordRules.Decide`)

Inputs per word: the reading in the transcript, the photo check's status and what it saw, the blind re-read (text, legible, struck, origin), and optional verified examples. Nothing uses the sentence's meaning to change a reading; a reading comes only from what the photograph was read to show.

| Situation | Result |
| --- | --- |
| Photo check and blind read give the same different reading | settled on that reading |
| Blind read agrees with the transcript, check differs, ordinary word | settled on the transcript (an authentic misspelling such as `shewed` is kept) |
| Same, but a date, dose, frequency, ratio, number or negation | NEVER settled by a split vote: owner |
| Blind read unreadable, or differs from both | owner |
| `[?]` token | filled only when check and blind read give the same word |
| Struck-through text also in the transcript | removed only when the blind read sees the region struck through |
| Line that may be printed | removed only when the check AND the blind read both say printed |
| Same candidate's earlier verified word (ordinary words) | supporting evidence only: counts when the blind read equals it |
| Another candidate's verified word | shadow-tested; settles a word only with `writing.paper_memory_global_auto` ON, enough agreements and no disagreement, never for a high-risk kind, and only when this photograph's blind read gives the same word |

`ApplyMachineCheck` no longer sends anything to the candidate: a non-pass verdict that points at no word, line or page is recorded in the source-check history and named to the grader. Handwriting the photo check says is "missing" is named to the grader and shown in the audit; it is never inserted at a guessed position.

## 4. Verified handwriting memory (table `WritingPaperVerifiedWords`)

An example, not a rule: photo fingerprint (SHA-256 of the page), crop (0-1000 box on a 20-unit grid), kind, the readings (`AltKey`), one or two words of context, the owner's decision and text, reviewer, time, pipeline version, status, feedback history, hit counters and the attempts it settled. No letter text, no image. Layers: A exact (same photograph + crop, any kind), B writer (supporting evidence only), C global (shadow mode first). The owner can switch an entry off from the page; a retraction disables the entry at once, lists every letter it settled and offers the existing Correct and regrade. Account deletion removes rows by `UserId` (`UserHardDeleteService`); page retention marks entries `image_deleted`. Measures (`GET .../word-review/metrics`): escalations per 100 letters, memory hit rates, shadow agreements and disagreements (the false-match rate), library size, median and p95 resolution minutes, blind-read calls and cost, estimated calls and cost saved.

## 5. Everything that changed

| Item | Where |
| --- | --- |
| State machine, fresh-upload reset, legacy release | `WritingPaperProcessingService` (`ResolveUnclearWordsAsync`, `CreateWordReviewTaskAsync`, `ResumeAfterWordReviewAsync`, `ReleaseLegacyCandidateGatesAsync`, `ScheduleCheckOutageAsync`), `WritingPaperService` (`ResetReviewState`, `Describe`, `ResumeStatuses`), `WritingPaperWorkers` |
| Pure rules, keys, locating and applying a decision | `WritingPaperWordReview.cs` |
| Blind region re-read (prompt `paper-cropread.v1`, feature code `ocr.writing.source_check`) | `WritingPaperSourceCheck`, `WritingPaperVisionReader.ReadRegionsAsync` |
| Owner tasks, decisions, reopen, library, metrics, reminder | `WritingPaperWordReviewService`, routes in `WritingPaperEndpoints.MapWordReview` (Super Admin only) |
| Memory store and the owner alert | `WritingPaperMemory.cs`, migration `20270313090000_WritingPaperVerifiedWords` |
| Alert e-mail | event `AdminWritingPaperWordReview` ("Paper Writing: handwriting word review required"); the retired candidate event key stays |
| Retired | candidate routes `confirmation`, `confirm-transcript`, `retake`, `correct-transcript`; tunables `paper_confirm_*`, `paper_self_correction*`; `WritingPaperTextDiff` |
| Admin Home card, word-review page, status label | `app/admin/page.tsx`, `app/admin/writing/paper/word-review/`, `components/domain/admin/writing-paper/word-review/` |

New tunables (Admin > Settings > All backend tunables, area Writing): `writing.paper_word_review_enabled`, `paper_resolve_max_rounds`, `paper_crop_read_model`, `paper_crop_read_max_tokens`, `paper_word_review_max_words`, `paper_word_review_overdue_hours`, `paper_word_review_owner_emails`, `paper_word_review_wider_percent`, `paper_memory_enabled`, `paper_memory_global_auto`, `paper_memory_global_min_agreements`.

Rules that stay (do not weaken): the owner's decision verifies the TRANSCRIPTION only, never spelling, grammar or clinical correctness; a Writing result never waits for a tutor; printed booklet text is removed by provenance; Paper and Computer share one grading core; the two stuck letters were released by the sweep (`writing.paper.legacy_gate_released`) and re-process through this pipeline on the same attempt and credit reference.

## 6. State and idempotency

- A fresh upload on a `needs_reupload` attempt calls `ResetReviewState` (closes an open word-review task, clears the legacy fields and the resolve rounds; keeps reads, provenance and photo-check history) and audits `writing.paper.review_state_reset`.
- A letter in `awaiting_word_review` is not resumed by Start, so a candidate may start another letter (even for the same task); it is processed on its own, with its own flags and charge.
- A decision is idempotent; a different decision on a decided word needs Change (reopen) first. The last decision triggers the continuation off the request path and the paper sweep continues it if that process dies (`DecidedWordReviewIdsAsync`). `StartAssessmentAsync` is idempotent per attempt (key `paper-attempt:{id}`), so a retry never creates a second submission or a second charge.
- The owner marking a date, dose, frequency, ratio, number or negation illegible holds the letter (`AdminHold`, audit `writing.paper.owner_held_illegible`, one admin alert) instead of grading it; an illegible ordinary word stays `[?]` and the grader is told it is not the candidate's error.
- Photo check outage: quick retries, then a slow retry every `paper_hold_retry_minutes` with ONE admin alert, until `paper_hold_max_hours`; never graded without the check and never asked of the candidate.
- Overdue: the Home card turns "overdue" after `paper_word_review_overdue_hours` and the owner gets ONE reminder e-mail.

## 7. Rollback

`writing.paper_word_review_enabled` OFF: a letter with unresolved words is graded as read with the unconfirmed readings named to the grader (nobody is asked); booklet-like lines are still put to the owner. `writing.paper_resolve_max_rounds` 0: every unclear word goes to the owner without re-reading. `writing.paper_memory_enabled` OFF: nothing is saved or reused. Code: `gh workflow run production-deploy.yml -f sha=<previous-sha>`. The new table is additive; an older API ignores it.

## 8. Admin self-check (on demand, pure functions, never CI)

`POST /v1/admin/writing/paper/self-check` now also covers: T03 (a date split between the check and the blind read goes to the owner; two agreeing image readings settle it), T04 (tophus vs tophes never auto-corrected), T05 (an authentic spelling kept), T06 (struck-through words), T07 (a printed line removed only on two signals), T10 (an unreadable blind read goes to the owner), T20/T21 (only the decided span changes; the owner's exact entry is written as entered), T22 (the memory key ignores reading order and tolerates a small box shift), T23 (another candidate's date never settles a date), T24 (13/06 and 18/06 are never the same), T27 (a word no longer in the transcript is reported, never forced in), B03 (`[?]` filled only on agreement).

## 9. Not proven by code (owner UAT / production evidence still owed)

- Real handwriting: the blind re-read and the photo check are provider calls. T01, T02, T08, T09, T11-T18, T26, T28, T29 and B01, B02, B04-B12 need real staged and live uploads on iOS, Android and desktop with human-adjudicated transcripts. No such reference set exists; the 30 matched Paper/Computer pairs, the before/after metrics, the video, the owner sign-off packet and the live release ids are not delivered by this change.
- Independence: the blind re-read uses the same provider row as the photo check. Setting `writing.paper_crop_read_model` to a different vision model makes the two readings more independent; this is an owner decision and was not made here.
- Memory layer C auto-reuse is OFF and shadow-only by design; it needs real owner decisions before it can be switched on.
- The crop is drawn by the page from the stored photograph and the second read's 0-1000 box; when a box is unknown the page shows the whole page.
- The notification e-mail is sent through the existing admin notification path (SMTP relay). That it arrives and links correctly is proven only by the first real task.
- `ship:gate` and `Build images` prove it compiles; nothing here was executed locally.

## 10. Addendum: five explicit word decisions and honest highlighting (owner brief "Continue OCR Fix / Admin Word Review", 13 Nov 2026)

Dr Hesham replaced the "Confirm struck out" screen with five mutually exclusive actions. The decision names are `confirm | enter | crossed_out | illegible | remove` (plus `wider`, a crop control only).

| Action | Decision | Item status | Effect on the transcript |
| --- | --- | --- | --- |
| 1 Confirm correct transcription | `confirm` | `confirmed` | None: the word stays exactly as read (a handwritten misspelling is kept). Confirm never means "spelled correctly". |
| 2 Correct transcription | `enter` + text | `entered` | Only this span is replaced with exactly what the owner typed. |
| 3 Exclude crossed-out text | `crossed_out` | `struck` | This exact span leaves the assessed text; the original reading stays in the audit row. |
| 4 Mark illegible | `illegible` | `illegible` | The span becomes `[?]` (never kept as a guess). A date, dose, frequency, ratio, number or negation still holds the letter for the owner. |
| 5 Remove printed / non-candidate text | `remove` | `removed` | This exact span (or whole printed line) is removed before grading. |

- **Root cause of "Confirm struck out":** the photo check's `seen` for a struck-out flag is a description, and `ToItem` offered it as the suggested reading, so one click would have written "struck out" into the letter. `CheckSeen` is now dropped for `crossed_out` items (`ProcessingService`, where the check result becomes a `WordIssue`); older stored items are filtered on the page. `confirm` now never takes the suggestion; another reading is a Correct (the page offers the other readings as tap-to-fill chips).
- **Root cause of the wide purple rectangle:** the stored position of a word is its LINE box (the second read gives lines, not words). The crop still zooms to that line, but the marker is now a thin dashed, unfilled outline on an ESTIMATED sub-span of the line (`WritingPaperWordRules.WordBoxIn`: the word's share of the line's characters, padded; null when the word occurs twice in the line or fills it). The caption says "approximate"; with no estimate no outline is drawn and the page says so. The memory key still uses the line box, so existing verified entries are unaffected.
- `remove` and `crossed_out` are allowed on any word (the five choices are always shown); the owner is the authority and every decision is audited with the reading, the other readings offered, the blind read, both boxes, the neighbouring words and the optional note (`writing.paper.word_review_decided`); the resume audit (`writing.paper.word_review_resolved`) lists readAs and decidedAs per span. A decision, its library entry and its audit row now commit in one `SaveChanges`.
- Admin self-check rows A01-A06 cover confirm-keeps-the-word, only-the-struck-span-leaves, illegible-never-a-guess, an existing marker left alone, the estimated box and no guessed position for a repeated word.

**Not built (named, not claimed):** per-word splitting of a long struck span (no per-word coordinates exist, so a span with some live words is handled with Correct, typing the part that stays); a true word-level bounding box from the vision read; and a distinct audit label for a crossed-out exact-photo memory hit that the owner originally decided as "remove". Still owed to Dr Hesham: the mobile before/after recording, real-handwriting results for all twelve acceptance cases, a sample audit trail from a real task, and confirmation that Computer-Based grading is untouched (no Computer-Based file was changed).

## 11. Production evidence, 14 Nov 2026 (read-only SQL, status columns only; no letter text, no addresses)

- **Both stuck letters are resolved.** `c24cacee` and `666f08ef`: paper status `assessing`, grading submission `graded`, no failure code, no retry. Audit: both `legacy_gate_released` at 16:10:52 UTC on 13 Nov; `c24cacee` had its unclear words settled internally (the blind re-read) and graded at 16:11; `666f08ef` had some settled internally, then one word-review task was requested at 16:14:31, five owner decisions were recorded between 16:41:05 and 16:41:42, and the SAME attempt resumed and graded at 16:41:42 on the same charge.
- **The Admin Home / alert path ran on real data once.** The task at 16:14:31 created 4 in-app inbox rows (4 admin recipients) and 4 e-mails through `SmtpEmailSender`: one delivered, one opened/clicked, one soft bounce, one hard bounce (a permanently invalid admin address: the owner should check the admin accounts' e-mail addresses). Web push was disabled for all four. The verified-memory table holds 5 rows from those decisions.
- **Nothing is waiting.** Of the 38 paper letters since 4 Nov, all 38 submissions are `graded`; no attempt is `awaiting_word_review`, `needs_confirmation`, `handwriting_review`, `held` or `needs_reupload`, and none has `AdminHold`. Three letters started on the new pipeline: one went to the owner (the task above), one was settled internally, one needed neither (`a8671834`, 19:37 UTC).
- **Still not proven:** a fresh handwritten submission from a candidate device on iOS / Android / desktop followed end to end by someone on the owner's side; the twelve-case real-handwriting matrix; the second-stage reviewer is text-only (transcript, findings and the paper note, no photograph), so the image-aware controls are the photo check and the blind region re-read BEFORE grading and the feedback gate AFTER it, and both vision calls use the same provider row (`writing.paper_crop_read_model` can name a different one). Whether that alternative is accepted in place of an image-aware reviewer is an owner decision.

