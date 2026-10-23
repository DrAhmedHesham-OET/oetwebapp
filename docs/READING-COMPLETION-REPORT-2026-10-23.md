# Reading completion report (23 Oct 2026)

Reply to the owner's "Reading Fixing Reply" of 23 Oct 2026. Every figure is either read from production (stated with its time, UTC) or taken from the code and the release gates. Nothing is claimed as tested that was not: owner directive 2026-10-06 means no automated QA, so the four candidate modes were not exercised on a device here (section 4).

## 0. Summary

| Item | State |
| --- | --- |
| Reasoning backfill (Source Evidence & Reasoning) | **2,951 of 3,310 questions validated (89.2 %)** at 17:01 UTC; 359 held with a stated reason; **none left to generate**. **Not closed**: the held ones are retried automatically (up to 3 attempts, six hours apart) or need the owner (below). |
| Held questions | Grouped by what each needs, with paper and question numbers (appendices A to C) and a key-review sheet (CSV) for the key conflicts. Nothing is marked complete without genuine evidence. |
| Unreadable and incomplete papers | Four root causes fixed (section 2). **213 questions on 64 paper-parts still lack their passage in the PDF the platform holds**; those PDFs need the owner's original files (appendix A). |
| Historical re-marking | **Complete: 66 attempts, 110 marks, 0 outstanding** (section 3). |
| Four candidate modes | Code review PASS for all four; **live candidate test not run (owner QA)** (section 4). |
| Provider and cost protection | Claude Max only, no paid-API fall-through, usage guard, parallelism setting (section 5). |

## 1. Reasoning coverage

### 1.1 Production figures

| Moment (UTC) | Questions | Validated | Needs review | Not generated |
| --- | --- | --- | --- | --- |
| 22 Oct 21:58 (last documented) | 3,310 | 712 | 391 | 2,207 |
| 23 Oct about 13:30 (before this round) | 3,310 | 2,679 | 418 | 213 |
| 23 Oct 16:26 | 3,310 | 2,801 | 428 | 81 |
| 23 Oct 16:48 | 3,310 | 2,928 | 354 | 28 |
| **23 Oct 17:01 (final reading)** | **3,310** | **2,951** | **359** | **0** |

3,310 candidate-visible questions on 79 published papers (80 are published; one is not candidate-visible). The "before" baseline was 1,912 stored key-only explanations.

By Reading part at 17:01 UTC:

| Part | Questions | Validated | Needs review | Not generated |
| --- | --- | --- | --- | --- |
| A | 1,580 | 1,406 | 174 | 0 |
| B | 474 | 410 | 64 | 0 |
| C | 1,256 | 1,135 | 121 | 0 |

Every validated explanation has a verbatim quotation found in the paper's own PDF text, the passage's meaning in context and why the approved answer follows; multiple-choice rows are also confirmed by a blind second reading. A question without a validated row shows "being prepared" to candidates, never the old key text.

### 1.2 The 359 held questions at 17:01 UTC

| What it needs | Count | Detail |
| --- | --- | --- |
| Source passage missing from the PDF the platform holds | 213 (64 paper-parts) | Appendix A |
| Key and evidence disagree (blind second reading chose another option) | 79 (Part B 27, Part C 52) | Appendix B |
| A draft failed a check | 67 | 36 Part A "approved answer words not in the quotation", 23 quotation not found, 5 wording, 2 letter-spacing, 1 unreadable reply (appendix C) |

Provider errors: none held (4 at 14:05 UTC, cleared by the retry fix in section 2).

### 1.3 What was done about them

- **Answer words not in the quotation: 108 down to 36.** A sample showed most were differences of form, not wrong evidence ("1-2 weeks" / "1 to 2 weeks", "Three years (of age)", plurals, "a / b" alternatives, an inserted "for"). The check now accepts those (the quotation must still be found in the paper text) and every pass first re-checks all held drafts with no model call. What remains are genuine differences between the key and the paper ("5 times" against "5-dose", a computed "693", "NS1 ELISA" absent from the quotation, "laboratory error" against "Lab error") or keys that look truncated or garbled in Nova papers: Nova 2 Q10 "infection, blo", Q14 "anaesthetic and rehabilitation ; re"; Nova 3 Q15 "sleeping ; alcoh", Q19 "serotonin ; nora"; Nova 4 Q12 "(They are) vomi", Q19 "sick people or elderly people ; el"; Nova 5 Q15 "11 mmols/lL", Q17 "examination that can quickly detect if there is any ; bl". **These are key-data defects that also affect how a candidate's answer is marked; they need the owner's decision** (the approved key is the scoring truth and this pipeline never changes it).
- **Key conflicts (79).** The blind second reading, given only the quotation and its meaning, chose a different option than the approved key. They are the questions most likely to carry a wrong or ambiguous key (or an unlucky quotation). Each is listed with paper, part and number for tutor review (appendix B, and the key-review sheet CSV sent with this report carries the question, the approved key, what the check found and the quotation); none is shown to candidates, and one question can be approved by hand from Admin > Content > Reading > "Save and approve" once checked.
- **Passages missing (212).** Section 2.

## 2. The underlying papers

Root causes found by reading production and the code, all fixed in this round:

1. **A mixed PDF was stored from its typed pages only.** A part with a held "passage missing" question is now read once page by page (typed pages kept, OCR for scanned ones) and the stored text is replaced only when usable and longer. It added text to Part A of Atlas 12, 13, 15, 16 and 18 (text replaced, for example), and for the rest it recorded the result: **the typed text and the OCR together hold only the question pages.** Page-by-page read results (audit `reading.reasoning.source_reread_pages`): Atlas 16 Part B 201 words and Part C 799 words; Atlas 17 Part B 263 and Part C 856; Atlas 18 Part B 172 and Part C 417 (a Part B paper normally holds six extracts and a Part C two long texts). Those six PDFs lack the extracts and passages, or hold them in a form neither the text layer nor the OCR can read.
2. **An OCR outage left a scanned paper unread for good.** A read that failed because the OCR provider was unavailable is now repeated after six hours.
3. **A failed call could never be retried** (4 Nova 8 Gallstones Part A questions were stuck): every call is now its own AI operation.
4. **A blank provider list fell through to the paid Anthropic API.** The batch now refuses to run without a pinned provider.

Also fixed on the way: a valid explanation is no longer rewritten when a paper text is replaced and its quotation is still in the new text (it would have regenerated about twenty valid questions per part).

**Source files the owner must supply** (no copy exists on this workstation or in the repository; the exact papers, parts and question numbers are in appendix A):

- Anna Hartford 2 (Vision Impairment) Part A: the four texts (19 of 20 questions).
- Atlas 16 (Assessing pain), Atlas 17 (Overweight and obese children), Atlas 18 (Snakebite in children): the complete Part B and Part C papers; Atlas 16 and 18 Part A (8 and 6 questions).
- Very Difficult Reading Exams 04 Part A (6), Atlas 15 Part A, Atlas 25 Part A (6) and the other single-question gaps in appendix A, which are most likely figures, tables or charts that text extraction cannot read: for those an administrator writes the explanation by hand (admin panel).

## 3. Historical re-marking

Read from production (Admin > Content > Reading > Re-marking for accepted answers), still unchanged at 16:48 UTC:

- **66 attempts re-marked, 110 marks gained, 0 answers outstanding in 0 attempts, 0 hand-set scores skipped**; 212 questions carry accepted answers. This matches the owner's count (110 answers in 66 attempts).
- Per attempt the gain was +1 on 32 attempts, +2 on 25, +3 on 8 and +4 on 1 (32 + 50 + 24 + 4 = 110, so no mark moved other than the accepted-answer ones). 26 attempts are full 42-question papers and changed scaled score (for example 315 to 363); the other 40 are part practice with no conversion.
- The run happened once, on 23 Oct 2026 at 04:33 (Asia/Karachi), when the ai-worker started after release 8912fac2f. Each attempt has one audit event `reading.marking.authored_variant_remark` with raw and scaled score before and after; the credited answers are also in the `reading.marking.accepted_variant_used` events written by the grader. Answers are untouched.
- For any future run the procedure is now controlled: each attempt is re-marked in a transaction and kept only when nothing but the accepted-answer marks changed (otherwise it is rolled back and listed), attempts begun on an older paper revision are handled the same way, and each event names every answer (question, the learner's words, before, after). `GET /v1/admin/reading/remark/status` and `POST .../run` back the admin panel.

## 4. Candidate-facing QA: Part A only, Part B only, Part C only, Full Reading Exam

Not exercised on a device or with a candidate account: the admin account used here has no Reading entitlement (the Reading page answers 403) and no attempts, and the agent never types a candidate's credentials. Verified from the code of the live build (`BuildReviewAsync`, the review page, the mock results endpoint):

| Check | A only | B only | C only | Full |
| --- | --- | --- | --- | --- |
| Questions, counts, PDFs and highlights limited to the submitted parts at the data layer (`scope`, `paperAssets`, `annotations`) | code PASS | code PASS | code PASS | code PASS |
| Correct, Incorrect and Unanswered separate (blank, empty array and JSON null are unanswered; the wrong-answer clusters list answered-but-wrong only) | code PASS | code PASS | code PASS | code PASS |
| No old "Printed key" text on the review page | code PASS | code PASS | code PASS | code PASS |
| No old "Printed key" text on the Reading mock results (found in this round: it still sent the stored key-only explanation; fixed) | code PASS | code PASS | code PASS | code PASS |
| One explanation module ("Source Evidence & Reasoning"; the old Explanation and Source evidence boxes and the per-view AI button are gone) | code PASS | code PASS | code PASS | code PASS |
| Historical attempts, saved highlights, mobile layout | owner QA | owner QA | owner QA | owner QA |

So the evidence for the four modes is **code review PASS, live candidate test NOT RUN (owner QA)**. A historical attempt created before part scope was recorded (neither question ids nor a part code) would fall back to the whole paper; whether any exist cannot be read from here.

## 5. AI provider and cost protection

- The batch is pinned to the two Claude Max accounts (`writing-claude-sub`, `writing-claude-sub-2`), `claude-sonnet-5-5`, extra-high thinking, as the owner decided. A pinned provider has no paid-API fall-through (the Max retry that covers a failed API call applies only to unpinned calls), and the batch now refuses to start with no provider.
- It never touches Writing or Speaking routes; those keep their own saved order.
- Concurrency: parallel questions (default 4), questions and minutes per pass, effort and model are admin settings (Admin > Settings > AI Gateway). New: before a pass and every three minutes during it each Max account is checked, and an account that is drained on AI Pipelines, parked by a real quota error, or at or above 75 % of its estimate (Admin > Settings > All backend tunables, "Reasoning backfill: pause an account at this usage") is left alone; when none is left the pass waits 20 minutes. **The usage percentage needs an estimated cap per account on AI Pipelines; at the time of reading both Max accounts show "No operator cap", so only drain and quota-park apply until the owner sets one.** Rolling five-hour use then: 552.6k and 520.7k tokens (this week 1.8M and 1.4M).

## 6. Release and deployment evidence

All releases compiled in `Build images` and were proved live by the ship watcher (`LIVE_SHA_OK`, serving image matched, API `/health/ready` and `/health/live` 200, migrations ok). No migration was needed.

| SHA | Content | Build images | Deploy production |
| --- | --- | --- | --- |
| `88be718fe` (with `26d0312e3`) | coverage by part and exceptions, controlled re-mark with status page, Max guard, no legacy explanation in mock results, widened answer check | 39963568531 | 39964957686 |
| `9f6db2208` | mixed PDFs read page by page | 39967101542 | 39967914564 |
| `b01931d4b` | every reasoning call retryable | 39968493751 | 39969352578 |
| `91918e04a` | held drafts re-checked across the library first; valid answers kept when a text is replaced | 39978608247 | 39979400774 |
| `3b47d0d86` | **bug fix in my own release 1: the bracket regex of the widened check had lost its backslashes, so it never matched** (found by reading production: answer-words holds had risen from 97 to 108; after the fix they fell to 36) | 39987203412 | 39987837452 |

Push-to-live was 450 to 770 s against the 300 s target (build and rollout time; no gate was skipped).

## 7. Not tested, risks and open decisions

- **Not tested - owner QA:** the four candidate modes on a device, mobile layouts, historical attempts, the admin controls added this round (part table, exceptions CSV, re-marking panel).
- **Risk:** the Max accounts also serve Writing and Speaking and extra-high thinking is the heaviest setting; the usage guard only works once account caps are entered.
- **Owner decisions open:** (1) the truncated or garbled Nova keys in section 1.3; (2) the 79 key conflicts; (3) supplying the source files in section 2; (4) entering per-account usage estimates on AI Pipelines.

## Appendix A. Passage missing from the PDF (64 paper-parts, 213 questions at 17:01 UTC; the list below is the 16:26 UTC reading: 63 paper-parts, 211 questions)

Format: paper, part, question numbers (count). AnnaH = Anna Hartford, Atlas = Atlas Practice Series, Nova = Nova Practice Series, VDRE = Very Difficult Reading Exams. The admin report's "Download exceptions (CSV)" gives the question ids.

AnnaH 1 A Q4,6,9,17 (4); AnnaH 1 C Q10 (1); AnnaH 2 A Q1-2,4-20 (19); AnnaH 2 B Q1,6 (2); AnnaH 3 A Q7-8,10,13,16 (5); AnnaH 3 B Q2 (1); Atlas 02 A Q18-19 (2); Atlas 06 A Q11-13 (3); Atlas 09 A Q4,11-12,17-18 (5); Atlas 11 A Q5,7,10,13,18 (5); Atlas 16 A Q1,3,8,10-11,13,19-20 (8); Atlas 16 B Q1-6 (6); Atlas 16 C Q7-22 (16); Atlas 17 B Q1-6 (6); Atlas 17 C Q7-22 (16); Atlas 18 A Q5-6,11,16-17,19 (6); Atlas 18 B Q1-6 (6); Atlas 18 C Q7-22 (16); Atlas 19 A Q13,20 (2); Atlas 20 A Q11-12,16,18 (4); Atlas 21 C Q8,10-11 (3); Atlas 22 A Q13,19 (2); Atlas 23 A Q9,19 (2); Atlas 25 A Q5-6,13-16 (6); Atlas 26 A Q9,17,20 (3); Atlas Kaplan asthma and ECT A Q8,14-15,17 (4); Nova 01 A Q12 (1); Nova 07 C Q13 (1); Nova 14 B Q3,6 (2); VDRE 01 A Q15 (1); VDRE 01 B Q5-6 (2); VDRE 02 A Q16 (1); VDRE 02 B Q2,4 (2); VDRE 03 A Q1,5 (2); VDRE 04 A Q2-4,17,19-20 (6); VDRE 05 B Q6 (1); VDRE 05 C Q13 (1); VDRE 08 A Q19 (1); VDRE 09 A Q16-17 (2); VDRE 09 C Q12,14 (2); VDRE 10 C Q14 (1); VDRE 11 A Q8 (1); VDRE 11 C Q22 (1); VDRE 12 A Q1 (1); VDRE 12 C Q13 (1); VDRE 13 B Q1 (1); VDRE 15 A Q1 (1); VDRE 15 C Q14,20 (2); VDRE 16 A Q12-13,17 (3); VDRE 16 B Q1 (1); VDRE 17 A Q16-17,20 (3); VDRE 17 B Q1 (1); VDRE 17 C Q8 (1); VDRE 19 A Q15,18-19 (3); VDRE 19 B Q6 (1); VDRE 20 A Q7 (1); VDRE 20 C Q10,13 (2); VDRE 21 A Q11 (1); VDRE 22 A Q8,17 (2); VDRE 22 B Q4 (1); VDRE 22 C Q13 (1); VDRE 23 B Q4 (1); VDRE 23 C Q7,17 (2).

## Appendix B. Key and evidence disagree (list from 16:26 UTC: 78; 75 at 16:48; 79 at 17:01 after retries)

AnnaH 1 B Q6; AnnaH 1 C Q8,11,14; AnnaH 2 B Q3; Atlas 13 C Q16; Atlas 19 C Q15; Atlas 23 B Q3; Atlas 25 B Q5; Atlas 26 C Q21; Atlas Kaplan asthma and ECT C Q22; Jayden 1 B Q5; Jayden 3 B Q2; Nova 01 B Q5; Nova 01 C Q15,21; Nova 02 C Q20; Nova 04 C Q15-16; Nova 05 C Q8,19; Nova 07 C Q22; Nova 08 B Q5; Nova 10 B Q1; Nova 16 C Q22; VDRE 02 B Q6; VDRE 02 C Q16,21; VDRE 03 C Q10; VDRE 04 C Q11,19; VDRE 05 B Q5; VDRE 07 C Q21; VDRE 08 B Q1; VDRE 08 C Q7-8; VDRE 10 C Q16; VDRE 11 B Q2,4,6; VDRE 11 C Q13; VDRE 12 B Q5; VDRE 12 C Q8-9,12,15,21; VDRE 13 C Q9,15; VDRE 14 C Q17; VDRE 15 B Q4-6; VDRE 15 C Q17; VDRE 16 B Q5; VDRE 16 C Q11,13,18; VDRE 17 C Q10; VDRE 18 B Q2,4,6; VDRE 18 C Q15; VDRE 19 C Q13; VDRE 20 C Q8,16; VDRE 21 C Q9,19-20,22; VDRE 22 B Q1,3; VDRE 22 C Q17; VDRE 23 B Q2; VDRE 23 C Q9-10,12,16.

## Appendix C. A draft failed a check (list from 16:48 UTC: 67, still 67 at 17:01; Part A unless stated)

Atlas 02 Q1,12,16-17; Atlas 04 Q9,13; Atlas 07 Q17; Atlas 09 Q5,8-10; Atlas 11 Q8,17; Atlas 12 Q3,11; Atlas 13 Q1; Atlas 14 Q17; Atlas 15 Q1-2,5,12,16; Atlas 17 Q16; Atlas 18 Q4,14-15,18; Atlas 19 Q14,17; Atlas 21 Q17; Atlas 22 Q20; Atlas 23 Q5; Atlas 25 Part C Q10; Atlas 26 Part C Q18; Jayden 1 Q20; Jayden 4 Part B Q2; Jayden 5 Q10; Nova 02 Q10; Nova 04 Q12; Nova 05 Q15; Nova 06 Q12; Nova 13 Q10,12; Nova 14 Q6,14; Nova 15 Q10; Nova 16 Q11,16; Nova 17 Q12; Nova 18 Q9; VDRE 01 Q19; VDRE 02 Q13,20; VDRE 03 Q14; VDRE 04 Q9; VDRE 05 Q8,11; VDRE 07 Q14; VDRE 08 Q9; VDRE 09 Q11; VDRE 12 Q9; VDRE 14 Part B Q2; VDRE 15 Q11; VDRE 20 Q10; VDRE 21 Q10; VDRE 22 Q12; VDRE 24 Q12.
