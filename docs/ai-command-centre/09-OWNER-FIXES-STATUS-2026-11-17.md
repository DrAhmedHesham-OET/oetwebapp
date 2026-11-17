# Writing and Speaking Factories: owner testing notes of 17 November 2026, status

For Dr Ahmed Hesham. This answers the brief "Factories: fix + simplify" (`OET_AI_Writing_Speaking_Factory_Fixes_English_17Nov2026.pdf`) point by point.
Nothing below is "tested". The repository has no test runner by your directive of 6 October 2026, nothing was compiled on the workstation, and no paid
provider call has been made by the Command Centre. Every status is therefore **IMPLEMENTED, NOT YET TESTED** until you (or a Super Admin) run it once.
The one-page click-by-click flow is `08-FACTORIES-SIMPLIFIED-FLOW-2026-11-17.html` (open it in a browser, print it to PDF).

## 1. The short answer

The three blockers in your screenshots were two different things:

1. **A JPG was refused** because the letter uploader reused the Knowledge centre's file-type list (PDF, Word, text only). It now has its own validation by the
   real bytes of the file and accepts JPG/JPEG, PNG, HEIC/HEIF, WEBP, PDF, DOCX and TXT.
2. **"PLANNED" and "generation OFF"** are activation, not unfinished development. They are the safe shipped state (generation off, Writing paid calls off,
   model reviews off, no provider allowed, both agents PLANNED, no bundle). A new **Readiness / Fix setup** checklist on every factory screen now names the exact
   reason for every blocked item, and a Super Admin can apply the safe fixes in one click. Activation spends money, so it was not done for you.
3. **Too many choices.** Both factories now start from one sentence.

## 2. Point by point

### 01 Writing / Assessment: "Make letter upload effortless"

| Your requirement | What exists now | Where |
| --- | --- | --- |
| Two large upload buttons, Paste Text kept | "Upload Candidate Letter" and "Upload Case Notes / Writing Task (optional)", each with a Take photo button for phones; the text boxes stay for pasting | Writing Factory > Assess a candidate letter |
| Accept JPG/JPEG, PNG, HEIC/HEIF, WEBP, PDF, DOCX, TXT with workflow-specific validation | The type is decided from the file's real first bytes (a renamed file is refused with a plain reason). The Knowledge centre's list is no longer used. Limits are settings (largest file 25 MB, most pages 60) | `AiccWrLetterReader`, settings `aicc.wr.letter_*` |
| Many sequential photo pages, thumbnails, reorder, rotate, preview before reading | Pages are read one at a time, so a long letter is never cut short. Each page card has a thumbnail, page number, move up/down (and drag), rotate left/right, remove and a larger preview. Photos are shrunk in the browser first | Same screen |
| OCR can be corrected | Every page is read once, then the whole text is one editable box ("check it against the photos and correct any misread word"). The text exactly as read is kept, so the report can print it beside the corrected text | Same screen; the report |
| Ignore printed booklet text | A handwriting photo is read by the vision reader, which labels each line handwritten or printed; printed lines are removed and listed. The platform's booklet filter then removes anything it recognises by wording | `AiccWrLetterReader` |
| Auto-detect the letter type (and profession) with confidence and an editable suggestion | Letter type and profession default to Auto-detect. The screen shows the suggestion, its confidence (high/medium/low), the reasons and the alternatives, with a Use this suggestion button. Pure wording rules: free, no model call. Thresholds are settings | `AiccWrLetterTypeDetector` |
| Letter-only mode: language, organisation, genre, identifiable purpose; mark case-note-dependent judgements; no misleading 500 score | With no case notes the test is **Letter only**. Genre and style, Organisation and layout, and Language are judged; Purpose and Conciseness are marked provisional; **Content is marked not assessed**; every correction must quote the letter exactly or it is dropped; layout checks (date, address, salutation, Re: line, sign-off, paragraphs, length) are done by plain rules. Each judged criterion gets a quality level (strong / secure / developing / weak), **never an OET score, and there is no overall /500 score** | `AiccWrLetterOnly`, the result screen and the PDF |
| With case notes: the existing Writing grader, rulebook and secondary review; 6 criteria, errors, evidence, OCR text, printable correction PDF | Unchanged engine (the website's own). The case-notes file is read and split into the writing task and the note lines for you to check. The report now prints the letter with **numbered corrections [n] in place**, the OCR text and the files it came from | `WritingSubmissionEvaluationPipeline.AdminAssess`, the report |

### 02 Writing / Generation: "One idea in. Full task out."

| Your requirement | What exists now |
| --- | --- |
| One required free-text field | "Describe the case or patient problem". Everything else is under "More options (optional)" |
| Profession, Letter type (default Auto-detect), Specialist, Care setting, Difficulty, recipient optional; Setting not mandatory | Done. Auto choices are decided from your sentence and shown with the reasons (for example "Routine referral, because your description mentions referred"); a low-confidence choice says so |
| Care setting label | "Care setting - where the candidate/writer is working. For example GP clinic or hospital ward. It is not the recipient specialist's workplace." |
| One action instead of Create Job then Run | One **Generate Case Notes** button. The job is created and run for you; queue, status and retries are handled behind the scenes (up to two automatic retries of a failed step, then the exact error and a Try again button) |
| Complete case notes, writing task, recipient block and model answer, each editable independently | The draft holds all four. A new **Edit directly** section has four independent editors (Writing task, Recipient block, Case notes, Model answer); each saves as its own new draft version, and the AI scoped edit stays beside them |
| Independent QA, scoped edits and re-review, separate print-ready PDFs | Unchanged: review centre, scoped edit, then the Case Notes and Model Answer PDFs of an **approved** version (a draft never leaves the Command Centre, by design) |

### 03 Speaking / Card factory

| Your requirement | What exists now |
| --- | --- |
| Required: short description; profession with a default | "Describe the patient problem"; profession defaults to the first on the list (a setting) |
| Card type and setting as easy choices, optional | Card type: Auto (suggested from your description) or a list. Setting: Auto, quick choices (a setting) or Other. Setting describes where the role-play takes place |
| Advanced options collapsed | Difficulty, persona, communication challenge, objectives, clinical core, title, how many, spend cap and second approval are collapsed |
| One-click Generate: both cards, persona, disclosable facts, conditional response rules | One **Generate Candidate and Interlocutor cards** button; the scenario record holds the candidate card, the interlocutor card, the persona, the hidden facts with their disclosure rules and the behaviour rules |
| Editable card text, separate PDFs, official layout principles without proprietary artwork | The scenario editor and the Candidate card, Interlocutor card and pack PDFs of an approved version (exam-style layout built on 16 Nov) |
| After review: live voice, a real spoken test, approve and publish without a developer | Unchanged and still on the Test this card and Publish tabs (assign a voice, real-audio test, approve, publish to mocks and the Live Virtual Patient) |

### 04 Configuration / Acceptance

| Your requirement | What exists now |
| --- | --- |
| A. Verify provider keys and capability probes, allowed providers, protective spend cap | The checklist shows, per factory, whether a preferred provider has a key, whether it is allowed, whether the model was live-probed, the daily limit and today's spend. **Fix setup** (Super Admin) allows the providers that already hold a key and sets a protective daily limit when none is set |
| Create and activate usable bundles, independent reviewer policies, approved rulebook references | **Fix setup** creates the factory bundle (provider, model, owner guidance, **reviewer policy on two providers when two keys exist**, the rulebook version the platform reports) and activates the agent. The checklist also proves the rulebook can ground the calls |
| Turn on generation / review / paid-Writing controls only with Super Admin authorisation; keep live marking unchanged | The three switches are changed only by a Super Admin, with a reason, in the audit log. Candidate marking, the live Writing Assessment and the live Speaking runtime are not touched |
| Replace unexplained PLANNED / disabled with a single Readiness / Fix setup checklist with exact reasons | Done on the Writing Factory, Speaking Factory and Letter assessment screens. A refused Generate or Assess shows the exact reasons and the checklist |

## 3. The six mandatory demonstration tests

All six are **NOT YET TESTED**. What to do, and what to look for:

| # | Test | How | Status |
| --- | --- | --- | --- |
| 01 | Multi-image paper letter | Letter assessment > Upload Candidate Letter > choose 3 JPG/PNG photos > reorder, rotate, preview > Read the letter. Look for: no file-type refusal, every page read, printed booklet lines listed as removed, text correctable | NOT YET TESTED |
| 02 | Letter alone, auto-detect | Upload the letter only, leave Auto. Look for: a suggested letter type with confidence, the "Letter-only" banner, levels (no /500), Content "not assessed" | NOT YET TESTED |
| 03 | Letter with notes | Upload the case-notes file too (task and notes fill in), Assess. Look for: the full result, six criteria, evidence, the correction PDF with [n] marks | NOT YET TESTED |
| 04 | One-line Writing generation | Writing Factory > Generate: type the eczema sentence, **Generate Case Notes**, no Setting. Look for: progress stages, a draft with case notes, task, recipient and model answer; validate, review, approve, export both PDFs | NOT YET TESTED |
| 05 | One-line Speaking generation | Speaking Factory > Generate: type the anxious-patient sentence, **Generate**. Look for: both cards, persona, facts; review, approve, export both PDFs, then Test this card with real voice | NOT YET TESTED |
| 06 | Review, publishing and mobile | Run a Standard review (needs two providers), see the findings, revise, re-review, approve, publish; repeat the upload from a phone. Look for: no candidate credit used | NOT YET TESTED |

Before any of them: open the factory screen and, as a Super Admin, press **Fix setup** (after adding the provider keys on AI Providers).

## 4. The required handover

| Item | Status |
| --- | --- |
| Short screen-recorded demo | NOT DONE. It needs your provider keys and a live session; nothing paid has been run. Record it during tests 01 to 06 |
| One-page click-by-click admin flowchart | DONE: `08-FACTORIES-SIMPLIFIED-FLOW-2026-11-17.html` |
| Real example PDFs (case notes, model answer, assessment report, candidate card, interlocutor card) | NOT DONE. They are produced from real generations, which spend money; the exports exist and work only on approved versions |
| Written test status per item | This document: every item NOT YET TESTED, none FAIL |

## 5. What only you can do

1. Add the API keys (AI Providers) for at least one preferred provider; two different providers let Standard and Deep reviews run.
2. As a Super Admin press **Fix setup** on each factory screen (it asks for a reason and shows what it will use first).
3. Run the live capability probe once on AI Providers (it costs a few cents).
4. Run tests 01 to 06 and tell me the first failure, with its screenshot.

## 6. Decisions I made, for you to overrule

1. **No OET score without case notes.** A letter-only assessment gives quality levels, not marks, because Content cannot be judged without the notes. A model call that rates quality on a 1 to 5 scale is used, not the website grader.
2. **Reading a photo is a paid, ledgered call** that follows the model-review switch, the Writing paid-calls switch and the daily limit, like every other Command Centre spend (estimated at 0.01 USD per page, a setting).
3. **HEIC** is converted in the browser when the browser can open it (Safari, iPhone); otherwise the original is sent and read by the handwriting reader (the OCR fallback cannot read HEIC).
4. **PDF export stays approved-only** (the specification's rule), so there are no "draft PDFs".
5. **Fix setup chooses providers from a list you control** (`aicc.setup.preferred_providers`, default anthropic, openai, gemini-text) and puts no extended thinking in a new bundle unless you set an effort.

## 7. New settings (Admin > Settings > All backend tunables)

`aicc.wr.letter_max_pages`, `aicc.wr.letter_max_file_mb`, `aicc.wr.letter_read_timeout_seconds`, `aicc.wr.letter_read_estimated_usd_per_page`,
`aicc.wr.detect_high_confidence`, `aicc.wr.detect_medium_confidence`, `aicc.wr.letter_only_max_findings`, `aicc.speaking.professions`,
`aicc.speaking.setting_options`, `aicc.speaking.idea_max_chars`, `aicc.setup.preferred_providers`, `aicc.setup.default_effort`, `aicc.setup.protective_daily_cap_usd`.

## 8. Known limits

- Reordering pages after reading does not re-read them; press Read to rebuild the text in the new order. A rotate discards that page's reading.
- A multi-page PDF is one card and is read as a whole (a PDF with a real text layer is read for free; one whose pages are scans is read as a scan, which is a paid read). Per-page thumbnails, reorder and rotate are for photos; upload scanned pages as photos when you need them.
- Editing the case notes by hand does not remap the model answer's source references; the validators flag any that break.
- Switching to another tab of the Writing Factory keeps what you typed and uploaded (the sections stay loaded once opened), but reloading the browser page clears it.
- The real-audio card test, review and approval remain human steps by design.
