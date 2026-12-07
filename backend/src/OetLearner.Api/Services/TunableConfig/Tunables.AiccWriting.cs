namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre, Writing Factory tunables (owner specification v2.1, 12 Nov 2026; owner directive 2026-10-23: every backend knob is
/// editable from the admin panel). Behaviour-changing switches ship in their safe position; money limits are dollar limits only.
/// The paid-call switches themselves (generation on/off, Writing paid calls, allowed providers, daily dollar limit) live in
/// <c>Tunables.AiCommandCentre.cs</c> and are shared by every factory.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiccWriting = "AI Command Centre: Writing Factory";

    // ── Cost control ───────────────────────────────────────────────────────

    public static readonly Tunable<double> AiccWrEstimatedCostPerItemUsd = Decimal(
        "aicc.wr.estimated_cost_per_item_usd", AreaAiccWriting, "Estimated cost of one generated Writing item (US dollars)",
        "Used for the pre-run cost estimate until at least three recent generated items give a real average from the usage ledger. One item is a fact skeleton, case notes, a model answer and a blind relevance check (four model calls, plus repairs).",
        1.5, 0, 1000, "USD");

    public static readonly Tunable<double> AiccWrItemSpendCapUsd = Decimal(
        "aicc.wr.item_spend_cap_usd", AreaAiccWriting, "Spend cap for one generated Writing item (US dollars)",
        "A generation job whose recorded provider cost reaches this many US dollars is stopped as blocked before its next paid step. 0 = no cap. A cap typed on the generation form wins for that request.",
        3, 0, 1000, "USD");

    public static readonly Tunable<int> AiccWrMaxBatchSize = Int(
        "aicc.wr.max_batch_size", AreaAiccWriting, "Largest batch of Writing items in one request",
        "How many items one generation request may ask for (1, 5, 10 and larger controlled batches). Each item is its own job with its own asset, review and cost record.",
        10, 1, 100, "items");

    public static readonly Tunable<int> AiccWrEstimateHistoryDays = Int(
        "aicc.wr.estimate_history_days", AreaAiccWriting, "Days of usage history used for the cost estimate",
        "The estimate averages the cost of Writing generation jobs recorded in the Command Centre ledger over this many days.",
        30, 1, 365, "days");

    // ── Generation behaviour ───────────────────────────────────────────────

    public static readonly Tunable<IReadOnlyList<string>> AiccWrProfessions = Csv(
        "aicc.wr.professions", AreaAiccWriting, "Professions the Writing Factory may generate for",
        "Profession names (comma separated) the generation and import forms offer. Each must be one the platform rulebooks know. Default: the twelve professions of the QA review (Medicine, Nursing, Pharmacy, Physiotherapy, Dentistry, Radiography, Dietetics, OccupationalTherapy, Optometry, Podiatry, SpeechPathology, Veterinary); add OtherAlliedHealth only if you want it. A profession whose rule pack is not released is still refused when its model answer is checked. A value saved here replaces this default.",
        "Medicine,Nursing,Pharmacy,Physiotherapy,Dentistry,Radiography,Dietetics,OccupationalTherapy,Optometry,Podiatry,SpeechPathology,Veterinary");

    // ── Clinical safety (owner brief 5 Dec 2026, W-02) ────────────────────

    public static readonly Tunable<IReadOnlyList<string>> AiccWrUrgentProblemTerms = Csv(
        "aicc.wr.urgent_problem_terms", AreaAiccWriting, "Urgent problems that must be referred quickly",
        "Words (comma separated) that name an urgent clinical problem in the case notes. When a dated case-note line records one and the letter is dated more working days later than the setting below allows, the case gets a high clinical-safety finding that blocks approval until a person records a clinician's decision and the reference. A line that says healed, previous, resolved or history of is ignored. Words joined by + must all be on the same line (ulcer+metatarsal). Default: the diabetic-foot terms of the Pellow regression.",
        "foot ulcer,foot ulceration,ulcer+foot,ulcer+toe,ulcer+heel,ulcer+metatarsal,ulcer+plantar,ulcer+sole,gangrene,critical limb ischaemia,spreading foot infection");

    public static readonly Tunable<int> AiccWrUrgentReferralMaxWorkingDays = Int(
        "aicc.wr.urgent_referral_max_working_days", AreaAiccWriting, "Working days allowed before an urgent referral",
        "The most working days (Monday to Friday) between the case-note date of an urgent problem and the letter date before the clinical-safety finding is raised. Default 1 (one working day).",
        1, 0, 60, "working days");

    public static readonly Tunable<string> AiccWrUrgentReferralReference = Text(
        "aicc.wr.urgent_referral_reference", AreaAiccWriting, "Reference quoted in the urgent-referral finding",
        "The clinical reference the finding asks a clinician to confirm. It is shown as written: the platform never adds guideline details of its own. Leave empty to quote no reference.",
        "NICE NG19 (Diabetic foot problems), recommendations 1.4.1 to 1.4.2: refer a person with an active diabetic foot problem within one working day. A clinician must confirm it applies to this case.");

    public static readonly Tunable<int> AiccWrMaxRepairCalls = Int(
        "aicc.wr.max_repair_calls", AreaAiccWriting, "Repair calls per generation step",
        "When a generation step returns something that is not valid JSON or fails the deterministic checks, the model is asked once to repair it. This is the most repair calls one step may make. 0 = never repair (the step fails instead). There is never an unbounded loop.",
        1, 0, 2, "calls");

    public static readonly Tunable<int> AiccWrExamplesPerGeneration = Int(
        "aicc.wr.examples_per_generation", AreaAiccWriting, "Approved examples shown to the generator",
        "How many approved before/after examples for the same profession and letter type are retrieved and shown to the model as style guidance. Their identifiers are recorded on the asset. An example is guidance only; it is never a rule. 0 = none.",
        3, 0, 8, "examples");

    public static readonly Tunable<bool> AiccWrReferenceTasksEnabled = Bool(
        "aicc.wr.reference_tasks_enabled", AreaAiccWriting, "Show the generator a published task as a layout reference",
        "On (the default) = when case notes are generated, the case notes of published platform Writing tasks of the same profession (the same letter type first) are shown to the model as a reference for structure, density, note style and chronology only. The model is told to write original content and never to copy sentences, names or facts. A task's model answer is never shown. Off = no reference is shown. No extra model call is made either way.",
        true);

    public static readonly Tunable<int> AiccWrReferenceTasksCount = Int(
        "aicc.wr.reference_tasks_count", AreaAiccWriting, "Published tasks shown as a layout reference",
        "How many published tasks of the same profession are shown to the case-notes generator as a layout reference. Default 1, valid range 0 to 3. 0 = none.",
        1, 0, 3, "tasks");

    public static readonly Tunable<int> AiccWrReferenceTaskMaxChars = Int(
        "aicc.wr.reference_task_max_chars", AreaAiccWriting, "Longest reference task shown to the generator",
        "The case notes of each reference task are cut to this many characters before they reach the model. Default 6000, valid range 1000 to 20000.",
        6000, 1000, 20000, "characters");

    public static readonly Tunable<bool> AiccWrBlindRelevanceEnabled = Bool(
        "aicc.wr.blind_relevance_enabled", AreaAiccWriting, "Run the blind relevance check during generation",
        "A second model call labels each case-note line essential, supporting, background or irrelevant without seeing the author's labels; disagreements are flagged for a person. On (the shipped default) = the check runs as part of generation and uses the model review switch. Off = it is skipped and the report says so.",
        true);

    public static readonly Tunable<bool> AiccWrRequireSecondApproval = Bool(
        "aicc.wr.require_second_approval", AreaAiccWriting, "New Writing Factory assets need two approvals",
        "On = every new asset the Writing Factory creates needs two different Super Admin approvals before it can be staged or published (spec feature F22). Off (the shipped default) = one approval.",
        false);

    // ── Word count convention (shared with candidate grading) ──────────────

    public static readonly Tunable<int> AiccWrWordMin = Int(
        "aicc.wr.word_min", AreaAiccWriting, "Model answer body: lowest word count",
        "The platform convention counts the LETTER BODY only (introduction to closure; not the date, address, salutation, Re: line or sign-off) with the same whitespace rule candidate grading uses. A model answer body below this count is flagged.",
        180, 100, 400, "words");

    public static readonly Tunable<int> AiccWrWordMax = Int(
        "aicc.wr.word_max", AreaAiccWriting, "Model answer body: highest word count",
        "A model answer body above this count is flagged. The platform target is 180 to 200 words.",
        200, 100, 400, "words");

    public static readonly Tunable<int> AiccWrWordHardTolerance = Int(
        "aicc.wr.word_hard_tolerance", AreaAiccWriting, "Word count: how far outside the band is a blocking problem",
        "Outside the band by up to this many words is a medium finding. Further outside than this is a high finding, which blocks the version before any paid review.",
        20, 0, 200, "words");

    // ── House-style checks (generation guidance, never candidate penalties) ─

    public static readonly Tunable<int> AiccWrMaxSentenceWords = Int(
        "aicc.wr.max_sentence_words", AreaAiccWriting, "House style: longest sentence",
        "A model-answer sentence longer than this many words is flagged for splitting (low priority). Counted with the platform word-count rule.",
        30, 15, 100, "words");

    public static readonly Tunable<int> AiccWrMaxParagraphWords = Int(
        "aicc.wr.max_paragraph_words", AreaAiccWriting, "House style: longest paragraph",
        "A model-answer paragraph longer than this many words gets a low-priority note that names the guide. It is a style signal only, never an error, and never blocks a version.",
        90, 30, 400, "words");

    public static readonly Tunable<int> AiccWrIntroMaxWords = Int(
        "aicc.wr.intro_max_words", AreaAiccWriting, "House style: longest introduction",
        "An introduction longer than this many words gets a low-priority note that names the guide. It is a style signal only, never an error, and never blocks a version.",
        45, 20, 150, "words");

    public static readonly Tunable<IReadOnlyList<string>> AiccWrDiscouragedConnectors = Csv(
        "aicc.wr.discouraged_connectors", AreaAiccWriting, "House style: connectors to avoid",
        "Words the house style avoids as linkers in a model answer (comma separated). Default: but, so, also, hence, furthermore, moreover. Each use is a low-priority house-style comment, never a candidate penalty. 'also' is flagged only as a linker (at the start of a sentence, after a comma or in 'and also'), never as an adverb inside a clause. In addition, Additionally and To add are the approved linkers and are never flagged, even if listed here. The generator is told the same list. Empty = no check.",
        "but,so,also,hence,furthermore,moreover");

    public static readonly Tunable<IReadOnlyList<string>> AiccWrBritishSpellingPairs = Csv(
        "aicc.wr.british_spelling_pairs", AreaAiccWriting, "House style: American spellings to catch",
        "American=British pairs (comma separated, for example anemia=anaemia). A model answer that contains the American form gets a medium house-style finding naming the British form. Add or remove pairs as the owner's list grows.",
        "anemia=anaemia,anemic=anaemic,anesthesia=anaesthesia,anesthetic=anaesthetic,edema=oedema,esophagus=oesophagus,esophageal=oesophageal,estrogen=oestrogen,fetus=foetus,fetal=foetal,hemoglobin=haemoglobin,hemorrhage=haemorrhage,hematology=haematology,hematoma=haematoma,diarrhea=diarrhoea,gynecology=gynaecology,gynecologist=gynaecologist,leukemia=leukaemia,ischemia=ischaemia,ischemic=ischaemic,orthopedic=orthopaedic,pediatric=paediatric,pediatrician=paediatrician,tumor=tumour,color=colour,center=centre,behavior=behaviour,favor=favour,labor=labour,counseling=counselling,counselor=counsellor,fiber=fibre,liter=litre,meter=metre,defense=defence,recognize=recognise,organize=organise,stabilize=stabilise,hospitalize=hospitalise,immunization=immunisation,immunize=immunise,minimize=minimise,prioritize=prioritise,summarize=summarise,optimize=optimise,utilize=utilise,sulfa=sulpha,sulfate=sulphate,aluminum=aluminium,acetaminophen=paracetamol,albuterol=salbutamol,epinephrine=adrenaline,norepinephrine=noradrenaline");

    // ── Case notes ─────────────────────────────────────────────────────────

    public static readonly Tunable<int> AiccWrMinCaseNotes = Int(
        "aicc.wr.min_case_notes", AreaAiccWriting, "Fewest case-note lines",
        "A case-note set with fewer numbered lines than this is flagged: it is too thin to support a complete, realistic model answer.",
        10, 3, 60, "lines");

    public static readonly Tunable<int> AiccWrMaxCaseNotes = Int(
        "aicc.wr.max_case_notes", AreaAiccWriting, "Most case-note lines",
        "A case-note set with more numbered lines than this is flagged. Imported or generated notes above this are cut off by the importer.",
        70, 10, 200, "lines");

    public static readonly Tunable<int> AiccWrMinEssentialLines = Int(
        "aicc.wr.min_essential_lines", AreaAiccWriting, "Fewest essential case-note lines",
        "When every line is labelled, a case-note set with fewer essential lines than this is flagged: it may not carry enough clinical information for a complete model answer. The generator is also told to write at least this many.",
        3, 1, 20, "lines");

    public static readonly Tunable<double> AiccWrDuplicateRequestOverlap = Decimal(
        "aicc.wr.duplicate_request_overlap", AreaAiccWriting, "House style: how alike two requests must be to be flagged",
        "A closing request is flagged as a possible repeat of the introduction's request when they share one action (assess, manage, monitor ...) and at least this share of their content words (0.1 to 1), or when they share two actions. This is a review aid, never a candidate rule.",
        0.35, 0.1, 1, "ratio");

    // ── Import and editing ─────────────────────────────────────────────────

    public static readonly Tunable<int> AiccWrImportMaxLineChars = Int(
        "aicc.wr.import_max_line_chars", AreaAiccWriting, "Longest imported case-note line",
        "An imported or confirmed case-note line longer than this many characters is cut off (the importer warns) or refused (the confirmation).",
        600, 100, 2000, "characters");

    public static readonly Tunable<int> AiccWrEditMaxTargets = Int(
        "aicc.wr.edit_max_targets", AreaAiccWriting, "Most sentences one scoped edit may change",
        "A scoped edit that targets more sentences than this is refused as unusable, so a vague instruction cannot rewrite the whole answer.",
        10, 1, 30, "sentences");

    public static readonly Tunable<int> AiccWrEditMaxNewSentences = Int(
        "aicc.wr.edit_max_new_sentences", AreaAiccWriting, "Most sentences one scoped edit may add",
        "An edit that inserts more new sentences than this is refused.",
        3, 1, 10, "sentences");

    public static readonly Tunable<int> AiccWrMaxSentenceChars = Int(
        "aicc.wr.max_sentence_chars", AreaAiccWriting, "Longest sentence an edit may write",
        "New or replacement wording in a scoped edit longer than this many characters is refused.",
        600, 100, 2000, "characters");

    public static readonly Tunable<int> AiccWrBriefMaxChars = Int(
        "aicc.wr.brief_max_chars", AreaAiccWriting, "Longest plain-words case idea",
        "The 'Your idea in plain words' box on the generation form (for example: an advanced Medicine referral for a 55-year-old with worsening breathlessness) is cut to this many characters before it reaches a model. It guides which case is written; it never changes the output format or the rules.",
        1500, 100, 4000, "characters");

    public static readonly Tunable<int> AiccWrRequestFieldMaxChars = Int(
        "aicc.wr.request_field_max_chars", AreaAiccWriting, "Longest free-text field of a generation request",
        "Speciality, setting, patient profile, recipient, purpose and topic on the generation form are cut to this many characters before they reach a model.",
        400, 50, 2000, "characters");

    public static readonly Tunable<int> AiccWrBundleGuidanceMaxChars = Int(
        "aicc.wr.bundle_guidance_max_chars", AreaAiccWriting, "Longest release-bundle guidance shown to the generator",
        "The prompt text of the pinned release bundle is added to every generation prompt as owner guidance (preferences, never rules), cut to this many characters.",
        4000, 500, 20000, "characters");

    public static readonly Tunable<int> AiccWrEstimateMinSample = Int(
        "aicc.wr.estimate_min_sample", AreaAiccWriting, "Recent jobs needed before the estimate is measured",
        "The cost estimate uses the measured average only when at least this many recent Writing generation jobs are in the ledger; otherwise it uses the default estimate above.",
        3, 1, 50, "jobs");

    public static readonly Tunable<int> AiccWrExampleMaxChars = Int(
        "aicc.wr.example_max_chars", AreaAiccWriting, "Longest before or after text of a correction example",
        "A correction example whose before or after text is longer than this many characters is refused.",
        4000, 200, 20000, "characters");

    public static readonly Tunable<int> AiccWrImportMaxMb = Int(
        "aicc.wr.import_max_mb", AreaAiccWriting, "Largest case-note file to import",
        "A PDF, Word or text file larger than this is refused before it is read. The text is treated as untrusted data and is never obeyed.",
        10, 1, 50, "MB");

    public static readonly Tunable<int> AiccWrEditMaxInstructionChars = Int(
        "aicc.wr.edit_max_instruction_chars", AreaAiccWriting, "Longest edit instruction",
        "A scoped-edit instruction (Arabic or English) longer than this many characters is refused.",
        1500, 100, 4000, "characters");

    public static readonly Tunable<int> AiccWrRevalidateMaxRows = Int(
        "aicc.wr.revalidate_max_rows", AreaAiccWriting, "Most existing model answers read by the revalidation report",
        "The read-only revalidation report of existing approved model answers reads at most this many rows in one run and says so when it stopped early. It never changes or invalidates an answer.",
        5000, 100, 20000, "rows");

    // ── Assess a candidate letter (admin letter test) ───────────────────────

    public static readonly Tunable<int> AiccWrAssessPollSeconds = Int(
        "aicc.wr.assess_poll_seconds", AreaAiccWriting, "How often the letter-assessment worker looks for a queued test",
        "An administrator's letter test is queued and run by the background worker, which checks for new tests this often. A smaller number starts a test sooner and costs one tiny database read per check.",
        10, 2, 300, "seconds");

    public static readonly Tunable<int> AiccWrAssessMaxInputChars = Int(
        "aicc.wr.assess_max_input_chars", AreaAiccWriting, "Largest letter test (task, case notes and letter together)",
        "A letter test whose task, case notes and letter together are longer than this many characters is refused before anything is queued. The letter itself is also limited to the 400-word OET ceiling.",
        20000, 2000, 100000, "characters");

    public static readonly Tunable<int> AiccWrAssessKeepDays = Int(
        "aicc.wr.assess_keep_days", AreaAiccWriting, "How long a finished letter test is kept",
        "A finished letter test (the pasted letter, the case notes and the result) is deleted automatically after this many days. An administrator can also delete one at any time. Nothing about it is ever stored on a candidate's record.",
        30, 1, 365, "days");

    // ── Letter upload (photos, PDF, Word, text) and letter-type auto-detect ─

    public static readonly Tunable<int> AiccWrLetterMaxPages = Int(
        "aicc.wr.letter_max_pages", AreaAiccWriting, "Most pages in one uploaded letter or case-note set",
        "The letter uploader reads one page (one photo, or one PDF page) at a time, so a long handwritten letter is not cut short. This is the most pages one upload may hold; it exists only to stop a runaway upload, not to limit a real letter.",
        60, 1, 300, "pages");

    public static readonly Tunable<int> AiccWrLetterMaxFileMb = Int(
        "aicc.wr.letter_max_file_mb", AreaAiccWriting, "Largest single letter or case-note file",
        "A photo, PDF, Word or text file larger than this is refused before it is read. Photos are shrunk in the browser first, so a normal phone photo is far below it.",
        25, 1, 100, "MB");

    public static readonly Tunable<int> AiccWrLetterReadTimeoutSeconds = Int(
        "aicc.wr.letter_read_timeout_seconds", AreaAiccWriting, "Time one page read may take",
        "A handwriting or OCR read of one page that has not answered after this long is cancelled and reported as failed for that page only, so it can be retried without redoing the other pages.",
        180, 30, 600, "seconds");

    public static readonly Tunable<double> AiccWrLetterReadEstimatedUsdPerPage = Decimal(
        "aicc.wr.letter_read_estimated_usd_per_page", AreaAiccWriting, "Estimated cost of reading one letter page (US dollars)",
        "Each handwriting or OCR read of one page is a paid provider call and is written to the Command Centre usage ledger with this estimated cost, so the daily dollar limit sees it. The provider's own bill is the truth: check it against the ledger and adjust this figure.",
        0.01, 0, 10, "USD");

    public static readonly Tunable<double> AiccWrDetectHighConfidence = Decimal(
        "aicc.wr.detect_high_confidence", AreaAiccWriting, "Letter-type detection: confidence called high",
        "The auto-detected letter type (and profession) is labelled high confidence at or above this score (0 to 1) and medium between this and the medium threshold. A low-confidence suggestion is shown with a warning to check it.",
        0.75, 0.5, 1, "score");

    public static readonly Tunable<double> AiccWrDetectMediumConfidence = Decimal(
        "aicc.wr.detect_medium_confidence", AreaAiccWriting, "Letter-type detection: confidence called medium",
        "At or above this score (0 to 1) a detected letter type or profession is called medium confidence; below it, low.",
        0.5, 0.1, 0.9, "score");

    public static readonly Tunable<int> AiccWrLetterOnlyMaxFindings = Int(
        "aicc.wr.letter_only_max_findings", AreaAiccWriting, "Most corrections in a letter-only assessment",
        "A letter-only assessment (no case notes) lists at most this many corrections, most serious first. The rest are counted but not listed.",
        40, 5, 200, "corrections");

    // ── Assess a candidate letter: cost shown before the click, shortest letter, second reader ──

    public static readonly Tunable<double> AiccWrReadPageEstimateUsd = Decimal(
        "aicc.wr.read_page_estimate_usd", AreaAiccWriting, "Estimated cost of one page read, shown before the click (US dollars)",
        "Shown beside Read page, and beside Try the second reader, when no history exists: the Command Centre ledger holds no page read with a provider-measured cost yet. Default 0.02, range 0 to 10. It is only a notice; the ledger and the provider's bill are the truth.",
        0.02, 0, 10, "USD");

    public static readonly Tunable<double> AiccWrAssessLetterOnlyEstimateUsd = Decimal(
        "aicc.wr.assess_letter_only_estimate_usd", AreaAiccWriting, "Estimated cost of a letter-only assessment, shown before the click (US dollars)",
        "Shown beside Assess when no history exists: the Command Centre ledger holds no letter-only assessment call yet. Once it does, the average of the last 20 calls is shown instead. Default 0.05, range 0 to 50.",
        0.05, 0, 50, "USD");

    public static readonly Tunable<double> AiccWrAssessFullEstimateUsd = Decimal(
        "aicc.wr.assess_full_estimate_usd", AreaAiccWriting, "Estimated cost of a full assessment, shown before the click (US dollars)",
        "Shown beside Assess when no history exists, and written to the Command Centre ledger as the estimated cost of each full assessment so the daily dollar limit sees it. The measured cost of a run is the sum of its AI usage rows and is shown on the result when those rows can be identified. Default 0.40, range 0 to 50.",
        0.40, 0, 50, "USD");

    public static readonly Tunable<int> AiccWrAssessMinWords = Int(
        "aicc.wr.assess_min_words", AreaAiccWriting, "Shortest letter that is assessed",
        "A letter with fewer words than this is refused before anything is queued or charged (an empty or failed page read is the usual cause). Default 30, range 1 to 150.",
        30, 1, 150, "words");

    public static readonly Tunable<bool> AiccWrReadFallbackRequiresConfirm = Bool(
        "aicc.wr.read_fallback_requires_confirm", AreaAiccWriting, "Ask before the second reader reads a page",
        "On (the default): when the first reader returns nothing for a page, the page is reported as failed with its reason and the administrator chooses Try the second reader, which is a second paid read. Off: the second reader runs automatically, as before. Default on.",
        true);

    public static readonly Tunable<bool> AiccWrCaseNotesLayoutGate = Bool(
        "aicc.wr.case_notes_layout_gate", AreaAiccWriting, "Block publishing a task whose case notes do not lay out",
        "On (the default, owner acceptance brief 7 Dec 2026): a Writing task cannot be published while its candidate case-notes sheet needs a third A4 page at the smallest readable size (9 pt), or leaves a nearly empty final page (see 'Fullest a final case-notes page must be'). The publish plan lists the problem so the notes can be edited. Off: the sheet is printed as before and publishing is not blocked.",
        true);

    public static readonly Tunable<int> AiccWrCaseNotesMinLastPageFill = Int(
        "aicc.wr.case_notes_min_last_page_fill", AreaAiccWriting, "Fullest a final case-notes page must be",
        "When the candidate case-notes sheet runs onto a second page, that page must be at least this full (percent of the printable height) at one of the readable sizes (10.5 to 9 pt); otherwise it is a nearly empty final page and, while the layout check is on, the task cannot be published. Default 25 percent; range 0 to 90; 0 = never treat a second page as nearly empty.",
        25, 0, 90, "percent");

    // ── Publish an approved version as a learner Writing Task ──

    public static readonly Tunable<bool> AiccWrSignOffFromFactory = Bool(
        "aicc.wr.signoff_from_factory", AreaAiccWriting, "Record the website sign-off from the Writing Factory",
        "On (the default): a Super Admin can record the website's editorial sign-off of a prepared task's Model Answer from the Factory version's own evidence (the human approval, a passed independent review that was not degraded, and the exact hashes), after an explicit confirmation. Off: the sign-off can only be made in the Model Answer register. It never switches off the website's own sign-off requirement.",
        true);
}
