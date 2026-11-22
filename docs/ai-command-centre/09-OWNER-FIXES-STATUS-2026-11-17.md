# Writing and Speaking Factories: owner testing notes of 17 November 2026, status

For Dr Ahmed Hesham. This answers the brief "Factories: fix + simplify" (`OET_AI_Writing_Speaking_Factory_Fixes_English_17Nov2026.pdf`) point by point.
The repository has no test runner by your directive of 6 October 2026, so the only evidence is a hand run on the live site. On **17-18 November 2026** the
setup was activated (Fix setup, as you asked) and the demonstration tests were run by hand on production as the admin account; section 3 gives the result of each
one honestly (PASS, PASS after a fix, or NOT TESTED with the reason). Total real spend of the run: about 3.9 USD (limit 25 USD per day), every call in the ledger.
The one-page click-by-click flow is `08-FACTORIES-SIMPLIFIED-FLOW-2026-11-17.html` (open it in a browser, print it to PDF).

## 1. The short answer

The three blockers in your screenshots were two different things:

1. **A JPG was refused** because the letter uploader reused the Knowledge centre's file-type list (PDF, Word, text only). It now has its own validation by the
   real bytes of the file and accepts JPG/JPEG, PNG, HEIC/HEIF, WEBP, PDF, DOCX and TXT.
2. **"PLANNED" and "generation OFF"** are activation, not unfinished development. They are the safe shipped state (generation off, Writing paid calls off,
   model reviews off, no provider allowed, both agents PLANNED, no bundle). A new **Readiness / Fix setup** checklist on every factory screen now names the exact
   reason for every blocked item, and a Super Admin can apply the safe fixes in one click. On 17 November 2026 it was pressed for the Writing and Speaking
   Factories on your instruction (daily limit 25 USD, providers anthropic and gemini-text allowed, the three switches on).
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

Run by hand on production on 17-18 November 2026 (admin account, built-in browser). The test files were generated for the run: two JPG pages of a handwriting-style
referral letter (with two planted grammar errors), and the same letter and its case notes as .txt files. Nothing was saved on any candidate record.

| # | Test | Result | What was seen |
| --- | --- | --- | --- |
| 01 | Multi-image paper letter | **PASS with limits** | Two JPG pages were accepted (the file-type refusal is gone); thumbnails, move, rotate, remove and preview controls showed; the pages were read one at a time (86 and 76 words). A first attempt with a **typed-looking** image had every line removed as printed booklet text, which is the booklet filter working as designed (typed text looks printed); the handwriting-style image read correctly. Words clipped by the edge of my test image were reported "cut_off" instead of being invented. NOT TESTED: real handwriting photos, HEIC, a 3+ page letter, drag reorder |
| 02 | Letter alone, auto-detect | **PASS** | Suggested "Routine referral, high confidence (78%)", correct; the "Letter-only assessment" banner; levels only, Content "Not assessed", **no /500 score**; both planted errors ("He have tried", "No signs of infection was noted") found with exact quotes and corrections; Word, PDF and JSON reports download |
| 03 | Letter with notes | **PASS after a fix** | The first run **failed**: the admin account was asked for learner credits ("Not enough credits ... 2 credits"). Fixed in `47feae24b` (a server-only flag skips only the learner credit debit for an admin test). Re-run: 460 / 500 (grade A), six criteria, secondary review "reviewed", case-note coverage listed, six numbered corrections; PDF (92 KB), Word and JSON downloaded. The report was checked as Word text, not as a printed PDF page |
| 04 | One-line Writing generation | **PASS after fixes** | First run produced a draft **blocked** by layout false positives (every generated letter failed the layout rules): fixed in `3444ba1fc`. Re-run on a different idea (discharge after atrial fibrillation, no Setting): letter type auto-chosen (Discharge, 67%), profession auto-chosen (Medicine), all five stages done for about 1.05 USD, a draft with 42 case notes, task, recipient block and 198-word model answer, validators 0 critical / 0 high / 0 medium / 0 low, evidence map with no missing essential line. An independent Light review then returned a real finding set (0 critical, 1 high, 4 medium, 5 low; for example the rhythm at discharge was left out) |
| 05 | One-line Speaking generation | **PASS** | Idea typed, everything else Auto: profession, card type (Reluctant patient) and setting (Outpatient clinic) chosen with the reasons shown; both cards, persona, four hidden facts with triggers and six conditional response rules for about 0.15 USD; validators "no blocking issues", every task has a prompt. A Light review returned 0 critical, 0 high, 4 medium, 6 low (for example one response rule had no trigger). **NOT TESTED: the real-voice card test** (it needs a microphone and a live session) |
| 06 | Review, publishing and mobile | **PARTLY DONE** | Review: run twice (Light, one provider) and findings shown. Mobile: 375 px wide, no sideways scroll on the Generate and Assess screens. **Not done on purpose:** approve, staging, publication and PDF export of an approved version, because approval is your clinical sign-off and nothing here may be published without it. Standard review (two providers) was not run: only one provider holds a key |

Another fix made during the run (`53a968e2b`): the platform rulebook puts the **address block first, then the date**; generated letters and their Word export put the date first. Two small interface fixes in `47feae24b`: a stale "No text could be read" or "Queued" notice no longer stays after the pages change.

Before any of them: open the factory screen and, as a Super Admin, press **Fix setup** (after adding the provider keys on AI Providers).

## 4. The required handover

| Item | Status |
| --- | --- |
| Short screen-recorded demo | NOT DONE. A screen recording cannot be made from the tools used for the run; the steps are in section 3 and the flow page |
| One-page click-by-click admin flowchart | DONE: `08-FACTORIES-SIMPLIFIED-FLOW-2026-11-17.html` |
| Real example PDFs (case notes, model answer, assessment report, candidate card, interlocutor card) | PARTLY DONE. A real assessment report (Word, PDF, JSON) was produced and downloaded, but not saved into the repository. The case-notes, model-answer and card PDFs exist only for an approved version, and nothing was approved |
| Written test status per item | This document, section 3 |

## 5. What only you can do

1. Read the Writing draft ("Discharge after first episode of atrial fibrillation") and the Speaking scenario ("Breathlessness on exertion"), resolve or dismiss their review findings, and approve or reject them (approval is your clinical sign-off; Super Admin only). Then the PDFs can be exported.
2. Add a second provider key (for example Gemini) so a Standard review (three reviewers, two providers) can run.
3. Run the live capability probe once on AI Providers (it costs a few cents).
4. Try one **real handwriting photo** and one **real-voice card test**; neither can be done from here.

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

## 7A. Follow-up of 22 November 2026 (brief sent again: "implement 100%, leave nothing behind")

Nothing in sections 1 to 7 was undone. The gaps that were still open, and what was done about each:

| Gap | What was done |
| --- | --- |
| Tests 04 and 05 say "review and export both PDFs", but a draft could not be printed until you approved it, so you could not see the PDFs before signing off | **Review copy.** The Case Notes PDF and Model Answer PDF buttons now sit on the Writing draft itself (Writing Factory > open the task > Export), and the Candidate Card PDF and Interlocutor Card PDF buttons on the Speaking scenario (Speaking Factory > Cards and checks); the Library tab uses the same buttons. For a version that is not approved the file is a **review copy**: a diagonal DRAFT - NOT APPROVED mark, a red banner on every page, a footer that says it is not approved, and a file name ending `-REVIEW-COPY-NOT-APPROVED`. Once a Super Admin approves, the same buttons give the clean print-ready file with the approval printed in the footer. Staging, publication and every other export format (Word, JSON, Markdown, website data) still need a recorded approval, and each download is audited (`export.teaching_pdf_review_copy`). This reverses decision 4 of section 6 for the two exam-style PDFs only; you may overrule it |
| "Verify provider keys and live model capability probes" | The probe was run on the Anthropic API on 22 Nov (a few cents). It exposed **two defects**, both fixed: the AI Providers page crashed after every successful probe (the probe answers `status`, `detail` and a list of effort levels while the screen read `probeStatus`, `probeDetail` and a comma list), and the Readiness checklist treated a `partial` probe as "never probed" although the Anthropic API cannot show JSON mode by design (the Command Centre never asks it for JSON mode). A partial result now counts when the model answered |
| Real example PDFs for the handover | They can now be produced from the two drafts in the library without approving anything; see the demonstration results below |

**Test 01 repeated on 22 Nov with three pages: PASS with limits.** Two JPEG pages and one PNG that was stored sideways (as a phone often saves it) were chosen out of order (3, 1, 2), put in reading order with the arrows, and the sideways page was turned with Rotate left; the thumbnails then showed all three upright. Read: 55, 73 and 46 words, in the right order, and 8 printed answer-booklet lines (the header lines of my test pages) were recognised, removed and listed. No file-type refusal. The text stayed in one editable box. Cost about 3 cents. The test images were drawn in the browser with a handwriting-style font, and some words at the right edge were cut by my own image (they were read as far as they showed). NOT TESTED: a real handwriting photo, HEIC, drag-and-drop reorder.

**Test 04 repeated on 22 Nov with your exact sample ("a patient with eczema being referred to a dermatologist, realistic, moderately challenging"), no Setting: PASS after one fix.** Letter type (Routine referral, 67%) and profession (Medicine) were chosen for you with the reasons shown; all five stages ran for $1.28; the draft holds 52 case notes, the task, the recipient block and a 13-sentence model answer. The validators **blocked it for one reason**: the model answer was 201 words by the platform's stricter counter (200 by the plain counter) against the hard 180 to 200 limit, and its one automatic repair did not fix it. Two changes were shipped for that (`07e8622b5`): the writer is told to aim for the middle of the band, and a repair is now told both exact counts, how many words to change and each sentence's length. **Revision loop shown on the live draft:** a scoped edit ("shorten by about six words, change no fact") previewed three changed sentences with the exact before and after text, was applied as version 2 (197 words, 0 critical, 0 high, 0 medium, 1 low), and passed code validation.

**PDFs looked at by eye (Chrome's viewer):** Writing case notes (2 pages: case notes box, writing task box, instructions), Writing model answer (letter in the platform layout: address block, date, salutation, Re: line, paragraphs, closing, then the teaching table), Speaking candidate card (1 page) and Speaking interlocutor card (3 pages, confidential banner, persona, hidden facts). All carry the review-copy marking. Found and fixed: the red banner was on page 1 only (now on every page, `07e8622b5`) and the letter type read "discharge letter" in lower case. The files were not saved into the repository.

**Test 06, review step: NOT COMPLETED, an honest failure.** A Standard review (three reviewers, two providers) of version 2 was accepted and queued at 19:14 (local) (it was not refused for lacking a second provider, so the earlier note that only one provider holds a key was wrong: `anthropic` and `gemini-text` both hold keys and both are allowed), but no reviewer call was ever made. The run was claimed and then **orphaned**: another release restarted the ai-worker while it was starting, so it shows "running" with no provider call recorded. The Command Centre stops such a run by itself after `aicc.review.stale_minutes` (120 by default) and marks the version BLOCKED. I did not change that setting. **What you do:** press **Stop review** (Review centre inbox, or "Stop this review" on the task or scenario page; added the same day, see register FX-E04), then Start review again. Before that button existed the only ways were waiting for the 120-minute timer or lowering the setting under Admin > Settings > All backend tunables. Light reviews of the other two drafts (run on 18 Nov) are in the Review centre. A review started while a release is rolling out can be lost this way; the setting is the recovery. Not tested: approval, staging, publication and the clean (approved) PDFs; mobile upload on a real phone.

**Stop review, shown live the same day (`3cdbe9f05`):** the orphaned run had already been stopped by the 120-minute timer (version 2 BLOCKED), so a fresh case was used. Version 3 (a second scoped edit) was blocked again by the same word-count rule, because the scoped edit has no repair hint (the generator does; see register FX-E03). Version 4 (a third scoped edit, 190 words) passed validation; a Light review was started, **Stop review** was pressed in the Review inbox, and the run stayed in the history as "failed, degraded, Stopped by admin: Stopped from the Review inbox" while the version went back to code validated with Start review available. Start review was then pressed again and the Light review **completed on its own: needs revision, 0 critical, 3 high, 8 medium, 4 low**, with the reviewers' quotations and suggested fixes (for example it noted that the right-hand laterality and the sick leave were left out of the infection sentence). That closes the review step of test 06 (independent findings, revision, re-review). Approval and publication remain yours. The three high findings mean this generated draft is not ready to approve as it stands. The scoped edit got the same word-count repair hint afterwards (register FX-E03). Checked once live on version 4 (192 words): "add about fifteen words to the introduction" came back as a valid preview of one changed sentence, body 192 to 196 words, with the plan saying only four words were added to keep the body inside 180 to 200. It is one case, so whether the repair or the model's own care held the band is not known; the preview was not applied.

Not done, because they cannot be done from here: the screen recording, one real handwriting photo, the real-voice card test and approving the drafts (your clinical sign-off).

## 8. Known limits

- Reordering pages after reading does not re-read them; press Read to rebuild the text in the new order. A rotate discards that page's reading.
- A multi-page PDF is one card and is read as a whole (a PDF with a real text layer is read for free; one whose pages are scans is read as a scan, which is a paid read). Per-page thumbnails, reorder and rotate are for photos; upload scanned pages as photos when you need them.
- Editing the case notes by hand does not remap the model answer's source references; the validators flag any that break.
- Switching to another tab of the Writing Factory keeps what you typed and uploaded (the sections stay loaded once opened), but reloading the browser page clears it.
- The real-audio card test, review and approval remain human steps by design.
