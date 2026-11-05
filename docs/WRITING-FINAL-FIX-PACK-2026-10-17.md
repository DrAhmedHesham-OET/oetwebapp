# Writing & Speaking Candidate Experience — Final Fix Pack (owner, 17 Oct 2026)

Source: owner PDF "OET Final Fix Pack Updated (No AI Writing)" — a five-page fix pack plus a mandatory addendum
("No AI terminology anywhere in candidate-facing Writing"). Nothing here changes how grading technically runs.

**Status:** implemented in code and shipped through the normal pipeline. **Not tested — owner QA.** The test matrix in
section 6 is intentionally blank: no profession has been verified end to end by this change.

## 1. P0 — model answers inside case-note PDFs

**Incident:** the Pharmacy case "Alistair Monroe" showed a complete sample letter (to Mrs Margaret Bathurst) on page 4 of the
candidate's question-paper viewer during Reading Time.

**Root cause:** the candidate viewer downloads the stored stimulus PDF (`WritingScenario.StimulusPdfMediaAssetId`) in full from
`/v1/media/{id}/content`. When an admin uploaded a source PDF that still carried its model-answer page, every candidate got it.
The same PDF text was also extracted into the stored case-note rows (read by the candidate DTO and by the grader).

**Fix (server-side, so hiding a page in the viewer is not what protects anyone):**

| Layer | Change |
| --- | --- |
| Detector | `WritingCaseNoteAnswerGuard` classifies each PDF page: explicit "model answer / sample letter / marking notes" markers, or a finished letter shape (salutation + sign-off, or letter prose). A page is **withheld** only when an EARLIER page carries the task wording; answer-like pages that also carry task wording, or have no task page before them, are flagged **needs review** and are not removed. |
| Download | `/v1/media/{id}/content` (`MediaEndpoints`) serves every non-admin a rebuilt PDF without the withheld pages (`WritingCaseNotePdfService`, PdfPig merger). The rebuilt file is re-read before use (page count, no answer-like page left). If it cannot be built safely the endpoint answers 409 "being updated" and **never** falls back to the original. Admins keep the original so they can repair it. Applies to Writing stimulus PDFs and to Writing `ContentPaper` case-notes / question-paper assets. |
| Stored notes | `WritingScenarioService.ToView` (candidate DTO) and `WritingAssessmentPreflightService` (grader snapshot) drop a pasted letter block (salutation to sign-off). `WritingTaskCaseNotesService.ExtractFromStimulusPdfAsync` extracts from the answer-free copy. |
| Device caches | `public/sw.js` bumped to `oet-v10` (purges every old cached body) and the exam-media bypass was un-anchored: it was `^/v1/...` but the browser calls `/api/backend/v1/...`, so case-note PDFs had been kept in Cache Storage. Responses were already `private, no-store`. |
| Free Writing Mock / Paper-Based | Same scenarios, same endpoint, so covered. |

**Evidence tool:** Admin > Writing > Tasks > **Case-note audit** has a new section "Answer-key exposure scan" (button "Run the scan").
Per task: id, profession, status, PDF asset id, size, file fingerprint (first 16 hex of SHA-256 = the PDF "version"), page count,
per-page verdict and reason, and any letter pasted into the stored notes (with a "Remove leaked lines" button). Verdicts:
`clean`, `answer_pages_withheld`, `needs_review`, `cannot_clean`, `no_text_layer` (a scan with no reading yet), `unread_pages`
(some pages have no text and no reading yet), `no_pdf`, `file_missing`, `scan_failed`. Run it for scope **All tasks**, save the page as the case-note inventory for the
developer response, then act on anything that is not `clean`. It calls no AI provider and runs only on a click.

**Scanned PDFs (owner decision, 5 Nov 2026):** Mistral OCR reads a task PDF that has image-only pages once, on the admin side
(`WritingCaseNoteReadingService`, ai-worker `WritingCaseNoteReadingWorker`, table `WritingCaseNoteReadings`, feature code
`ocr.content.pdf_fallback`), and the guard classifies those pages from the stored text. It is paid per page, which the owner
accepted as an exception to the Writing $0 rule for this purpose only. No candidate request ever starts or waits for a reading: the
candidate path only looks up the stored row, and a database problem there means "no reading", never a refusal. Settings: Admin >
Settings > All backend tunables, Writing, "Read scanned case-note PDFs with OCR" and the three settings after it. "Read scan
again" on the audit row asks for a new reading of one PDF (audited, `writing.case_notes.scan_read`). OCR text can be wrong, so this
narrows the risk without removing it, and withholding still follows the same conservative rules.

**Limits (be honest about them):**
- Detection reads the PDF text layer, plus a stored OCR reading for image-only pages (next section). Until a reading exists those pages are unchecked and the audit says so.
- A heuristic can miss an unusual answer page. The audit's per-page previews exist so a person can review every flagged page.
- Rebuilt PDFs keep the page content as stored; whether text stays sharp at 50 / 100 / 200 % on mobile and desktop is for the owner to confirm.
- `/v1/media/{answerSheetId}/content` (the post-submission answer sheet) is unchanged and still readable by profession-matched learners who know its id; ids are never sent before submission. Tightening that to "owner of a released submission" is a possible follow-up.

## 2. One shared 15-minute review screen

Paper-Based already redirects to `/writing/submissions/{id}/grading` the moment its submission exists, so **both formats already use
one screen**. The countdown is `releaseAt - serverNow` (server `SubmittedAt + 15 min`), so refresh, back/forward, session resume and
Past Submissions cannot restart it. At 00:00 a letter still being processed shows "Assessment in progress" and never claims a result.
What changed is the copy:

| Place | New copy |
| --- | --- |
| Eyebrow / title / status | "Assessment" / "Your letter is being assessed" / "Status: Grading" |
| Countdown | "Time until your assessment is ready" (15:00) |
| Body | "Your letter is being assessed using our mentor-designed assessment standards. Your detailed assessment and score are expected after the 15-minute review window." (truthful: no person reviews each letter, so "by our mentors" is NOT used) |
| Saved note | "Your letter is saved in Past Submissions. You can leave this page." |
| At 00:00 | "Assessment in progress. ..." |

Remember the five allow-listed owner/test accounts are exempt from the hold (no countdown); test with an ordinary account.

## 3. Free Writing Mock (and Free Speaking Mock)

Server side already worked (free pin at start and at grading, Paper-Based included, no credit taken). The gaps were all front-end:

- **Unused sample:** the card now opens the Computer-Based / Paper-Based choice (`FreeWritingFormatDialog`), then the existing typing workspace or the Paper start popup (`PaperStartDialog freeSample`: shows "no Writing credits are used" instead of the credit rule).
- **Already used:** an intentional "Free sample completed · View previous result" card that links to the last result; with no result to open it explains instead of being a dead button.
- **Error:** a failed lookup no longer hides the card silently: "We couldn't load your free sample" with Try again and Contact support.
- The Free Speaking card shares the launcher (same used / error states); no `AI` label remains on its score.

## 4. No AI wording

Rule is now permanent in `AGENTS.md` ("Writing candidate-facing wording"). Approved wording: "Your letter is being assessed",
"Time until your assessment is ready", "Writing Assessment Score" (Speaking: "Speaking Assessment Score"), "Try one free Writing Assessment".

Changed: Writing hub / welcome / coach / drills / analytics / phrase coach / profile setup / mock hints / legacy result page, results score
label (API `scoreLabel` + page subtitle), the dual-assessment table, onboarding tour copy, the Writing error mapper (any server message containing
"AI" now falls back to controlled copy), backend candidate-visible messages (grading failures, quota / budget / kill-switch refusals, method labels,
mock-exam provenance), the Speaking score heading and its assessment error messages, English and Arabic message files, package copy (static
catalogue, 2026 seed, checkout feature lines, iOS store description, canonical markdown) and migration `20270209090000_WritingNeutralAssessmentWording`
(removes "second quality review" from the live overlay and plan / add-on / package rows), PWA manifest and site description, and Sami (a mandatory
Writing-wording block in the learner system prompt and an updated Writing knowledge chunk).

The "Practice estimate - not an official OET result" line is removed from Writing (Paper-Based result card, results subtitle, analytics, legacy
result page) and from the Speaking v1.1 report / exam results / dual-assessment note.

**Deliberately left (owner decision needed if you want them changed):**
1. The URL path `/ai-packages` (the credits storefront; the page itself says "Assessment Packages").
2. Speaking compliance banners (`SpeakingScoreDisclaimer`, the consent banner, `SpeakingComplianceOptions`): "Estimated score, not an official OET result" is a documented hard requirement of the Speaking module (`docs/speaking/compliance.md`).
3. Privacy Policy / Terms of Service (they must disclose automated processing) and Speaking consent text about the AI patient.
4. Modules that are not Writing: the AI Conversation module, AI settings / AI usage pages, Reading and Listening helper tooltips, and the Sami chatbot's own self-description.
5. Copy an admin typed into Admin > Billing > Pricing > Packages that is not one of the known phrases, and the separate public marketing website (a different repository): scan them by eye.
6. Admin, tutor and expert screens, code identifiers, test ids and logs.

### String-scan report (source, case-insensitive whole word `AI` / "artificial intelligence")

Method: ripgrep over `app`, `components`, `lib`, `messages`, `types` excluding admin / tutor / expert, the Sami and AI-management API code and comments,
plus the backend string literals under `Services/Writing`, `Services/FreeSamples`, `Services/Billing`, `Endpoints/Writing*`, `Services/Companion`, `Contracts`.
Before: 297 candidate-reachable hits in the frontend scan. After: 260; every remaining hit in a Writing surface is an identifier (`data.ai`, `ai?.quote`,
`data-testid="ai-..."`, `/ai-packages`, `rawSource === 'ai'`, the error-mapper pattern itself) or sits in the left-deliberately list above.
Messages: `messages/en` and `messages/ar` contain no `AI` / Arabic equivalent in any Writing key; the two remaining are Sami paywall strings (`companion.json`).
Backend: no candidate-visible Writing string literal contains `AI`; the remaining literals are Speaking / Sami / admin / log text.
"second quality review" remains only in migration `20270201090000` (history) and the old-to-new mapping in `20270209090000`.
Re-run the same scan after any copy change; this is a source scan, **not** a rendered-UI or video check.

## 5. How to verify (owner)

1. Admin > Writing > Tasks > Case-note audit > "Answer-key exposure scan", scope All tasks. Expect Pharmacy "Alistair Monroe" as `answer_pages_withheld` (page 4) — or `needs_review` / `no_text_layer` if its PDF cannot be classified, in which case repair the PDF.
2. As a Pharmacy candidate open that case during Reading Time: the question paper must end before the sample letter; zoom 50 / 100 / 200 %.
3. Submit a letter in each format with an ordinary account and watch the 15:00 screen through refresh and back / forward; check Past Submissions.
4. Free sample: a fresh account (format choice, no credits taken, both formats) and an account that already used it (View previous result).

## 6. Test matrix (to be filled by the owner — all Pending)

| Profession | Answer-free PDFs | Free Writing: Computer | Free Writing: Paper | Free Speaking |
| --- | --- | --- | --- | --- |
| Medicine | Pending | Pending | Pending | Pending |
| Nursing | Pending | Pending | Pending | Pending |
| Pharmacy | Pending | Pending | Pending | Pending |
| Physiotherapy | Pending | Pending | Pending | Pending |
| Each enabled Allied Health profession | Pending | Pending | Pending | Pending |
