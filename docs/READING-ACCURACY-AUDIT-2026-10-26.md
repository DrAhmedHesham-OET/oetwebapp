# Reading accuracy audit: E2Language, OET Online and IRS (26 Oct 2026)

Answer to the owner's "Final Reading Reply". **Nothing in production was changed.** No key, accepted answer, reasoning panel,
attempt score or Materials file was touched, and no platform AI or OCR call was made. Every figure below was read from
production on 25-26 Oct 2026 (read-only SQL) or from the Jahshan collection file that candidates download.
The independent "blind" readings were done in this working session, not by the platform's AI pipeline, so they cost no product spend.
Nothing here was tested by automation (owner directive 2026-10-06) and no phone or browser test was run: **not tested - owner QA**.

## 0. Verdict

| Question | Answer |
| --- | --- |
| Are all 672 answers in the 16 exams verified? | **No.** 614 are confirmed correct, **14 database keys are wrong**, 44 are unresolved (15 need a tutor, 18 are retained with a dissent logged, 11 rest on a passage I could not read). |
| Is the downloadable key the same as the website key? | **No.** 26 printed letters are wrong (24 where the website is right, 2 where both are wrong) and 15 printed Part A entries are typos or wrong text (section 5). |
| Anything changed? | No. Every change below waits for your approval (section 9). |
| Reading closed? | **No**, and it cannot be called 100 % accurate while 14 keys are wrong and 44 questions are unresolved. |

Two findings you did not ask about:

1. **The printed keys are not safe to copy.** The Jahshan key pages contain wrong answers (for example E2 Test V, IRS Test 5) and typos (`bleeping`, `lovenox`, `itranasal`). In five places the printed key is right and the database is wrong, so the printed key cannot simply overwrite the database either.
2. **The missing passages are in the files you already hold.** The 7 "missing" PDFs (Atlas 16, 17, 18 Parts B and C; Anna Hartford 2 Part A) are present as readable images inside `Reading Jahshan OET Collection.pdf` (pages 337-345, 354-364, 374-382) and `Anna Hartford.pdf` (pages 68-69). I used them to verify the keys. You do not need to send anything to verify keys (section 7).

## 1. Scope and mapping (verified before any conclusion)

Production `SourceProvenance` confirms the order, so numbering was not trusted alone:

| Atlas | Examination | Production title (taken from one of its texts) |
| --- | --- | --- |
| 11-15 | E2Language Test I-V | Iron deficiency, Opioid dependence, ADHD, Evaluating cognitive function, Transfusion reaction |
| 16-21 | OET Online Test 1-6 | Assessing pain, Overweight and obese children, Snakebite in children, Hashimoto's thyroiditis, Vitamin C deficiency, Dengue fever |
| 22-26 | IRS Test 1-5 | Variations in HIV testing, Tuberculosis, Deep vein thrombosis, Schizophrenia, Inguinal hernia |

All 16 are published, candidate-visible, 42 questions each (20 / 6 / 16), 672 questions in total. Part B and Part C contain unrelated texts, so a title never describes every question.

## 2. Method (what "verified" means here)

Four sources were compared for every question:

1. The production key (`CorrectAnswerJson`, `AcceptedSynonymsJson`) and its stored reasoning panel.
2. The **printed key**, extracted from the Jahshan collection answer pages (pages 249-250, 267-268, 284-285, 307-308, 329-330, 346-347, 365-366, 383-384, 403-404, 422-423, 440-441, 463-464, 485-486, 507-508, 529-530, 551-552). E2 Test I's Part B/C key is an image; I read it directly.
3. The **passage itself**: stored paper text, plus image pages read from the collection for the parts whose text layer is empty.
4. A **blind reading**: every Part B and Part C question (352) was solved again from the passage alone, without either key, then compared. Atlas 16-18 Parts B/C were solved from the collection images; Atlas 21 Part C text 1 paragraphs 3-4 were solved from images because the stored text lacks them.

Verdict classes (the master sheet carries one per question):

| Class | Meaning | Count |
| --- | --- | --- |
| Confirmed | Database key = printed key = blind reading (Part A: key matches printed key and the passage or validated quotation) | 590 |
| Printed key wrong | Database key confirmed from the passage; the printed key page is wrong | 24 |
| Database key wrong | Passage proves the production key wrong (correction proposed) | 14 |
| Tutor | Passage allows two answers or the question is weak; no change proposed | 15 |
| Retained | Publisher key and database agree; a blind reading dissents; key kept, dissent logged | 18 |
| Source unreadable | Key equals the printed key but the passage is an image or vector page I could not read | 11 |

**Rule applied:** a production key is proposed for change only when the passage proves it wrong. Where publisher key and database agree and a second reading disagrees, the key is kept and logged (your rule: never change an answer because a second AI disagrees).
"Confirmed" for the 590 rests on three agreeing sources, not on a human re-reading of each one; the 61 disputed Part B/C items were each read against the passage by me.

## 3. A. Examination-by-examination audit

| Atlas | Examination | Qs | Confirmed correct | Printed key wrong, database right | Database key wrong | Tutor | Retained (dissent logged) | Source unreadable |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 11 | E2Language Test I | 42 | 41 | 1 | 0 | 0 | 0 | 0 |
| 12 | E2Language Test II | 42 | 42 | 0 | 0 | 0 | 0 | 0 |
| 13 | E2Language Test III | 42 | 39 | 0 | 0 | 1 | 2 | 0 |
| 14 | E2Language Test IV | 42 | 40 | 1 | 0 | 0 | 1 | 0 |
| 15 | E2Language Test V | 42 | 37 | 4 | 0 | 0 | 1 | 0 |
| 16 | OET Online Test 1 | 42 | 30 | 2 | 0 | 1 | 1 | 8 |
| 17 | OET Online Test 2 | 42 | 36 | 4 | 1 | 0 | 1 | 0 |
| 18 | OET Online Test 3 | 42 | 38 | 1 | 2 | 0 | 1 | 0 |
| 19 | OET Online Test 4 | 42 | 34 | 1 | 3 | 2 | 0 | 2 |
| 20 | OET Online Test 5 | 42 | 39 | 0 | 1 | 0 | 2 | 0 |
| 21 | OET Online Test 6 | 42 | 37 | 0 | 0 | 0 | 4 | 1 |
| 22 | IRS Test 1 | 42 | 38 | 2 | 0 | 0 | 2 | 0 |
| 23 | IRS Test 2 | 42 | 32 | 3 | 3 | 3 | 1 | 0 |
| 24 | IRS Test 3 | 42 | 39 | 1 | 0 | 1 | 1 | 0 |
| 25 | IRS Test 4 | 42 | 37 | 2 | 0 | 3 | 0 | 0 |
| 26 | IRS Test 5 | 42 | 31 | 2 | 4 | 4 | 1 | 0 |
| | **Total** | **672** | **590** | **24** | **14** | **15** | **18** | **11** |

Final verification status: **Atlas 12 fully confirmed; Atlas 11 confirmed with one printed-key page error; every other exam has at least one open item.** Your suspicion about E2Language and OET Online was right: E2 Test V and OET Online Tests 2-4 carry printed-key errors, and OET Online Tests 2-5 carry database errors. IRS Tests 2 and 5 are the weakest (IRS questions are poorly authored; several have two defensible answers).

### 3.1 The two items you named

- **Atlas 19 / OET Online Test 4, Part C Q15 ("In the first paragraph, what do we learn about drinking coffee?"). Database B is wrong; the printed C is right.** Paragraph 1 says: *"Drinking more than three cups a day was not linked to harm, but the beneficial effects were less pronounced."* That is option C ("Beneficial effects reduce if you drink four or more cups a day"). A is contradicted ("not linked to harm"). B ("healthier than scientists had previously believed") and D ("usually live longer") are not stated. A blind reading independently chose C. Nobody on record has answered this question correctly; no mark moves.
- **Atlas 13 / E2Language Test III, Part C Q16 (bushfires).** The key B is **retained, not confirmed**. Publisher key and database both say B. The analogy ("vaccination can starve an outbreak the same way firebreaks starve a bushfire ... a disease can even be eliminated") describes how vaccination stops spread and the next sentence reaches elimination, which supports B. But "emphasise the effectiveness of herd immunity" (A) is also defensible, and two independent readings (the earlier AI review and mine) preferred A. I cannot confirm B beyond doubt, so I changed nothing and put it in the tutor packet.

## 4. B. Answer-key correction log: 14 database keys wrong (for your approval)

Sheet: `docs/reading-reports/reading-key-corrections-for-approval-2026-10-26.csv` (evidence and score effect per row; approval column left blank).

| Exam | Part | Q | Old key | New key | Source evidence | Confidence | Mark effect if approved | Status |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| OET Online 4 | C | 15 | B | **C** | "not linked to harm, but the beneficial effects were less pronounced" | High | none (1 answer, wrong either way) | Awaiting approval |
| OET Online 3 | B | 5 | A | **C** | Only RACGP *Fellows* "may choose to remove or not remove their name" | High | +1 (1 attempt) | Awaiting approval |
| IRS 2 | B | 3 | C | **A** | Stem is "The extract **fails** to give information about": the extract covers regulations and risk assessment, not injury-reducing practices. Printed key (B) is wrong too | High | +1 (1 attempt) | Awaiting approval |
| IRS 5 | C | 19 | C | **A** | "Australians were already the highest per capita users of analgesics in the world" | High | +1 (1 attempt) | Awaiting approval |
| IRS 5 | C | 21 | A | **C** | "medication reduced pain by only about 30%" | High | +1 / **-2** (3 attempts) | Awaiting approval |
| IRS 5 | C | 18 | B | **A** (tutor: A or D) | "Doctor-shopped" = visiting many doctors for prescriptions; database B ("bargaining with medics") unsupported | Medium | +3 (3 attempts) | Awaiting approval |
| IRS 5 | C | 22 | B | **C** | "This shift" = painkiller addicts up, heroin-abuse visits down (D differs only "users") | Medium | +2 / **-1** (3 attempts) | Awaiting approval |
| OET Online 2 | A | 16 | poor intake | **food intake** | Text C: "After puberty, food intake increases". The printed key also says "Poor intake" | High | +1 (1 attempt) | Awaiting approval |
| OET Online 3 | A | 10 | clinical toxicology | **clinical toxicologist** (accept toxicology) | Flowchart: "Consult with clinical toxicologist"; the blank follows "a" | Medium | +2 (2 attempts) | Awaiting approval |
| IRS 2 | A | 9 | 10 | **18 mg** (accept 18, 18 mg/kg) | Text C: streptomycin 12-18 mg/kg; maximum is 18 | High | +2 (2 attempts) | Awaiting approval |
| IRS 2 | A | 19 | stem copy of Q17; key 20 | stem: "___ is suspected on patients who visit the health sector on their own interest"; key **Tuberculosis** | The stored stem duplicates Q17; two candidates answered "swelling" to the stem they were shown | High | **Your decision**: credit those two answers as given (+2) or not | Awaiting approval |
| OET Online 4 | A | 14 | subclinical hypothyroidism | **sub-clinical hypothyroidism** (accept both) | Text C prints "Sub-clinical"; learners must not change the form | High | none | Awaiting approval |
| OET Online 4 | A | 17 | laboratory error | **Lab error** (accept laboratory error) | Text C prints "Lab error" | High | none | Awaiting approval |
| OET Online 5 | A | 8 | a few months | **few months** (accept a few months) | The stem already reads "takes only a ___" | Medium | none | Awaiting approval |

IRS 5 Q20 (key A is unsupported; B or C) and IRS 3 Q22 ("futile": C needless vs D unprofitable; two candidates would lose a mark) are **not** proposed as changes; they are in the tutor packet.

### 4.1 Accepted alternatives (additive, approval needed)

`reading-part-a-accepted-variants-2026-10-26.csv` lists **62 Part A questions** whose printed key shows approved alternatives the database does not accept (for example "one to three days", "three times per week", "Day to day", "Systolic BP", "97% to 98%", "elastic compression stocking"). Today a candidate who writes the printed alternative is marked wrong, because grading is exact apart from trim and case. Adding them can only add credit. Printed typos were excluded (for example "Clinical toxology", "itranasal", "resperidone").

### 4.2 Printed answers that are wrong or garbled (Materials only; database already right)

Examples: E2 V Part A Q3 (A, should be C), Part B Q1 (A, should be B), Q4 (B, should be C), Part C Q7 (A, should be B); OET Online 3 Q10 `Clinical toxology`, IRS 3 Q9 `bleeping` (should be excessive bleeding), IRS 3 Q19 `lovenox` (dalteparin is **Fragmin**), IRS 5 Q18 `symptoms` (the text says **pain**), OET Online 2 Q11 `?? Healthy` (growth status), Q14 `The ega and gender`. Full list in section 5.

## 5. C. Website and Materials synchronisation

Nothing has been synchronised yet. Current state per surface:

| Surface | State today | After approval |
| --- | --- | --- |
| Computer-based grading (Part A, B, C, Full exam) | Uses the production keys, which are wrong for 14 questions and lack 62 approved alternatives | Apply the approved keys and variants through the admin question editor (audited; the question fingerprint changes) |
| Candidate result and question review | Reads the same keys | Follows automatically |
| Source Evidence & Reasoning | A key change stops the old panel being served at once. For the 14 changed keys the panels must be rewritten (the IRS 2 Q3 panel currently argues for the wrong answer) | Rewrite 14 panels (one Claude Max call each or by hand); nothing else is regenerated |
| Downloadable Reading Materials | One file, `Reading Jahshan OET Collection.pdf` (122,640,475 bytes, shared scope, every profession), holds the printed keys | See below |

**Materials correction list:** `reading-materials-key-page-corrections-2026-10-26.csv`, 41 entries (26 wrong letters, 13 typos or wrong text, 2 wrong keys), each with the collection page (the 32 key pages listed in section 2). The one entry marked "tentative" (IRS 5 Q18) waits for the tutor.

**Method I recommend (needs your approval):** follow the Listening precedent (`ListeningScriptMaterialsService`): a server-side admin action that renders the corrected key pages from the production keys and swaps them into the collection, replaces the media asset **in place** (one file, one row, so no outdated duplicate exists), keeps the original asset untouched for audit, and writes an audit event with the old and new fingerprints. The folder is a shared "Reading" folder, so every profession gets the same file. Cost: a PDF page-splice step (the backend has QuestPDF and PdfPig only; PdfPig's merger would be used). Trade-off: the regenerated key pages will not keep the publisher's typography. I did not build it: it changes candidate-facing files and needs your yes first.

## 6. Tutor packet (33 items) and the 63 conflicts

`reading-tutor-packet-2026-10-26.csv`: for each of the 15 tutor and 18 retained items, the question, all options, the production key, the printed key, the blind reading and my reading with the supporting sentence. Highlights:

- **Likely key weaknesses (no change made):** IRS 2 Q18 ("to raise a red flag": A is the idiom's meaning, key C is Cleeman's judgement), IRS 4 Q18 (D "face validity, if not specificity" fits better than A), IRS 5 Q17 ("bread and butter"), IRS 4 Q2 and Q5.
- **Two defensible answers:** E2 III Q9, OET Online 1 Q17, OET Online 4 Q7 and Q10, IRS 5 Q16, IRS 5 Q20, IRS 2 Q19.
- Of the 5 `reasoning_not_supporting_key` conflicts inside these 16 exams: **3 were settled by the passage** (OET Online 4 Q15, IRS 2 Q3, IRS 5 Q21 are database errors), 1 is retained (E2 III Q16) and 1 is in the packet (IRS 4 Q5).
- The other **58 conflicts** (older sheet `reading-key-conflicts-2026-10-24.csv`) are outside these 16 exams and stay untouched for the tutor.

## 7. D. Remaining Reading recovery issues

**Missing source documents (answer to your file list).** No replacement file is needed to verify keys:

| Held part | Where the passage already is | Pages | Readable |
| --- | --- | --- | --- |
| Atlas 16 (OET Online 1) Parts B and C | Jahshan collection | 337-345 | Yes, images |
| Atlas 17 (OET Online 2) Parts B and C | Jahshan collection | 354-364 | Yes, images |
| Atlas 18 (OET Online 3) Parts B and C | Jahshan collection | 374-382 | Yes, images |
| Anna Hartford 2, Part A | `Anna Hartford.pdf` in Reading / Extra Books | 68-69 | Yes, images |

What these parts still lack is **machine-readable text** for the evidence panels. That is a targeted OCR of **31 pages** (9 + 11 + 9 + 2). I have **not** run it. The OCR tier's per-page rate must be read from the admin AI usage record before any run; I expect cents, but I will not quote a figure I have not confirmed. **Please approve a spending cap (I suggest US$5) before I run it**, or tell me to have an administrator write those panels from the pages instead.

Other recovery items in these 16 exams:

- Part A passages that are image or vector pages I could not read (11 answers: OET Online 1 Part A Text A, 8 of them; OET Online 4 Q13 and Q20; OET Online 6 Q17). Page-level OCR or a human read closes them.
- Of the 122 questions held in these 16 exams, the 15 held for content reasons (8 `answer_not_in_evidence`, 5 key conflicts, 1 quotation, 1 unreadable reply) are all decided by this audit. The other 107 are held for missing source text: their keys are now checked, but their reasoning panels stay held until text is recovered.
- **Nova answer keys (not in these 16 exams).** I checked the 26 proposals against the stored passages: **20 are literally in the passage**, 3 more (Nova 3 Q15, Nova 5 Q17, Nova 19 Q18) are two-blank or punctuation forms whose words are all in the passage, and **3 still need the original printed key** (Nova 12 Q8, Nova 13 Q12, Nova 16 Q11). Several are longer than three words ("pass instruments through the incision", five words); the Part A instruction says "a word or short phrase", so no hard cap applies, but a tutor should confirm. The combined Nova printed key is **not** in the Materials library. Still not applied.
- **36 validation failures:** 10 of them fall inside these 16 exams (8 `answer_not_in_evidence`, 1 quotation, 1 unreadable reply) and are decided here. The other 26 are unchanged.

## 8. E. Historical re-marking (read-only impact; nothing re-marked)

Only submitted attempts on the corrected questions were counted: **9 attempts** across Atlas 17, 18, 23 and 26.

| Item | Answers on record | Effect |
| --- | --- | --- |
| IRS 2 A9 (18 mg) | 2 x "18" | +2 marks, 2 attempts |
| OET Online 3 A10 (toxicologist) | 2 x "clinical toxicologist" | +2, 2 attempts |
| OET Online 2 A16 (food intake) | 1 x "food intake" | +1, 1 attempt |
| OET Online 3 B5 | 1 x C | +1, 1 attempt |
| IRS 2 B3 | 1 x A | +1, 1 attempt |
| IRS 5 C18 / C19 | A, A, A / B, A, B | +3 / +1 |
| IRS 5 C21 / C22 | A, C, A / C, C, B | **-2, +1 / +2, -1** |
| IRS 2 A19 (duplicate stem) | 2 x "swelling" | +2 only if you decide to credit them |

Net: **+11 marks** (14 gained, **3 lost**), 9 attempts, before the optional +2. The three losses are in IRS 5 (C21, C22) and fall on the same three attempts, one of which would net **-1**. Under your rule they need explicit approval; the alternative is to approve C21 and C22 only after the tutor rules.

Procedure once you approve: the platform already has a governed re-mark path (`/v1/admin/assessment-governance/re-mark-jobs`): one job per attempt and question, requested with the **original** key snapshot (it must still match the live key, so jobs are requested before the key is edited), the new snapshot and a reason; a second approval; then execute, which re-grades that attempt with the corrected key. Each job stores original and corrected score and writes one audit event per step; the original snapshot is the rollback. About 19 jobs (one for each attempt and question whose mark changes). The need to skip an attempt that carries an admin score override must be checked at execution time: the endpoint does not state it. The earlier completed re-marking (authored-variant re-mark, 66 audit events) is not touched.

## 9. Approvals needed from you

1. **14 database key corrections** (section 4). I suggest approving the high-confidence ones now and holding IRS 5 C18, C21, C22 and the IRS 2 Q19 credit decision for the tutor.
2. **62 accepted-alternative additions** (section 4.1).
3. **Materials**: approve the in-place corrected collection (section 5), or choose another way. Say whether regenerated key pages (new typography) are acceptable.
4. **Tutor packet** (33 items): name a tutor, or tell me to send it.
5. **OCR**: approve a cap (suggested US$5) for 31 pages, or have an administrator author those panels.
6. **Nova**: approve the 23 high-confidence key repairs; the 3 marked "needs printed key" stay pending.
7. **IRS 2 Q19**: credit the two "swelling" answers as shown, or not.

On your approval I will apply keys and variants through the audited admin editor, queue the governed re-mark jobs, rewrite the 14 panels, build and run the Materials sync with a preview first, then run the Part A-only, Part B-only, Part C-only and Full-exam checks you listed. The mobile layout check stays yours.

## 10. F. Final PASS / FAIL

| Item | Result |
| --- | --- |
| Printed key vs production key, all 672 questions | **PASS** (complete; 71 disagreements found, 82 questions not fully confirmed) |
| Independent passage reading of every Part B and Part C question (352) | **PASS** (completed; 61 disputed items adjudicated) |
| Part A against passage or printed key (320) | **PASS** for 309; **PENDING** for 11 (passage unreadable) |
| Atlas 19 Q15 | **Confirmed wrong in the database** (should be C); correction awaiting approval |
| Atlas 13 Q16 | **OPEN**: B retained, not confirmed; tutor |
| Production keys correct | **FAIL**: 14 wrong |
| Accepted alternatives complete | **FAIL**: 62 missing |
| Reasoning panels agree with keys | **PENDING**: 14 to rewrite after approval |
| Downloadable key = website key | **FAIL**: 26 printed letters wrong, 15 printed Part A entries wrong or garbled; not corrected |
| Historical re-marking | **NOT RUN** (impact measured only) |
| Nova 26 / 63 conflicts / validation failures | **PENDING** (decisions above) |
| Mobile layout | **Not verified** (owner QA) |

**Not claimed:** 100 % accuracy. 14 keys are wrong and 44 questions are unresolved; nothing may be called complete until those are decided.

## 11. Files

All under `docs/reading-reports/`:

- `reading-answer-key-audit-2026-10-26.csv`: one row per question (672) with database key, printed key, blind answer and confidence, verdict, proposed key and note.
- `reading-key-corrections-for-approval-2026-10-26.csv`: the 14 corrections.
- `reading-part-a-accepted-variants-2026-10-26.csv`: 62 additive alternatives.
- `reading-tutor-packet-2026-10-26.csv`: 33 items for the tutor.
- `reading-materials-key-page-corrections-2026-10-26.csv`: 41 printed-key entries with collection page numbers (26 letters, 13 typos or wrong text, 2 wrong keys).

## 12. Applied on 26 Oct 2026 (after your approval of the high-confidence corrections and the 62 alternatives)

**Done and verified in production:**

- **8 answer keys corrected:** OET Online 4 Part C Q15 (C), OET Online 3 Part B Q5 (C), IRS 2 Part B Q3 (A), IRS 5 Part C Q19 (A), OET Online 2 Part A Q16 (food intake), IRS 2 Part A Q9 (18 mg, with 18, 18 mg/kg, 18 mg per kg), OET Online 4 Part A Q14 (sub-clinical hypothyroidism) and Q17 (Lab error).
- **62 accepted alternatives added** to 62 Part A questions. In total 70 questions changed across 16 papers; each was read back afterwards and matches.
- **Held for the tutor, untouched:** IRS 5 Part C Q18, Q21, Q22 and IRS 2 Part A Q19 (key `20`, duplicated stem). Also still unchanged: OET Online 3 Part A Q10 and OET Online 5 Part A Q8 (medium confidence, not in your approval).
- **How:** published Reading papers are immutable, so each of the 16 papers went through the platform's own revision path (unpublish, save, republish, a few seconds each, no attempt was in progress). Workflow `reading-approved-corrections` (plan run, then apply), script `scripts/reading/apply-approved-corrections.mjs`, manifest `scripts/reading/approved-corrections-2026-10-26.json` (it holds the old keys, so every change is reversible).
- **Historical re-marking: 10 attempts, +12 marks, no mark lost** (audit events `assessment.remark.requested/approved/completed` x6 and `reading.marking.authored_variant_remark` x4):

| Attempt (start) | Raw | Scaled | Why |
| --- | --- | --- | --- |
| cbec96e1 (OET Online 2) | 23 to 24 | 268 to 280 | "food intake" now correct |
| 010c92f2 (IRS 5) | 27 to 28 | 315 to 327 | Part C Q19 key |
| 91fe6924 and e45c8948 (IRS 2) | 12 to 13 each | 140 to 152 | "18" for the streptomycin dose |
| 080e2a27 (IRS 2 Part B practice) | 2 to 3 | no conversion | Part B Q3 key |
| 6422ee3b (OET Online 3) | 28 to 30 | 327 to 350 | Part B Q5 key plus one accepted alternative |
| b1638ce4 (E2 V) | 28 to 30 | 327 to 350 | two accepted alternatives |
| 36d4d202 (IRS 3) | 30 to 31 | 350 to 363 | "elastic compression stocking" |
| 4c129092 (IRS 3) | 27 to 28 | 315 to 327 | "elastic compression stocking" |
| 3683f279 (E2 V) | 12 to 13 | no conversion | "critical care" |

**A defect found and fixed on the way:** the Reading re-mark job could never execute. Its endpoint asked for the concrete grading class, which is not registered, so every call was read as a request body and answered 400. It now uses `IReadingGradingService` (commit `476950e3f`, live, `LIVE_SHA_OK`). Not tested - owner QA; the six jobs then ran correctly.

**Still to come (not done):**

- **Reasoning panels.** Changing a key or an accepted alternative changes the question's fingerprint, so the stored panels for these 70 questions stop being served and the worker regenerates them on its next pass (Claude Max pool, no paid API). Until then those questions show no Source Evidence panel. At the time of writing the pass had not run (3,005 validated, 305 held, unchanged). Any that fail validation will be held and I will report them.
- **Materials key pages (section 5): DONE 26 Oct 2026.** `Reading Jahshan OET Collection` (Materials row `mfl_55bf…`, shared, every profession) now points to the corrected collection (asset `7525b77b…`, 554 pages, 67.7 MB, sha256 `8d1ad992…`). The 32 key pages (16 exams x Part A, Parts B/C) were regenerated in plain typography from the production keys; the other pages render identically (10 sampled pages compared: all identical) and all bookmarks are kept. The original asset (`0e957a32…`, sha256 `f1be7b14…`) is kept untouched for audit. Two defects on the way: the upload `complete` call answered 503 once (idempotent retry added), and the Materials swap endpoint answered HTTP 500 because it re-inserted the new asset (fixed in `MaterialsAdminEndpoints.cs`, commit `5ad8ee83a`, live). Not tested - owner QA: please download the file once from Materials and check a key page. Rebuilding after a tutor ruling is one workflow run (`reading-jahshan-keys`).
- **Tutor packet, OCR cap, Nova keys (updated 26 Oct, later):** the independent reviewer's workbook is merged into `docs/READING-TUTOR-REVIEW-2026-10-26.md`; 23 of 26 Nova keys are applied (+12 marks, 0 lost); the OCR cap and every held key wait for a decision. Final PASS/FAIL: `docs/READING-FINAL-PASS-FAIL-2026-10-26.md`.
