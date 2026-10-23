# Listening: Atlas 15 corrections and the Jahshan script downloads (23 Oct 2026)

Owner brief: "Listening Reply" (targeted corrections, PDF synchronisation, Materials update, final checks). No full-catalogue reprocessing and no new paid AI call is part of it: nothing below calls Gemini, Whisper or any other model.

Nothing here was tested by automation (owner directive 2026-10-06) and no browser or device test was run by the agent that wrote it. The evidence is the audit events named below, which the code writes when it acts.

## 1. Atlas 15 (E2 Listening Test V)

- **Part A Extract 1, "Sarah Gleason" to "Sarah Gleeson".** `ListeningScriptMaintenanceService.Corrections`, id `atlas15-patient-name-gleeson`: an exact, audited, once-only edit of the stored script text of the paper titled `Atlas ... Sample Test 15` (pattern `\bSarah\s+Gleason\b`, every match replaced, at least one required). The candidate Show Script reads that stored text on every request, so it changes at once; the per-part PDFs and the Materials files below are rendered again because the text fingerprint changed. Evidence: audit event `listening.script.corrected`, resource `{paperId}:atlas15-patient-name-gleeson`, with `Matches`, `Outcome` and before/after SHA-256. An outcome other than `applied` is logged as a warning and the correction is closed, so check it.
- **Part A Extract 2 ends "So, what I'll ask you to do now".** Nothing is added by code. `GET /v1/admin/listening/integrity/script-tail?atlas=15` (button "Check where Atlas 15 recordings end") compares the stored script of every section with the independent reading of the same audio that is already kept (`listening.whisper.piece_text`, the final ~30-second piece) and reports whether that reading hears words after the script ends. It reads audit events only: no audio is opened or sent anywhere. Words it lists are a lead, not a correction; a person must listen to the last seconds before anything is added, and only then is an exact correction added to `Corrections`. If the recording genuinely ends there, the script stays as it is.

## 2. The 20 E2 PDFs

`GET /v1/admin/listening/integrity/script-export?from=11&to=15` (button "Download E2 transcripts (ZIP)") renders them from the stored text, so they carry the corrected name: one complete script and Part A, B and C per test, 20 files. Only a test whose text changed gets different content.

## 3. Materials > Listening > Jahshan > Jahshan Script (every profession)

`ListeningScriptMaterialsService` (maintenance worker step, tunable `listening.script_materials_sync_enabled`, default on; and `GET|POST /v1/admin/listening/integrity/materials-sync`, buttons "Preview Jahshan script downloads" and "Update Jahshan script downloads now").

| Atlas | Jahshan exam | Existing row it replaces |
|---|---|---|
| 10 | Practice Test 5 | `9- Practice Test 5` |
| 11-15 | E2 Listening Test I-V | `10- E2language Test I` ... `14- E2language Test V` |

- The exam's existing row is **replaced in place** (its media asset is swapped and the row is retitled "10- E2language Test I - Complete Listening Script (Atlas 11)"), so old and new never show together; the old media asset is not deleted and its id is kept in the audit event. Part A, Part B and Part C rows ("... - Part A Listening Script (Atlas 11)") are added straight after it. The folder's other rows, the audio, question papers and answer keys are not touched.
- The PDFs are the ones in the ZIP (same renderer, same stored text) and are stored as ordinary content-addressed media assets; they open through the existing `/v1/media/{id}/content` route.
- **One shared set for every profession.** `CourseContentMatrix.ResolveMaterialScope` resolves every folder under "Listening" to the shared scope, so the rows are seen by Medicine, Nursing, Physiotherapy, Pharmacy and all other professions that can open the folder; no per-profession copy exists. The report lists the professions reached and the folder's status and audience.
- A PDF is rendered again only when its stored text (or file name) changed. A row an administrator archived stays archived. Fail closed: the folder missing or duplicated, or two old rows matching one exam, means that exam is not touched and the report says why.
- Evidence: audit events `listening.materials.script_synced` (one per file, with outcome, media asset before and after, fingerprint) and `listening.materials.sync_run`.
- Rollback: archive or retitle the row in Admin > Content > Materials, or set the previous media asset id (kept in the audit event) back on the row; switch the tunable off to stop the worker step.

## 4. Unchanged and re-confirmed in code

- Show Script scope: `ListeningScriptAccessBuilder.Build` gives a separate Part A, B or C attempt only that part's sections, a full exam A + B + C, and never the whole-paper PDF to a single part. One Show Script control and one audio player are on `ListeningPostSubmitReview`.
- Approved alternative answers: `ListeningGradingService` grades with `acceptSynonyms = true` as a constant, so every authored accepted answer earns full credit regardless of the Listening policy flag; unlisted synonyms and misspellings are not accepted. The grading self-check (`POST /v1/admin/listening/integrity/grading-self-check`) is the production proof.
