# Reading recovery — answer to the owner's second message (24 Oct 2026)

This is the follow-up to `docs/READING-PASS-FAIL-2026-10-24.md`. It records what was done after the
owner's instruction to recover the isolated Source Evidence gaps, prepare the 26 Nova key corrections,
leave the key conflicts for a tutor, and confirm the remaining validation failures.

**Cost position:** this round made **no model call, no OCR call and no key change**. No question was
regenerated. Nothing was written to a candidate-facing panel that could not be verified against a
source. The only production reads were the coverage report, the held rows and their historical answers.

## 1. Current state (production, 24 Oct 2026 17:23 UTC)

| Measure | Count |
| --- | --- |
| Published, candidate-visible Reading papers | 79 |
| Reading questions | 3,310 |
| Validated Source Evidence & Reasoning | 3,005 |
| Held for review | **305** |
| Not generated | 0 |

Held by reason:

| Reason | Count | What it means |
| --- | --- | --- |
| `source_text_incomplete` | 206 | The stored text for that part does not carry the passage the question relies on |
| `reasoning_not_supporting_key` | 63 | A blind second reading chose a different option (key conflict) |
| `answer_not_in_evidence` | 32 | The quotation does not contain the approved answer's words |
| `quote_not_in_source` | 2 | The quotation is not in the stored paper text |
| `unreadable_reply` | 2 | The model reply was not the requested JSON (automatic retry) |

The 206 `source_text_incomplete` rows are **85 questions in the 7 papers whose passage file is not in the
platform** plus **121 isolated gaps inside otherwise readable parts**. The 128 in the first report is now
121 (net −7; 10 questions were validated and 3 moved into the queue since that report).

## 2. The 121 isolated gaps — what "targeted recovery" actually found

Every one of the 54 parts that holds an isolated gap has **already had the page-by-page re-read**
(`reading.reasoning.source_reread_pages`) that the first report proposed as the first recovery step. The
audit trail is unambiguous:

| Re-read outcome for the 54 parts | Parts |
| --- | --- |
| `replaced` — a longer text was stored | 16 |
| `still_unusable` — the re-read could not add the missing passage | 38 |

The samples explain why. The missing part is usually a **whole text section or a table/figure**, not a
few scrambled words:

- **Atlas 09 — Head injuries Part A:** `Text B` is empty in the stored text (page 193 was not read). Q4,
  Q11, Q12, Q17 and Q18 all depend on it.
- **Atlas 11 — Iron deficiency Part A:** `Text D` is empty (page 231); Q10, Q13 and Q18 are the iron
  forms/dosage table that is not in the text.
- **Atlas 20 — Vitamin C deficiency Part A:** `Text B` is only the sentence "The recommended daily intake
  of vitamin C varies ..."; the RDA table that answers Q11, Q12, Q16 and Q18 is not in the text.
- **Atlas 25 — Schizophrenia Part A:** `Text C` is empty (page 512); Q5, Q6, Q13–Q16 are its drug table.
- **Atlas 06 — Nasogastric tubes Part A:** `Text C` is stored as `![img-1.jpeg]`; Q11–Q13 are the
  aspiration procedure in that image.

The 121 split into two recovery classes, with the exact rows in
`docs/reading-reports/reading-evidence-gaps-2026-10-24.csv`:

| Class | Questions | What is required |
| --- | --- | --- |
| The answer (or, for a matching question, the named text section) is present in the passage portion of the stored text | 46 | A human must confirm the supporting sentence, then write the panel. The occurrence is often a heading or another question, so presence alone is **not** proof. |
| The answer is not in the stored text at all | 75 | Page-level read of the missing text/table/figure: targeted OCR, or an administrator writing from the PDF page. |

**No panel was mass-written from the stored text.** Each candidate checked either had no sentence that
supports the approved answer or only a heading/table label. Saving such a panel would need
`OverrideChecks`, which would present a quotation as the paper's own words when the stored paper does not
contain it. That is the one thing the panel contract exists to prevent, so it was not done.

**What closes these 121 safely:** either (a) the owner approves a **bounded OCR of the specific missing
pages** (the paid OCR tier already used for Listening/Reading re-reads), or (b) an administrator writes
each panel with the PDF page open. Neither is a full-catalogue regeneration and neither touches the 3,005
validated questions. If the owner approves (a), the run can be scoped to the 54 parts / missing page
ranges, not the whole catalogue.

## 3. The 26 truncated Nova answer keys — exact proposed corrections

The complete sheet is `docs/reading-reports/nova-key-corrections-2026-10-24.csv`. It gives the stored key,
the proposed answer, the accepted forms, the source sentence and the historical impact for each row.

**Important limit on "verified original printed answer key":** the platform holds only the cropped
part PDFs (`nova-NN-PartA/B/C.pdf`). The combined `Nova Practice Series Reading Tests.pdf` that the
provenance names — the file with the green printed key after each part — is **not recorded in
`MediaAssets` and was not found by name on the VPS**. The part PDFs contain the question pages, not the
key page. So the 23 high-confidence proposals below are verified against the **passage wording** and the
untruncated accepted form already stored on the same row; the 3 marked **needs printed key** must be
confirmed against the original before they are applied.

| Examination | Q | Stored (truncated) | Proposed answer | Confidence |
| --- | --- | --- | --- | --- |
| Nova 02 — Total Knee Replacement | A Q8 | `opioid analgesia is administered using a patie` | `opioid analgesia` | high |
| Nova 02 — Total Knee Replacement | A Q10 | `infection, blo` | `infection and blood clots` | high |
| Nova 02 — Total Knee Replacement | A Q18 | `10 meters and go up and down stairs with a walkin` | `10 meters` | high |
| Nova 03 — Clinical Depression | A Q12 | `Suicid` | `suicidal thoughts` | high |
| Nova 03 — Clinical Depression | A Q14 | `psychological symptoms and the duration they have bee` | `psychological symptoms` | high |
| Nova 03 — Clinical Depression | A Q15 | `sleeping ; alcoh` | `sleeping ; alcohol` | high |
| Nova 03 — Clinical Depression | A Q19 | `serotonin ; nora` | `serotonin ; noradrenaline` | high |
| Nova 04 — Norovirus | A Q12 | `They are) vomi` | `vomiting` | high |
| Nova 05 — Diabetes | A Q17 | `examination that can quickly detect if there is any ; bl` | `examination ; blood vessels` | high |
| Nova 06 — Glandular Fever | A Q10 | `Good hand hygiene is the best way to avoid getting gla` | `good hand hygiene` | high |
| Nova 06 — Glandular Fever | A Q11 | `Contact sports and heavy lifting should be avoi` | `contact sports` | high |
| Nova 09 — Overweight and Obesity | A Q10 | `over 340 million children and adolescents aged 5-19 wer` | `over 340 million` | high |
| Nova 09 — Overweight and Obesity | A Q17 | `personal choice' and resisting political change - compa` | `personal choice` | high |
| Nova 10 — COPD | A Q13 | `Chronic bronchitis is long term inflammation of the bro` | `chronic bronchitis` | high |
| Nova 10 — COPD | A Q14 | `Stopping smoking is the most important way to ease symp` | `stopping smoking` | high |
| Nova 12 — Necrotising Fasciitis | A Q8 | `Surgical, accid` | `surgical and accidental wounds` | **needs printed key** |
| Nova 12 — Necrotising Fasciitis | A Q10 | `bacterial infection that affects the tissue benea` | `bacterial infection` | high |
| Nova 13 — Tobacco Smoking | A Q12 | `Australian gove` | `the Australian government` | **needs printed key** |
| Nova 15 — Ganglion Cyst | A Q18 | `pass instruments through the incision to remove the cys` | `pass instruments through the incision` | high |
| Nova 15 — Ganglion Cyst | A Q20 | `liquid contents of the cysts out of the sac via the syr` | `liquid contents` | high |
| Nova 16 — Chicken Pox and Shingles | A Q11 | `Chicken pox, zo` | `chickenpox and zoster vaccines` | **needs printed key** |
| Nova 17 — Varicose Veins | A Q12 | `Menopause, preg` | `menopause and pregnancy` | high |
| Nova 18 — Appendicitis | A Q9 | `Size [of a] fin` | `size of a finger` | high |
| Nova 19 — Back Pain | A Q16 | `heat or cold packs and gentle exercise TEXT 4 Specif` | `heat or cold` | high |
| Nova 19 — Back Pain | A Q18 | `walking, swimmi` | `walking and swimming` | high |
| Nova 20 — Menopause | A Q17 | `Premature ovari` | `premature ovarian failure` | high |

Why these are safe: several rows already store the correct short answer in `AcceptedSynonymsJson`
(`opioid`, `10 meters`, `personal choice`, `heat or cold`, `liquid contents`), and the passage states the
answer in the same words. The proposed correction removes the truncated sentence and keeps the authored
variants; it does not invent a new answer.

### 3.1 Historical attempts affected (read-only, before any change)

| Measure | Count |
| --- | --- |
| Historical answers on record for the 26 questions | 21 |
| Answers that would become correct under the proposed keys | **13** |
| Distinct attempts affected | **10** |

The 13 answers are `Opioid analgesia` (2), `infection and blood clots` (2), `suicidal thoughts`,
`vomiting`, `good hand hygiene`, `chronic bronchitis`, `stopping smoking`, `menopause and pregnancy`,
`size of a finger`, `Walking, swimming`, and `walking` (the last only if `walking` is kept as an accepted
form of Q18). The six answers in the 26 rows that remain wrong under the corrected key are not key
defects: they are whole-sentence answers (`sleeping and increased alcohol intake`, `the levels of the
chemical serotonin and noradrenaline`, etc.) or a different answer, and must not be credited.

### 3.2 Safe re-mark procedure, once the owner approves

1. Apply the approved key and accepted forms in the admin question editor (audited; the question
   fingerprint changes, so the old reasoning row stops being served automatically).
2. Recompute **only** the answers to those questions with the real `IReadingGradingService`, update
   `ReadingAnswers.IsCorrect` / `PointsEarned`, then recompute the affected attempts' raw and scaled
   scores. Skip any attempt with an admin score override.
3. Write one audit event per attempt (`reading.marking.key_repair`) with the before/after raw score.
4. Re-author the 26 panels from the paper (manual; do not regenerate the catalogue).
5. Re-run `ReadingAuthoredVariantRemark`; it should report 0 outstanding.

The existing authored-variant re-mark cannot do this on its own: it credits synonyms, it does not
recompute a changed key. The re-mark must be a deliberate, audited run after the key edit.

## 4. The 66 key conflicts

Still pending, as instructed: **63** currently hold `reasoning_not_supporting_key` (3 fewer than the first
report). The tutor sheet is unchanged:
`docs/reading-reports/reading-key-conflicts-2026-10-24.csv` (66 rows; the 3 that cleared are no longer
held, but the sheet is kept complete for the tutor's single pass). No key was changed, and the Nova 26
rows above are a separate defect — they are not part of the 63.

## 5. The 38 validation failures — confirmed, now 36

| Check | Count | Kind |
| --- | --- | --- |
| `answer_not_in_evidence` | 32 | 26 independent manual decisions + 6 blocked on the Nova key repair |
| `quote_not_in_source` | 2 | manual: Atlas 11 A Q17 (scrambled text layer) and VDRE 14 B Q2 |
| `unreadable_reply` | 2 | technical: automatic retry, no person needed |
| `evidence_garbled` | 0 | cleared since the report (Atlas 18 A Q14) |
| **Total** | **36** | **34 manual decisions, 2 technical retries** |

Two of the 38 have cleared since the report: one `evidence_garbled` and one `answer_not_in_evidence`
(validated by the re-check pass with no model call). The six `answer_not_in_evidence` rows that are also
Nova truncated keys are Nova 02 Q10, Nova 04 Q12, Nova 13 Q12, Nova 16 Q11, Nova 17 Q12 and Nova 18 Q9;
repairing those keys removes them from this list. The remaining 26 independent rows need a person to
decide whether the key is a paraphrase of the paper or the quotation must be rewritten; they are not
technical retries.

## 6. The 7 missing source PDFs

Unchanged: 85 questions in Anna Hartford 2 Part A and Atlas 16/17/18 Parts B and C. The page-by-page
re-read ran on those parts and added no article; only a replacement file closes them. The exact files are
listed in section 1A of the first report.

## 7. What needs the owner now

1. **Approve the 23 high-confidence Nova key repairs** (and send the printed key for the 3 marked rows if
   you want them included). Approval unlocks the 13-answer / 10-attempt re-mark.
2. **Approve a bounded OCR of the missing pages for the 75 page/table gaps**, or ask an administrator to
   write those panels from the PDF page. The 46 text-present candidates still need a human confirmation
   of the supporting sentence.
3. **Tutor ruling on the 63 key conflicts** (the CSV is ready).
4. **The 7 PDFs** (section 6).
5. **Mobile visual QA** of the Reading results page — yours, as agreed.

No catalogue regeneration is proposed and no paid call is included in items 1–5 except the OCR in item 2,
which is explicitly scoped and needs your approval first.
