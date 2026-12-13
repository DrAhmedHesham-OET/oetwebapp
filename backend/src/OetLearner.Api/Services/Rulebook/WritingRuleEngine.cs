using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.Rulebook;

/// <summary>
/// Deterministic Writing detectors keyed by each rule's CheckId (rulebook
/// JSON rules) plus an always-on BUILTIN battery. This is the sole runtime
/// engine (the TypeScript engine was retired); it is shared by the Model
/// Answer generator, the independent Model Answer validator
/// (<see cref="WritingLintInput.IsModelAnswer"/> = true, stricter canonical
/// house style) and the candidate grader (IsModelAnswer = false, professional
/// alternatives accepted). Owner Revision 7-8 detectors live in
/// WritingRuleEngine.Rev8.cs; the Senior Assessor Release Audit (16 Sep 2026)
/// Model-Answer-only detectors live in WritingRuleEngine.SeniorAuditG1..G7.cs;
/// the cross-model audit (17 Sep 2026, OA6) detectors live in
/// WritingRuleEngine.CrossModelAudit.cs.
/// Regression coverage: Rulebook/WritingRuleEngineTests.cs,
/// Rulebook/WritingRev8*Tests.cs, Writing/WritingSeniorAuditG*RegressionTests.cs and
/// Writing/WritingCrossModelAuditRegressionTests.cs.
/// </summary>
public sealed partial class WritingRuleEngine(IRulebookLoader loader, ILogger<WritingRuleEngine>? logger = null)
{
    private static readonly HashSet<string> SupportedCheckIdSet = new(StringComparer.Ordinal)
    {
        "address_punctuation",
        "address_slash_separator",
        "age_not_duplicated_in_intro",
        "ago_requires_past_simple",
        "background_paragraph_placement",
        "blank_before_closing_phrase",
        "blank_line_after_re_line",
        "blank_line_between_paragraphs",
        "body_forbidden_phrase_next_visit",
        "body_forbidden_phrase_the_patient",
        "body_forbidden_phrase_yesterday",
        "body_no_todays_date",
        "body_uses_last_name_only",
        "brand_generic_duplication",
        "canonical_contact_template",
        "cancer_suspected_flagged_urgent",
        "closure_contact_offer",
        "closure_contains_management",
        "closure_mentions_consent_if_flagged",
        "closure_mentions_patient_request_if_flagged",
        "closure_mentions_review_if_required",
        "closure_request_paragraph",
        "conditions_lowercase",
        "content_requires_allergy_for_atopic",
        "content_requires_smoking_drinking",
        "date_blank_line_sandwich",
        "date_format_consistent",
        "diabetes_type_words",
        "dob_age_forbidden_phrase",
        "dob_colon_format",
        "discharge_admitted_with_past_simple",
        "discharge_intro_no_identity",
        "discharge_intro_template",
        "discharge_all_investigations_listed",
        "discharge_function_missed",
        "discharge_language_unsupported",
        "discharge_omits_knownto_gp",
        "discharge_plan_present",
        "emotional_wording",
        "enclosure_results_phrase",
        "for_duration_requires_present_perfect",
        "illogical_quantity_range",
        "incomplete_clinical_construction",
        "intro_contains_purpose",
        "intro_adverbial_comma",
        "intro_opens_i_am_writing_to",
        "intro_purpose_vague",
        "intro_sentence_count",
        "judgmental_labels",
        "latin_abbreviations_translated",
        "letter_body_length",
        "letter_date_unsupported",
        "letter_paragraph_count",
        "letter_structure_order",
        "lifestyle_frequency_precision",
        "linker_avoid_words",
        "linker_comma_and_case",
        "linker_density",
        "linker_however_punctuation",
        "linker_in_addition_punctuation",
        "linker_therefore_punctuation",
        "medication_list_punctuation",
        "medication_passive_grammar",
        "min_body_paragraphs",
        "minor_naming_convention",
        "model_answer_layout",
        "no_asap_in_letter",
        "no_contractions",
        "no_date_prefix",
        "no_brackets_in_letter",
        "no_duplicated_request",
        "non_medical_no_jargon",
        "number_style_words_vs_digits",
        "numerical_values_have_units",
        "paragraph_start_patient_name",
        "patient_name_spelling",
        "patient_title_mismatch",
        "re_line_age_dob",
        "re_line_full_name",
        "re_line_dob_priority",
        "re_line_identity_unsupported",
        "recipient_name_mismatch",
        "register_colloquial",
        "relationship_label_patient_reference",
        "respiratory_rate_unit_style",
        "result_head_noun",
        "result_noun_fragment",
        "results_comma_splice",
        "role_salutation_matches_task",
        "salutation_last_name_only",
        "salutation_re_adjacent",
        "salutation_re_same_line",
        "sentence_length_guard",
        "dangling_treatment_modifier",
        "semicolon_overuse",
        "signoff_designation_present",
        "signoff_no_invented_name",
        "since_requires_present_perfect",
        "supine_position_wording",
        "surgery_past_simple",
        "treatment_change_grammar",
        "treatment_for_not_from",
        "urgent_body_starts_today",
        "urgent_closure_phrase",
        "urgent_intro_contains_urgent",
        "urgent_token_not_repeated",
        "result_at_wording",
        "vague_clinical_object",
        "value_unit_spacing",
        "vital_sign_interpretation_unsupported",
        "visit_content_tense_basic_check",
        "visit_paragraphization_check",
        "year_not_abbreviated",
        "yours_sincerely_capitalisation",
        "yours_sincerely_vs_faithfully",
        // Senior Assessor Release Audit (16 Sep 2026, OA5) — every detector
        // below is Model Answer only (WritingRuleEngine.SeniorAuditG1..G7.cs).
        "sentence_fragment",
        "malformed_word_form",
        "malformed_today_phrase",
        "missing_possessive_name",
        "typographic_corruption",
        "age_dob_inconsistent",
        "letter_type_function_mismatch",
        "medication_frequency_conflict",
        "narrated_chronology_contradiction",
        "owner_required_fact_missing",
        "re_line_age_when_no_dob",
        "address_content_unsupported",
        // Cross-model audit (17 Sep 2026, OA6-02): Model-Answer-only id.
        "request_action_unsupported",
        // Medication-frequency source fidelity (owner directive, 9 Oct 2026): source-gated, Model Answer Critical.
        "medication_frequency_source_mismatch",
        // Completed versus planned actions (owner directive, 9 Oct 2026): Model Answer only, source-gated.
        "completed_action_unsupported",
    };

    // Severity defaults for the always-on builtin battery below. Values are
    // taken verbatim from the original (pre-canonical-switch) profession
    // rulebooks, which carried these CheckIds with real severities — kept as
    // the historical default so restoring the fallback (see Lint() below)
    // does not change any existing detector's blocking behaviour. The three
    // new global formatting/sign-off CheckIds (owner addendum, 2026-09-06)
    // are absolute layout rules and are always Critical.
    private static readonly Dictionary<string, RuleSeverity> BuiltInSeverityByCheckId = new(StringComparer.Ordinal)
    {
        ["cancer_suspected_flagged_urgent"] = RuleSeverity.Critical,
        ["content_requires_smoking_drinking"] = RuleSeverity.Critical,
        ["content_requires_allergy_for_atopic"] = RuleSeverity.Critical,
        ["letter_body_length"] = RuleSeverity.Major,
        ["letter_paragraph_count"] = RuleSeverity.Major,
        ["letter_structure_order"] = RuleSeverity.Major,
        ["salutation_re_adjacent"] = RuleSeverity.Critical,
        ["blank_line_after_re_line"] = RuleSeverity.Critical,
        ["age_not_duplicated_in_intro"] = RuleSeverity.Major,
        ["blank_line_between_paragraphs"] = RuleSeverity.Major,
        ["address_punctuation"] = RuleSeverity.Critical,
        ["date_format_consistent"] = RuleSeverity.Major,
        ["year_not_abbreviated"] = RuleSeverity.Major,
        ["no_date_prefix"] = RuleSeverity.Critical,
        ["date_blank_line_sandwich"] = RuleSeverity.Major,
        ["salutation_last_name_only"] = RuleSeverity.Critical,
        ["body_uses_last_name_only"] = RuleSeverity.Major,
        ["re_line_age_dob"] = RuleSeverity.Major,
        ["minor_naming_convention"] = RuleSeverity.Critical,
        ["yours_sincerely_vs_faithfully"] = RuleSeverity.Critical,
        ["yours_sincerely_capitalisation"] = RuleSeverity.Minor,
        ["intro_sentence_count"] = RuleSeverity.Major,
        ["intro_contains_purpose"] = RuleSeverity.Critical,
        ["urgent_intro_contains_urgent"] = RuleSeverity.Critical,
        ["discharge_intro_no_identity"] = RuleSeverity.Critical,
        ["min_body_paragraphs"] = RuleSeverity.Critical,
        ["visit_paragraphization_check"] = RuleSeverity.Critical,
        ["urgent_body_starts_today"] = RuleSeverity.Critical,
        ["body_forbidden_phrase_next_visit"] = RuleSeverity.Critical,
        ["body_no_todays_date"] = RuleSeverity.Critical,
        ["body_forbidden_phrase_yesterday"] = RuleSeverity.Major,
        ["body_forbidden_phrase_the_patient"] = RuleSeverity.Major,
        ["urgent_closure_phrase"] = RuleSeverity.Critical,
        ["urgent_token_not_repeated"] = RuleSeverity.Major,
        ["closure_mentions_review_if_required"] = RuleSeverity.Critical,
        ["enclosure_results_phrase"] = RuleSeverity.Major,
        ["closure_mentions_patient_request_if_flagged"] = RuleSeverity.Major,
        ["closure_mentions_consent_if_flagged"] = RuleSeverity.Major,
        ["blank_before_closing_phrase"] = RuleSeverity.Major,
        ["visit_content_tense_basic_check"] = RuleSeverity.Critical,
        ["since_requires_present_perfect"] = RuleSeverity.Critical,
        ["for_duration_requires_present_perfect"] = RuleSeverity.Critical,
        ["surgery_past_simple"] = RuleSeverity.Critical,
        ["ago_requires_past_simple"] = RuleSeverity.Critical,
        ["latin_abbreviations_translated"] = RuleSeverity.Critical,
        ["numerical_values_have_units"] = RuleSeverity.Critical,
        ["no_contractions"] = RuleSeverity.Critical,
        ["conditions_lowercase"] = RuleSeverity.Critical,
        ["linker_however_punctuation"] = RuleSeverity.Critical,
        ["linker_therefore_punctuation"] = RuleSeverity.Major,
        ["linker_in_addition_punctuation"] = RuleSeverity.Major,
        ["sentence_length_guard"] = RuleSeverity.Major,
        ["linker_density"] = RuleSeverity.Major,
        ["no_asap_in_letter"] = RuleSeverity.Critical,
        ["discharge_intro_template"] = RuleSeverity.Critical,
        ["discharge_omits_knownto_gp"] = RuleSeverity.Critical,
        ["discharge_admitted_with_past_simple"] = RuleSeverity.Critical,
        ["discharge_plan_present"] = RuleSeverity.Critical,
        ["discharge_all_investigations_listed"] = RuleSeverity.Critical,
        ["treatment_for_not_from"] = RuleSeverity.Critical,
        ["non_medical_no_jargon"] = RuleSeverity.Critical,
        ["no_brackets_in_letter"] = RuleSeverity.Critical,
        ["dob_age_forbidden_phrase"] = RuleSeverity.Critical,
        ["signoff_no_invented_name"] = RuleSeverity.Critical,
        ["emotional_wording"] = RuleSeverity.Major,
        ["judgmental_labels"] = RuleSeverity.Major,
        ["linker_avoid_words"] = RuleSeverity.Major,
        ["no_duplicated_request"] = RuleSeverity.Major,
        // Owner override (Addendum Rev7-8, 11 Sep 2026): descriptive/general
        // numbers as words. Now enforced (was a deliberate no-op) on the
        // count/duration/frequency contexts a regex classifies reliably —
        // never ages, dates, vitals, lab values, doses or measurements.
        ["number_style_words_vs_digits"] = RuleSeverity.Major,
        // Owner Revision 7-8 battery (WritingRuleEngine.Rev8.cs). Candidate
        // severity shown; Model Answer mode reports every finding as Critical
        // and blocks on all of them (ModelAnswerBlockingFindings).
        ["closure_contact_offer"] = RuleSeverity.Major,
        ["closure_contains_management"] = RuleSeverity.Major,
        ["dob_colon_format"] = RuleSeverity.Major,
        ["intro_opens_i_am_writing_to"] = RuleSeverity.Critical,
        ["linker_comma_and_case"] = RuleSeverity.Major,
        ["medication_list_punctuation"] = RuleSeverity.Major,
        ["medication_passive_grammar"] = RuleSeverity.Major,
        ["lifestyle_frequency_precision"] = RuleSeverity.Major,
        ["model_answer_layout"] = RuleSeverity.Critical,
        ["paragraph_start_patient_name"] = RuleSeverity.Major,
        ["register_colloquial"] = RuleSeverity.Minor,
        ["relationship_label_patient_reference"] = RuleSeverity.Major,
        ["signoff_designation_present"] = RuleSeverity.Minor,
        ["value_unit_spacing"] = RuleSeverity.Major,
        // Ultimate Final handoff (13 Sep 2026): permanent regression fixtures
        // §11.5 (false-READY Garcia) + §3.3 discharge-vs-simple-update.
        ["re_line_full_name"] = RuleSeverity.Major,
        ["discharge_language_unsupported"] = RuleSeverity.Critical,
        ["incomplete_clinical_construction"] = RuleSeverity.Major,
        // Owner Clarifications Addendum (14 Sep 2026) — OA-01..OA-15 battery.
        ["intro_purpose_vague"] = RuleSeverity.Major,
        ["closure_request_paragraph"] = RuleSeverity.Critical,
        ["treatment_change_grammar"] = RuleSeverity.Major,
        ["results_comma_splice"] = RuleSeverity.Major,
        ["diabetes_type_words"] = RuleSeverity.Major,
        ["respiratory_rate_unit_style"] = RuleSeverity.Major,
        ["illogical_quantity_range"] = RuleSeverity.Critical,
        ["vague_clinical_object"] = RuleSeverity.Major,
        ["letter_date_unsupported"] = RuleSeverity.Critical,
        ["recipient_name_mismatch"] = RuleSeverity.Critical,
        ["semicolon_overuse"] = RuleSeverity.Major,
        // Owner Clarifications Addendum TWO (14 Sep 2026) — OA2-01..OA2-20.
        // Source-fidelity and structural absolutes are Critical; grammar,
        // register and canonical house forms are Major (and are further
        // gated to Model Answer mode inside their own detectors).
        ["discharge_function_missed"] = RuleSeverity.Critical,
        ["result_noun_fragment"] = RuleSeverity.Major,
        ["supine_position_wording"] = RuleSeverity.Major,
        ["result_head_noun"] = RuleSeverity.Major,
        ["background_paragraph_placement"] = RuleSeverity.Major,
        ["vital_sign_interpretation_unsupported"] = RuleSeverity.Critical,
        ["role_salutation_matches_task"] = RuleSeverity.Critical,
        ["canonical_contact_template"] = RuleSeverity.Major,
        ["re_line_identity_unsupported"] = RuleSeverity.Critical,
        ["brand_generic_duplication"] = RuleSeverity.Major,
        // Senior Assessor Release Audit (16 Sep 2026, OA5). Model Answer only;
        // ModeSeverity reports every finding as Critical in that lane.
        ["sentence_fragment"] = RuleSeverity.Major,
        ["malformed_word_form"] = RuleSeverity.Major,
        ["malformed_today_phrase"] = RuleSeverity.Major,
        ["missing_possessive_name"] = RuleSeverity.Major,
        ["typographic_corruption"] = RuleSeverity.Major,
        ["age_dob_inconsistent"] = RuleSeverity.Critical,
        ["letter_type_function_mismatch"] = RuleSeverity.Critical,
        ["medication_frequency_conflict"] = RuleSeverity.Major,
        ["narrated_chronology_contradiction"] = RuleSeverity.Major,
        ["owner_required_fact_missing"] = RuleSeverity.Critical,
        ["re_line_age_when_no_dob"] = RuleSeverity.Major,
        ["address_content_unsupported"] = RuleSeverity.Major,
        ["request_action_unsupported"] = RuleSeverity.Critical,
        ["medication_frequency_source_mismatch"] = RuleSeverity.Critical,
        ["completed_action_unsupported"] = RuleSeverity.Critical,
    };

    public static IReadOnlySet<string> SupportedCheckIds => SupportedCheckIdSet;

    public static bool IsSupportedCheckId(string? checkId)
        => !string.IsNullOrWhiteSpace(checkId) && SupportedCheckIdSet.Contains(checkId);

    /// <summary>
    /// Default params for battery detectors that require them. Migrated
    /// verbatim from the retired R11.1 rule (FINAL MASTER 2026-08-31
    /// content): the latin detector needs its abbreviation map, which no
    /// current canonical rule carries.
    /// </summary>
    private static readonly System.Text.Json.JsonElement DefaultLatinParams =
        System.Text.Json.JsonDocument.Parse(
            // Owner list (18 Sep 2026), plus the dotted spellings the case notes actually use
            // ("p.r.n.", "b.d."). q4h/q6h/q8h/q12h are matched by shape in LatinEveryNHoursRe
            // rather than listed here, since the hour count is open-ended.
            // "od" (omni die) is genuinely both a frequency abbreviation AND optometry's oculus
            // dexter, so it stays in the map and stands down for optometry only. "os" (oculus
            // sinister) and "ou" (oculus uterque) are ONLY eye terms — never a dosing frequency —
            // so they are not frequency violations in any profession and are deliberately absent.
            """{"map":{"od":"once a day","om":"once a day","bd":"twice daily","b.d":"twice daily","bid":"twice daily","b.i.d":"twice daily","tds":"three times daily","t.d.s":"three times daily","tid":"three times daily","t.i.d":"three times daily","qds":"four times daily","q.d.s":"four times daily","qid":"four times daily","q.i.d":"four times daily","stat":"immediately","prn":"as needed","p.r.n":"as needed","nocte":"at night","mane":"in the morning"}}""").RootElement;

    public IReadOnlyList<LintFinding> Lint(WritingLintInput input)
    {
        // Root-cause fix (Writing Rule Enforcement Addendum Rev5, 10 Sep 2026):
        // callers (WritingTaskModelAnswerService, etc.) pass the raw catalogue
        // code stored on WritingScenario.LetterType (e.g. "LT-UR"), but every
        // urgent/discharge-specific detector below compares against the legacy
        // token ("urgent_referral"/"discharge"/...). Without this normalisation
        // the comparison silently fails and the entire urgent-referral battery
        // (urgent_closure_phrase, urgent_token_not_repeated, urgent_body_starts_today)
        // no-ops for any task classified with an LT-* code — the confirmed cause
        // of the live "Mr David Taylor" urgent referral (task 07d56634-dc0f-4afc-
        // 9b3d-ae1d527f1314) passing as clean despite missing "at your earliest
        // convenience" and repeating "urgent" in the closure. Normalise once,
        // here, so every current and future caller is covered regardless of
        // which token form (LT-UR, urgent_referral, URGENT, ...) it passes.
        input = input with { LetterType = WritingLetterTypeTaxonomy.ToLegacyLetterType(input.LetterType) };

        var book = loader.Load(RuleKind.Writing, input.Profession);
        var structure = ParseLetter(input.LetterText);
        // Senior Assessor Release Audit G3a (16 Sep 2026): Model Answers derive
        // minor status from the DOB at the letter date before any detector
        // reads it (no-op for candidates). Guarded like RunDetectorSafely: a
        // failure keeps the caller's minor status instead of failing Lint().
        try
        {
            input = SaG3WithDerivedMinorStatus(input, structure);
        }
        catch (Exception)
        {
            // Keep the caller-supplied minor status; the naming detectors still run.
        }
        var applicable = RulesApplicableTo(book, input.LetterType);

        var findings = new List<LintFinding>();
        var handledCheckIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in applicable)
        {
            // A checkId wired to more than one rulebook rule (legacy books pair
            // e.g. R07.6/R13.2, R08.14/R12.2) runs once, under the first rule —
            // the same letter defect must not be reported twice.
            if (!string.IsNullOrWhiteSpace(rule.CheckId) && handledCheckIds.Add(rule.CheckId!))
            {
                var det = DetectorFor(rule.CheckId!);
                if (det is not null) findings.AddRange(RunDetectorSafely(det, rule, input, structure));
            }
            if (rule.ForbiddenPatterns is { Count: > 0 })
            {
                findings.AddRange(RunForbiddenPatterns(rule, input.LetterText, input.IsModelAnswer));
            }
        }

        // Always-on baseline: any supported detector whose CheckId is not
        // already wired via a rulebook-JSON rule still runs, using the
        // BuiltInSeverityByCheckId default. Root-cause fix — the vendored
        // canonical rule records (docs/canonical-rules/README.md) carry no
        // CheckId/ForbiddenPatterns by design, which otherwise silently
        // drops this entire deterministic detector battery for every
        // canonical profession. Legacy professions are unaffected: their
        // rulebook-JSON rules already populate handledCheckIds above, so
        // this loop only fills the gap, never double-fires.
        foreach (var checkId in SupportedCheckIdSet)
        {
            if (handledCheckIds.Contains(checkId)) continue;
            var det = DetectorFor(checkId);
            if (det is null) continue;
            var builtIn = new OetRule
            {
                Id = $"BUILTIN.{checkId}",
                Title = checkId,
                CheckId = checkId,
                Enforcement = RuleEnforcement.Deterministic,
                Severity = BuiltInSeverityByCheckId.GetValueOrDefault(checkId, RuleSeverity.Major),
                Params = string.Equals(checkId, "latin_abbreviations_translated", StringComparison.Ordinal)
                    ? DefaultLatinParams
                    : null,
            };
            findings.AddRange(RunDetectorSafely(det, builtIn, input, structure));
        }

        // A candidate never sees which check crashed or with what exception: the detail goes to the
        // server log and the finding keeps a neutral sentence. A Model Answer keeps the full message.
        if (!input.IsModelAnswer) NeutraliseDetectorErrors(findings);

        return DedupeAndSort(findings);
    }

    private const string DetectorErrorRuleId = "BUILTIN.internal_detector_error";

    private void NeutraliseDetectorErrors(List<LintFinding> findings)
    {
        for (var i = 0; i < findings.Count; i++)
        {
            if (!string.Equals(findings[i].RuleId, DetectorErrorRuleId, StringComparison.Ordinal)) continue;
            logger?.LogWarning("Writing rule check failed during candidate lint: {Detail}", findings[i].Message);
            findings[i] = findings[i] with { Message = "One of the automatic checks could not be completed for this letter." };
        }
    }

    /// <summary>
    /// The check id a rulebook rule is wired to (legacy professions report the rule id, for example R03.4,
    /// not the check id), or null when the rule is unknown or carries none. Uses the cached rulebook.
    /// </summary>
    public string? CheckIdForRule(ExamProfession profession, string ruleId)
    {
        if (string.IsNullOrWhiteSpace(ruleId)) return null;
        OetRulebook book;
        try
        {
            book = loader.Load(RuleKind.Writing, profession);
        }
        catch (RulebookNotFoundException)
        {
            return null;
        }
        var checkId = book.Rules
            .FirstOrDefault(r => string.Equals(r.Id, ruleId, StringComparison.OrdinalIgnoreCase))?.CheckId;
        return string.IsNullOrWhiteSpace(checkId) ? null : checkId;
    }

    // P0 fix (Rev8 224-answer regeneration, 12 Sep 2026): every detector call
    // in the two loops above ran unguarded. A single detector throwing on
    // input it did not anticipate (a freshly AI-generated draft, unlike the
    // hand-crafted fixtures every unit test uses) killed the ENTIRE Lint()
    // call with an uncaught exception - not just for Model Answer generation
    // (observed live: every regeneration attempt failing with
    // "model_answer_generation_failed" despite the underlying AI call
    // completing normally) but for every other Lint() caller too, including
    // real candidate Submit-for-Grading, which calls the exact same method.
    // Isolate each detector: a crash becomes one visible, blocking finding
    // instead of an opaque 500 for a real candidate or a silently-abandoned
    // generation attempt. Major (not Info) so a broken detector never lets a
    // Model Answer publish unreviewed, and never crashes candidate grading.
    private static IEnumerable<LintFinding> RunDetectorSafely(Detector det, OetRule rule, WritingLintInput input, LetterStructure structure)
    {
        try
        {
            return det(rule, input, structure).ToList();
        }
        catch (Exception ex)
        {
            return
            [
                new LintFinding(
                    "BUILTIN.internal_detector_error",
                    RuleSeverity.Major,
                    $"A rule check ({rule.CheckId ?? rule.Id}) could not be completed for this text ({ex.GetType().Name}); this letter needs manual review.",
                    Quote: null)
            ];
        }
    }

    private static IReadOnlyList<LintFinding> DedupeAndSort(List<LintFinding> findings)
    {
        // Dedup
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unique = new List<LintFinding>();
        foreach (var f in findings)
        {
            var key = $"{f.RuleId}|{f.Quote}|{f.Message}";
            if (!seen.Add(key)) continue;
            unique.Add(f);
        }

        // Sort: critical > major > minor > info, then by start offset
        unique.Sort((a, b) =>
        {
            var s = SeverityRank(a.Severity).CompareTo(SeverityRank(b.Severity));
            if (s != 0) return s;
            return (a.Start ?? 0).CompareTo(b.Start ?? 0);
        });
        return unique;
    }

    // ---------------------------------------------------------------------
    // Letter parsing
    // ---------------------------------------------------------------------

    private sealed record LetterStructure(
        string[] Lines,
        int? DateIndex,
        int? SalutationIndex,
        int? ReLineIndex,
        int? YoursIndex,
        string Body,
        List<string> BodyParagraphs);

    private static LetterStructure ParseLetter(string text)
    {
        var lines = MergeDobContinuationLine(text.Replace("\r\n", "\n").Split('\n'));
        int? Find(Regex re)
        {
            for (int i = 0; i < lines.Length; i++)
                if (re.IsMatch(lines[i])) return i;
            return null;
        }

        var salutationIdx = Find(new Regex(@"^\s*Dear\b", RegexOptions.IgnoreCase));
        var reLineIdx = Find(new Regex(@"^\s*Re\s*:", RegexOptions.IgnoreCase));
        // Matches every date style the Global Formatting Addendum accepts: fully
        // written ("5 September 2026" / "September 5, 2026"), slash ("05/09/2026"),
        // and dot ("05.09.2026"). The previous pattern's first branch
        // (\d{1,2}[\/\s-]\w+) only matched "day month" with no year, so any
        // whole-line "D Month YYYY" date — the addendum's own lead example —
        // never set DateIndex, which cascaded into false "missing Date"
        // structure findings and skipped every check gated on DateIndex.
        // Confirmed as a genuine bug, not governed behavior: the "locked"
        // cross-engine parity fixture's expected output for every affected
        // case also carries the same false "missing Date" finding — it's a
        // frozen snapshot of the retired TS engine, which had this same bug,
        // not a deliberate rulebook decision (see writing-engine-parity.json).
        var dateIdx = Find(new Regex(@"^\s*(\d{1,2}\s+[A-Za-z]+\s+\d{2,4}|[A-Za-z]+\s+\d{1,2},?\s+\d{2,4}|\d{1,2}\/\d{1,2}\/\d{2,4}|\d{1,2}\.\d{1,2}\.\d{2,4})\s*$"));
        var yoursIdx = Find(new Regex(@"^\s*Yours\s+(sincerely|faithfully)\b", RegexOptions.IgnoreCase));

        var bodyParagraphs = new List<string>();
        var body = "";
        if (salutationIdx is not null && yoursIdx is not null)
        {
            var firstBody = Math.Max((reLineIdx ?? salutationIdx!.Value) + 1, salutationIdx!.Value + 1);
            var lastBody = yoursIdx.Value - 1;
            if (lastBody > firstBody)
            {
                var bodyLines = lines.Skip(firstBody).Take(lastBody - firstBody + 1);
                body = string.Join('\n', bodyLines);
                bodyParagraphs = body
                    .Split(new[] { "\n\n" }, StringSplitOptions.None)
                    .Select(p => p.Trim())
                    .Where(p => p.Length > 0)
                    .ToList();
            }
        }

        return new LetterStructure(lines, dateIdx, salutationIdx, reLineIdx, yoursIdx, body, bodyParagraphs);
    }

    // WA-07 (owner rule W-03, 1 Dec 2026): "Re: Mrs Ann Lee" with "DOB: 12/03/1950" on the next line is one
    // reference line, exactly like the comma and right-aligned layouts. Joined with one space, so every
    // character offset of the letter stays the same.
    private static readonly Regex DobContinuationLineRe = new(@"^\s*(?:DOB|D\.\s?O\.\s?B\.?|Date\s+of\s+birth)\b", RegexOptions.IgnoreCase);

    private static string[] MergeDobContinuationLine(string[] lines)
    {
        var re = Array.FindIndex(lines, l => Regex.IsMatch(l, @"^\s*Re\s*:", RegexOptions.IgnoreCase));
        if (re < 0 || re + 1 >= lines.Length || !DobContinuationLineRe.IsMatch(lines[re + 1])) return lines;
        var merged = lines.ToList();
        merged[re] = lines[re] + " " + lines[re + 1];
        merged.RemoveAt(re + 1);
        return merged.ToArray();
    }

    private static int SeverityRank(RuleSeverity s) => s switch
    {
        RuleSeverity.Critical => 0,
        RuleSeverity.Major => 1,
        RuleSeverity.Minor => 2,
        _ => 3,
    };

    // ---------------------------------------------------------------------
    // Rule filtering
    // ---------------------------------------------------------------------

    internal static List<OetRule> RulesApplicableTo(OetRulebook book, string context)
    {
        var result = new List<OetRule>();
        foreach (var r in book.Rules)
        {
            if (r.AppliesTo is null) { result.Add(r); continue; }
            var el = r.AppliesTo.Value;
            if (el.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var s = el.GetString();
                if (string.Equals(s, "all", StringComparison.OrdinalIgnoreCase)) { result.Add(r); continue; }
            }
            if (el.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                var hit = false;
                foreach (var v in el.EnumerateArray())
                {
                    if (string.Equals(v.GetString(), context, StringComparison.OrdinalIgnoreCase)) { hit = true; break; }
                }
                if (hit) result.Add(r);
            }
        }
        return result;
    }

    // ---------------------------------------------------------------------
    // Detector registry
    // ---------------------------------------------------------------------

    private delegate IEnumerable<LintFinding> Detector(OetRule rule, WritingLintInput input, LetterStructure structure);

    // Runs several detectors under ONE check id (the existing detector plus
    // the Model-Answer-only Senior Assessor Audit branches that extend it).
    private static Detector Compose(params Detector[] parts)
        => (rule, input, structure) => parts.SelectMany(part => part(rule, input, structure));

    private Detector? DetectorFor(string checkId) => checkId switch
    {
        "content_requires_smoking_drinking" => DetectSmokingDrinking,
        "content_requires_allergy_for_atopic" => DetectAllergyForAtopic,
        "letter_body_length" => DetectBodyLength,
        "letter_paragraph_count" => DetectParagraphCount,
        "min_body_paragraphs" => DetectMinBodyParagraphs,
        "letter_structure_order" => DetectStructureOrder,
        "salutation_re_adjacent" => DetectSalutationReAdjacency,
        "blank_line_after_re_line" => DetectBlankLineAfterReLine,
        "age_not_duplicated_in_intro" => DetectAgeNotDuplicatedInIntro,
        "emotional_wording" => DetectEmotionalWording,
        "judgmental_labels" => Compose(DetectJudgmentalLabels, DetectSaG5JudgmentalBehaviour),
        "linker_avoid_words" => DetectLinkerAvoidWords,
        "no_duplicated_request" => Compose(DetectNoDuplicatedRequest, DetectSaG4DuplicatedRequestParaphrase, DetectCmaDuplicatedRequestConcept),
        "number_style_words_vs_digits" => Compose(DetectNumberStyleRev8, DetectSaG2NumberStyle),
        "blank_line_between_paragraphs" => DetectBlankBetweenParagraphs,
        "no_date_prefix" => DetectNoDatePrefix,
        "date_blank_line_sandwich" => DetectDateBlankSandwich,
        "salutation_last_name_only" => DetectSalutationLastName,
        "body_forbidden_phrase_the_patient" => DetectThePatientRev8,
        "body_uses_last_name_only" => Compose(DetectFullNameRepeated, DetectSaG3AdultBareFirstName),
        "paragraph_start_patient_name" => DetectParagraphStartPatientName,
        "relationship_label_patient_reference" => DetectRelationshipLabel,
        "intro_opens_i_am_writing_to" => DetectCanonicalOpening,
        "closure_contact_offer" => DetectContactOfferClosure,
        "closure_contains_management" => DetectClosureContainsManagement,
        "medication_list_punctuation" => Compose(DetectMedicationListPunctuation, DetectSaG5MedicationListExtendedDoses, DetectSaG5StrandedFormulation),
        "medication_passive_grammar" => DetectMedicationPassiveGrammar,
        "lifestyle_frequency_precision" => DetectLifestyleFrequencyPrecision,
        "value_unit_spacing" => Compose(DetectValueUnitSpacing, DetectSaG2ValueUnitSpacing),
        "dob_colon_format" => DetectDobColonFormat,
        "register_colloquial" => Compose(DetectColloquialRegister, DetectSaG4UnidiomaticRequestWording,
            DetectSaG5EmotionalObservation, DetectSaG5NoteStyleQuery, DetectSaG5Tiredness, DetectSaG5LexicalMisuse),
        "signoff_designation_present" => Compose(DetectSignoffDesignationPresent, DetectSaG3SignoffBlockShape),
        "model_answer_layout" => DetectModelAnswerLayout,
        "linker_comma_and_case" => DetectLinkerCommaAndCase,
        "minor_naming_convention" => Compose(DetectMinorNaming, DetectSaG3MinorBodyTitledName),
        "yours_sincerely_vs_faithfully" => DetectSincerelyVsFaithfully,
        "intro_contains_purpose" => DetectIntroPurpose,
        "urgent_intro_contains_urgent" => DetectUrgentIntro,
        "discharge_intro_no_identity" => DetectDischargeNoIdentity,
        "body_forbidden_phrase_next_visit" => DetectNoOp,
        "body_forbidden_phrase_yesterday" => DetectForbidden(@"\byesterday\b", "House style: give precise timing (\"one day prior\" or the date) instead of \"yesterday\". For a candidate this is coaching only: \"yesterday\" is correct English."),
        "body_no_todays_date" => DetectTodaysDateInBody,
        "urgent_closure_phrase" => DetectUrgentClosure,
        "urgent_token_not_repeated" => DetectUrgentTokenNotRepeated,
        "urgent_body_starts_today" => DetectUrgentBodyStartsToday,
        "closure_mentions_review_if_required" => DetectReviewMention,
        "enclosure_results_phrase" => DetectEnclosureResults,
        "latin_abbreviations_translated" => DetectLatinAbbreviations,
        "no_contractions" => DetectContractions,
        "conditions_lowercase" => Compose(DetectConditionsLowercase, DetectSaG2GenericDrugCapitalised),
        "linker_however_punctuation" => (r, i, s) => DetectLinkerRunOn(r, i, s, "however", "however"),
        "no_asap_in_letter" => DetectForbidden(@"\bASAP\b", "Never write 'ASAP'. Use 'at your earliest convenience'."),
        "address_punctuation" => DetectAddressPunctuation,
        "address_slash_separator" => DetectAddressSlashSeparator,
        "salutation_re_same_line" => DetectSalutationReSameLine,
        "intro_adverbial_comma" => Compose(DetectIntroAdverbialComma, DetectSaG2IntroAdverbialComma),
        "patient_title_mismatch" => Compose(DetectPatientTitleMismatch, DetectSaG3TitlePronounSex),
        "re_line_age_dob" => DetectReLineAgeDob,
        "re_line_full_name" => DetectReLineFullName,
        "incomplete_clinical_construction" => Compose(DetectIncompleteClinicalConstruction, DetectSaG1ElidedPassiveAuxiliary, DetectSaG1FaultyWithListParallelism),
        "yours_sincerely_capitalisation" => DetectYoursSincerelyCapitalisation,
        "intro_sentence_count" => DetectIntroSentenceCount,
        "closure_mentions_patient_request_if_flagged" => DetectClosurePatientRequest,
        "closure_mentions_consent_if_flagged" => DetectClosureConsent,
        "blank_before_closing_phrase" => DetectBlankBeforeClosing,
        "since_requires_present_perfect" => DetectSinceRequiresPresentPerfect,
        "for_duration_requires_present_perfect" => DetectForDurationRequiresPresentPerfect,
        "surgery_past_simple" => DetectSurgeryPastSimple,
        "ago_requires_past_simple" => DetectAgoRequiresPastSimple,
        "linker_therefore_punctuation" => (r, i, s) => DetectLinkerRunOn(r, i, s, "therefore|thus|consequently", "therefore"),
        "linker_in_addition_punctuation" => (r, i, s) => DetectLinkerRunOn(r, i, s, "in addition", "in addition"),
        "date_format_consistent" => DetectDateFormatConsistent,
        "year_not_abbreviated" => DetectYearNotAbbreviated,
        "discharge_intro_template" => DetectDischargeIntroTemplate,
        "discharge_omits_knownto_gp" => DetectDischargeOmits,
        "discharge_admitted_with_past_simple" => DetectDischargeAdmittedWith,
        "discharge_language_unsupported" => DetectDischargeLanguageUnsupported,
        "discharge_plan_present" => DetectDischargePlanPresent,
        "intro_purpose_vague" => Compose(DetectIntroPurposeVague, DetectSaG4DischargeIntroWithoutCareRequest),
        "closure_request_paragraph" => Compose(DetectClosureRequestParagraph, DetectSaG4CanonicalRequestParagraphMissing),
        "treatment_change_grammar" => DetectTreatmentChangeGrammar,
        "results_comma_splice" => DetectResultsCommaSplice,
        "diabetes_type_words" => DetectDiabetesTypeWords,
        "respiratory_rate_unit_style" => DetectRespiratoryRateUnitStyle,
        "illogical_quantity_range" => DetectIllogicalQuantityRange,
        "vague_clinical_object" => DetectVagueClinicalObject,
        "letter_date_unsupported" => Compose(DetectLetterDateUnsupported, DetectSaG6LetterDateUnsupported, DetectLetterDateUnverifiable),
        "recipient_name_mismatch" => DetectRecipientNameMismatch,
        "patient_name_spelling" => DetectPatientNameSpelling,
        "re_line_dob_priority" => Compose(DetectReLineDobPriority, DetectSaG3ReLineDobBornOn),
        "result_at_wording" => DetectResultAtWording,
        "dangling_treatment_modifier" => DetectDanglingTreatmentModifier,
        "semicolon_overuse" => DetectSemicolonOveruse,
        // Owner Clarifications Addendum TWO (OA2-01..OA2-20).
        "discharge_function_missed" => DetectDischargeFunctionMissed,
        "result_noun_fragment" => DetectResultNounFragment,
        "supine_position_wording" => DetectSupinePositionWording,
        "result_head_noun" => DetectResultHeadNoun,
        "background_paragraph_placement" => Compose(DetectBackgroundParagraphPlacement, DetectSaG4BackgroundPlacementInBody),
        "vital_sign_interpretation_unsupported" => DetectVitalSignInterpretationUnsupported,
        "role_salutation_matches_task" => Compose(DetectRoleSalutationMatchesTask, DetectSaG7RoleSalutationBareRole),
        "canonical_contact_template" => DetectCanonicalContactTemplate,
        "re_line_identity_unsupported" => DetectReLineIdentityUnsupported,
        "brand_generic_duplication" => DetectBrandGenericDuplication,
        "treatment_for_not_from" => DetectForbidden(@"\b(treated|admitted|referred|managed)\s+from\b", "Use 'treatment/admission/referral for ...', not 'from ...'."),
        "non_medical_no_jargon" => DetectNonMedicalJargon,
        "sentence_length_guard" => DetectSentenceLength,
        "linker_density" => DetectLinkerDensity,
        "cancer_suspected_flagged_urgent" => DetectCancerSuspectedUrgent,
        "visit_paragraphization_check" => DetectMarkerDependentNoop,
        "visit_content_tense_basic_check" => DetectVisitContentTense,
        "numerical_values_have_units" => Compose(DetectNumericalValuesHaveUnits, DetectSaG2VitalSignUnits),
        "discharge_all_investigations_listed" => DetectMarkerDependentNoop,
        "no_brackets_in_letter" => DetectNoBrackets,
        "dob_age_forbidden_phrase" => DetectDobAgeForbiddenPhrase,
        "signoff_no_invented_name" => DetectSignoffNoInventedName,
        // Senior Assessor Release Audit (16 Sep 2026, OA5) — new check ids.
        "sentence_fragment" => DetectSaG1SentenceFragment,
        "malformed_word_form" => DetectSaG1MalformedWordForm,
        "malformed_today_phrase" => DetectSaG2MalformedTodayPhrase,
        "missing_possessive_name" => DetectSaG2MissingPossessiveName,
        "typographic_corruption" => DetectSaG2TypographicCorruption,
        "age_dob_inconsistent" => DetectSaG3AgeDobInconsistent,
        "letter_type_function_mismatch" => DetectSaG4LetterTypeFunctionMismatch,
        "medication_frequency_conflict" => DetectSaG5MedicationFrequencyConflict,
        "narrated_chronology_contradiction" => DetectSaG6NarratedChronologyContradiction,
        "owner_required_fact_missing" => DetectSaG6OwnerRequiredFactMissing,
        "re_line_age_when_no_dob" => DetectSaG7ReLineAgeWhenNoDob,
        "address_content_unsupported" => DetectSaG7AddressContentUnsupported,
        "request_action_unsupported" => DetectCmaRequestActionUnsupported,
        "medication_frequency_source_mismatch" => DetectMedicationFrequencySourceMismatch,
        "completed_action_unsupported" => DetectCompletedActionUnsupported,
        _ => null,
    };

    // ---------------------------------------------------------------------
    // Detectors
    // ---------------------------------------------------------------------

    // FINAL MASTER Writing Rulebook v1.0 (31 Aug 2026), §8 provenance audit:
    // R03.4 is OVERRIDDEN_OR_CORRECTED — "Smoking/alcohol are not universal
    // always-include facts; relevance and reader needs control content."
    // A deterministic detector cannot judge relevance, so it must not
    // deduct. Intentionally inert no-op; the corrected rule body (now in the
    // rulebook JSON) guides the AI assessor, which sees the case notes.
    private static IEnumerable<LintFinding> DetectSmokingDrinking(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        yield break;
    }

    // FINAL MASTER Writing Rulebook v1.0 (31 Aug 2026), §8 provenance audit:
    // R03.6 is OVERRIDDEN_OR_CORRECTED — "Allergy inclusion is
    // relevance/safety driven; the atopic-condition rule is a heuristic, not
    // an official absolute." Intentionally inert no-op; relevance is judged
    // by the AI assessor from the case notes, never by a blanket detector.
    private static IEnumerable<LintFinding> DetectAllergyForAtopic(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        yield break;
    }

    // Mirrors lib/rulebook/writing-rules.ts letter_body_length.
    //
    // Per owner directive 2026-05-07 the prior "platform must NOT evaluate
    // response length" stance (Tech Spec v1.0) is overridden. We now emit a
    // single advisory finding when the body word count is meaningfully
    // outside the configured 180–200 target window.
    //
    // The advisory is deliberately downgraded to RuleSeverity.Minor regardless
    // of rule.Severity (which is "major" in the rulebook JSON) so it never
    // blocks submission and never gets sorted ahead of substantive findings.
    private static IEnumerable<LintFinding> DetectBodyLength(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var min = 180;
        var max = 200;
        if (rule.Params.HasValue && rule.Params.Value.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            if (rule.Params.Value.TryGetProperty("min", out var mn) && mn.TryGetInt32(out var mv)) min = mv;
            if (rule.Params.Value.TryGetProperty("max", out var mx) && mx.TryGetInt32(out var xv)) max = xv;
        }

        // Prefer the parsed body paragraphs; fall back to the whole letter
        // text when no salutation+closure has been detected yet (early draft).
        string source = s.BodyParagraphs.Count > 0
            ? string.Join(" ", s.BodyParagraphs)
            : input.LetterText;
        // Model Answers use the SAME body counter as the Model Answer publish
        // gate (WritingModelAnswerWordCounter) so the two can never disagree
        // on a borderline letter, and are never exempt below 80 words.
        var count = input.IsModelAnswer
            ? WritingModelAnswerWordCounter.CountBodyWords(input.LetterText)
            : Regex.Matches(source, @"\S+").Count;

        // Suppress noise during brainstorming / very early drafts.
        if (!input.IsModelAnswer && count < 80) yield break;
        if (count >= min && count <= max) yield break;

        if (input.IsModelAnswer)
        {
            // WA-08 (owner decision, 13 Dec 2026): the 180-200 band is the target for a Model Answer too, not a rule.
            // A letter that needs more words to carry the facts the reader requires is reported, never blocked.
            yield return new LintFinding(rule.Id, RuleSeverity.Info,
                $"Model Answer body is {count} word(s) (guide: about {min}–{max} words, introduction to closure, body only). This is information only: length alone never blocks approval and never deducts.");
            yield break;
        }
        // WA-08 (owner rule W-04, 1 Dec 2026): for a candidate the count and the guide are information only;
        // length alone never costs marks, and a complete, concise letter may be shorter.
        yield return new LintFinding(
            rule.Id,
            RuleSeverity.Info,
            $"Body word count: {count} (guide: about {min}–{max} words). This is information only: length alone never affects the score.");
    }

    private static IEnumerable<LintFinding> DetectParagraphCount(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var min = 2; var max = 4;
        if (rule.Params.HasValue && rule.Params.Value.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            if (rule.Params.Value.TryGetProperty("min", out var mn) && mn.TryGetInt32(out var m)) min = m;
            if (rule.Params.Value.TryGetProperty("max", out var mx) && mx.TryGetInt32(out var x)) max = x;
        }
        // Owner decision (Writing Rule Enforcement Addendum Rev5 governance
        // reply, 10 Sep 2026, §5 "Maximum paragraphs"): "BODY paragraphs
        // only" — the closing/request paragraph is not a body paragraph (it
        // is separately regulated by urgent_closure_phrase,
        // closure_mentions_*, no_duplicated_request). Since the 14 Sep 2026
        // owner addendum (OA-06) the closure is TWO paragraphs — the
        // standalone request paragraph plus the separate contact-offer
        // paragraph — so both are excluded here when that structure is
        // present. Counting them here silently inflated every letter's
        // total, the same defect class as the 77-flag audit.
        var n = Math.Max(s.BodyParagraphs.Count - 1, 0);
        if (n >= 2
            && ClosureRequestRe.IsMatch(s.BodyParagraphs[^2])
            && ContactOfferMeaningRe.IsMatch(s.BodyParagraphs[^1]))
            n -= 1;
        if (n < min) yield return new LintFinding(rule.Id, rule.Severity, $"Body has {n} paragraph(s) excluding the closing paragraph. Minimum is {min}.");
        if (n > max) yield return new LintFinding(rule.Id, rule.Severity, $"Body has {n} paragraphs excluding the closing paragraph. Maximum is {max}.");
    }

    private static IEnumerable<LintFinding> DetectMinBodyParagraphs(OetRule rule, WritingLintInput input, LetterStructure s)
        => DetectParagraphCount(rule, input, s).Where(f => f.Message.Contains("Minimum"));

    private static IEnumerable<LintFinding> DetectStructureOrder(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        // Owner decision (19 Sep 2026): where the SOURCE gives no day-level date the letter date is
        // optional, for a candidate as much as for a Model Answer — a candidate is never penalised for
        // omitting a date the task cannot support. Only an explicit MonthOnly/None classification
        // relaxes this; Unknown (a caller that did not classify) keeps the date required.
        var dateOptional = DateLineOptional(input.DateAnchor) && s.DateIndex is null;
        var missing = new List<string>();
        if (s.DateIndex is null && !dateOptional) missing.Add("Date");
        if (s.SalutationIndex is null) missing.Add("Salutation (Dear ...)");
        if (s.ReLineIndex is null) missing.Add("Re: line");
        if (s.YoursIndex is null) missing.Add("Yours sincerely/faithfully");
        if (missing.Count > 0)
        {
            yield return new LintFinding(rule.Id, rule.Severity, $"Letter structure is missing: {string.Join(", ", missing)}.");
            yield break;
        }
        int[] ord = dateOptional
            ? new[] { s.SalutationIndex!.Value, s.ReLineIndex!.Value, s.YoursIndex!.Value }
            : new[] { s.DateIndex!.Value, s.SalutationIndex!.Value, s.ReLineIndex!.Value, s.YoursIndex!.Value };
        for (int i = 1; i < ord.Length; i++)
            if (ord[i] <= ord[i - 1])
            {
                yield return new LintFinding(rule.Id, rule.Severity,
                    "Letter structure order is wrong. Expected: Address → Date → Salutation → Re: line → Body → Yours sincerely/faithfully.");
                yield break;
            }
    }

    private static IEnumerable<LintFinding> DetectSalutationReAdjacency(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.SalutationIndex is null || s.ReLineIndex is null) yield break;
        if (s.ReLineIndex!.Value - s.SalutationIndex!.Value != 1)
            yield return new LintFinding(rule.Id, rule.Severity,
                "No blank line allowed between 'Dear ...' and 'Re:'. They must be on consecutive lines.");
    }

    // Owner clarification (Writing Rule Enforcement Addendum Rev5, 10 Sep 2026):
    // "After the Re: line, there MUST be one blank line before the introduction."
    // Salutation and Re: stay consecutive (see DetectSalutationReAdjacency); this
    // is the opposite-direction check for the line straight after Re:.
    private static IEnumerable<LintFinding> DetectBlankLineAfterReLine(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.ReLineIndex is null) yield break;
        var nextIdx = s.ReLineIndex.Value + 1;
        if (nextIdx >= s.Lines.Length) yield break;
        if (s.Lines[nextIdx].Trim().Length != 0)
            yield return new LintFinding(rule.Id, rule.Severity,
                "Leave one blank line between the Re: line and the introduction.");
    }

    // Owner clarification (Writing Rule Enforcement Addendum Rev5, 10 Sep
    // 2026, §6): "Re: line and introduction: do not duplicate age. If age is
    // already in the Re: line, do not repeat the same age in the
    // introduction." re_line_age_dob (above) only checks the Re: line's own
    // "Age:"/"aged" formatting; this is the separate duplication check.
    private static IEnumerable<LintFinding> DetectAgeNotDuplicatedInIntro(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.ReLineIndex is null || s.BodyParagraphs.Count == 0) yield break;
        var reLine = s.Lines[s.ReLineIndex.Value];
        var reAge = Regex.Match(reLine, @"\b(?:aged\s+(\d{1,3})|(\d{1,3})[\s-]year[\s-]old)\b", RegexOptions.IgnoreCase);
        if (!reAge.Success) yield break;
        var age = reAge.Groups[1].Success ? reAge.Groups[1].Value : reAge.Groups[2].Value;
        var intro = s.BodyParagraphs[0];
        if (Regex.IsMatch(intro, $@"\b(?:aged\s+{age}\b|{age}[\s-]year[\s-]old\b)", RegexOptions.IgnoreCase))
            yield return new LintFinding(rule.Id, rule.Severity,
                $"Age {age} is already in the Re: line — do not repeat it in the introduction.");
    }

    // Owner clarification (same addendum, §2 "Emotional wording"; narrowed by
    // the owner's 10 Sep 2026 governance reply, §1 "G-W-116"): "Do not use
    // emotional/editorial words such as unfortunately, fortunately,
    // regrettably, or suffering/suffered WHERE USED AS EMOTIONAL WORDING."
    // These four have no legitimate factual/clinical usage — always banned.
    private static readonly Regex EmotionalWordingRe = new(
        @"\b(unfortunately|fortunately|regrettably|sadly|luckily|thankfully|tragically|unluckily)\b", RegexOptions.IgnoreCase);

    // Model Answer mode (Addendum Rev7-8 §2, latest owner wording, 11 Sep
    // 2026): the canonical house style bans suffer/suffered/suffering
    // outright — a generated exemplar always has a neutral alternative
    // ("had", "experienced", "was diagnosed with", "sustained"). Candidates
    // keep the narrower 10 Sep governance rule below (factual "suffered a
    // myocardial infarction" is standard English and is not penalised).
    private static readonly Regex SufferAnyRe = new(@"\bsuffer(?:s|ed|ing)?\b", RegexOptions.IgnoreCase);

    // "suffering"/"suffered" is NOT banned outright: the Rev5 bulk audit
    // found 3 real production letters using it as the standard, factual
    // clinical verb for a diagnosed event ("suffered a myocardial
    // infarction", "suffered attacks on 1 June") — correct medical English,
    // not emotional commentary — the same false-positive shape as the
    // "anxious" fix in judgmental_labels above. Only flag it alongside an
    // explicit dramatising intensifier, which the audit found zero of.
    private static readonly Regex SufferingEmotionalRe = new(
        @"\b(poor|terribly|greatly|badly|immensely|unbearably|tragically)\b[^.!?]{0,40}\bsuffer(?:ing|ed)?\b" +
        @"|\bsuffer(?:ing|ed)?\b[^.!?]{0,40}\b(terribly|greatly|badly|immensely|unbearably|tragically)\b",
        RegexOptions.IgnoreCase);

    private static IEnumerable<LintFinding> DetectEmotionalWording(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        // Senior Assessor Release Audit (16 Sep 2026): s.Body offsets are
        // body-relative; add the body offset so highlights land on the quote.
        var bodyOffset = BodyOffset(s);
        foreach (Match m in EmotionalWordingRe.Matches(s.Body))
            yield return new LintFinding(rule.Id, rule.Severity,
                $"Avoid emotional/editorial wording (\"{m.Value}\"). Keep the letter factual and neutral.",
                Quote: m.Value, Start: bodyOffset + m.Index, End: bodyOffset + m.Index + m.Length);
        if (input.IsModelAnswer)
        {
            foreach (Match m in SufferAnyRe.Matches(s.Body))
                yield return new LintFinding(rule.Id, RuleSeverity.Critical,
                    $"Model Answers use neutral factual wording, not \"{m.Value}\" (e.g. \"had\", \"experienced\", \"was diagnosed with\").",
                    Quote: m.Value, Start: bodyOffset + m.Index, End: bodyOffset + m.Index + m.Length);
            yield break;
        }
        foreach (Match m in SufferingEmotionalRe.Matches(s.Body))
            yield return new LintFinding(rule.Id, rule.Severity,
                "Avoid dramatising suffering/suffered with an emotional intensifier - state the clinical event factually.",
                Quote: m.Value, Start: bodyOffset + m.Index, End: bodyOffset + m.Index + m.Length);
    }

    // Owner clarification (same addendum, §2 "Judgmental labels"): "Do not
    // label a person by a disease/behaviour (e.g. asthmatic, hypertensive,
    // smoker, drinker, noncompliant, anxious). Use factual forms such as
    // 'has asthma', 'has hypertension', 'smokes ...', or 'reported
    // difficulty adhering ...'."
    //
    // "anxious" deliberately excluded from the pattern: source-coverage
    // audit spot-check (10 Sep 2026) found it firing on genuine transient
    // clinical findings ("she was anxious" alongside fever/tachycardia as
    // signs of sepsis), which is standard, correct clinical English, not a
    // person-trait label — flagging it would violate the addendum's own
    // "do not falsely penalise standard-correct English" instruction. The
    // other four have no such legitimate transient-finding usage.
    // Rev7-8 refinement: a disease/behaviour word is a LABEL only when it
    // names the person ("is asthmatic", "a smoker", "hypertensive patient",
    // "an anxious man"); clinical adjectives on a condition ("hypertensive
    // crisis", "diabetic retinopathy") and transient findings ("she was
    // anxious") are standard clinical English and are never flagged.
    private static readonly Regex JudgmentalLabelRe = new(
        @"\b(?:is|was|are|were|being|a|an|known|as)\s+(?:(?:known|heavy|chronic|former|current|social|lifelong|poorly\s+controlled)\s+)?" +
        @"(asthmatic|hypertensive|diabetic|epileptic|alcoholic|(?:non-?|ex-?)?smoker|(?:heavy\s+)?drinker|non-?compliant|anxious\s+(?:person|patient|man|woman|lady|gentleman|individual|type))\b" +
        // "a hypertensive crisis", "an epileptic seizure", "was hypertensive on arrival" = clinical English, not a label.
        @"(?!\s+(?:crisis|emergency|urgency|retinopathy|nephropathy|neuropathy|foot|feet|ulcers?|ketoacidosis|seizures?|episodes?|attacks?|fits?|liver|cirrhosis|hepatitis|disease|control|medications?|exacerbation|coma|state|status|clinic|review|team|diet|on\s+arrival|at\s+(?:presentation|admission|triage))\b)" +
        @"|\b(asthmatic|hypertensive|diabetic|epileptic|non-?compliant|anxious|obese)\s+(?:patient|man|woman|lady|gentleman|person|individual|boy|girl|child)\b" +
        @"|\bnon-?compliant\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex SmokerDrinkerAnyRe = new(@"\b(?:non-?|ex-?)?(?:smoker|drinker)s?\b", RegexOptions.IgnoreCase);

    private static IEnumerable<LintFinding> DetectJudgmentalLabels(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var reported = new HashSet<int>();
        var bodyOffset = BodyOffset(s);
        foreach (Match m in JudgmentalLabelRe.Matches(s.Body))
        {
            reported.Add(m.Index);
            yield return new LintFinding(rule.Id, input.IsModelAnswer ? RuleSeverity.Critical : rule.Severity,
                $"Do not label the person by disease/behaviour (\"{m.Value}\"). Use a factual form instead (e.g. 'has asthma', 'smokes ...', 'reported difficulty adhering ...').",
                Quote: m.Value, Start: bodyOffset + m.Index, End: bodyOffset + m.Index + m.Length);
        }
        if (!input.IsModelAnswer) yield break;
        foreach (Match m in SmokerDrinkerAnyRe.Matches(s.Body))
        {
            if (reported.Any(i => m.Index >= i && m.Index <= i + 30)) continue;
            yield return new LintFinding(rule.Id, RuleSeverity.Critical,
                $"Model Answers describe the behaviour, not the person (\"{m.Value}\"): e.g. 'smokes ten cigarettes a day', 'does not smoke', 'drinks alcohol socially'.",
                Quote: m.Value, Start: bodyOffset + m.Index, End: bodyOffset + m.Index + m.Length);
        }
    }

    // Owner clarification (same addendum, §3 "Linker policy"): "but; so;
    // hence; furthermore; moreover; also ... Do not use these as the normal
    // connective choices." Restricted to sentence-initial use (the actual
    // connective position) so mid-sentence uses of common words like "so" /
    // "also" as ordinary adverbs are not flagged.
    private static readonly Regex AvoidLinkerSentenceStartRe = new(
        @"(?:^|[.!?]\s+)(But|So|Hence|Furthermore|Moreover|Also)\b", RegexOptions.Multiline);

    // Rev7-8 (§3, §13 "Linker vocabulary"): "Generated Model Answers must
    // avoid but, so, hence, furthermore, moreover and also as routine linking
    // devices" — enforced anywhere in a Model Answer. Candidate feedback
    // applies the same vocabulary preference: hence/furthermore/moreover and
    // clause-joining ", but"/", so" are Major; "also" is an advisory Minor
    // note (it is ordinary English mid-sentence, so never a heavy penalty).
    // "also known as" names a drug/condition (OWN-W-005 example "dalteparin,
    // also known as Fragmin,"), it is not a linking device.
    // Addendum Two: "also" is banned as a LINKING DEVICE, not as an adverb.
    // The owner's own canonical Taylor sentence is "Kidney stones were also
    // noted that year." — blocking that was the rule over-reaching. Only the
    // connective positions remain: sentence-initial (AvoidLinkerSentenceStartRe
    // above), ", also ..." and "and also ...".
    private static readonly Regex AvoidLinkerAnywhereRe = new(
        @"\b(but|hence|furthermore|moreover)\b|,\s*(so)\s+(?!that\b|as\b|far\b|much\b|many\b|long\b)",
        RegexOptions.IgnoreCase);

    private static readonly Regex AlsoConnectiveRe = new(
        @"(?:,\s*|\band\s+)(also)\b(?!\s+known\s+as\b)",
        RegexOptions.IgnoreCase);

    private static readonly Regex AvoidLinkerCandidateMajorRe = new(
        @"\b(hence|furthermore|moreover)\b|,\s*(but|so)\s+(?!that\b|as\b|far\b|much\b|many\b|long\b)|\s(but)\s+(?=(?:I|he|she|they|it|we|his|her|their|the|this|there|[A-Z][a-z]+\s+(?:was|is|has|had|were|are))\b)",
        RegexOptions.IgnoreCase);

    // "also known as" names a drug/condition (OWN-W-005 example "dalteparin,
    // also known as Fragmin,"), it is not a linking device.
    private static readonly Regex AlsoRe = new(@"\balso\b(?!\s+known\s+as\b)", RegexOptions.IgnoreCase);

    private static IEnumerable<LintFinding> DetectLinkerAvoidWords(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var reported = new HashSet<int>();
        foreach (Match m in AvoidLinkerSentenceStartRe.Matches(s.Body))
        {
            var word = m.Groups[1].Value;
            reported.Add(m.Groups[1].Index);
            yield return new LintFinding(rule.Id, input.IsModelAnswer ? RuleSeverity.Critical : rule.Severity,
                input.IsModelAnswer
                    ? $"Avoid starting a sentence with \"{word}\" as a connective — prefer however/therefore/thus/subsequently/consequently, or \"In addition,\" / \"Additionally,\" / \"To add,\" for an added point (WA-05), or a direct sentence."
                    : $"House style (WA-05): \"{word}\" at the start of a sentence is correct English, not a grammar error. The house prefers however/therefore/thus/subsequently/consequently, or \"In addition,\" / \"Additionally,\" / \"To add,\" for an added point.",
                Quote: word, Start: m.Groups[1].Index, End: m.Groups[1].Index + word.Length);
        }
        if (input.IsModelAnswer)
        {
            foreach (Match m in AvoidLinkerAnywhereRe.Matches(s.Body))
            {
                var g = m.Groups[1].Success ? m.Groups[1] : m.Groups[2];
                if (reported.Contains(g.Index)) continue;
                reported.Add(g.Index);
                yield return new LintFinding(rule.Id, RuleSeverity.Critical,
                    $"Model Answers avoid \"{g.Value}\" as a linking device — use however/therefore/thus/consequently/subsequently, or \"In addition,\" / \"Additionally,\" / \"To add,\" for an added point (WA-05), where logically appropriate, or a direct sentence.",
                    Quote: g.Value, Start: g.Index, End: g.Index + g.Length);
            }
            foreach (Match m in AlsoConnectiveRe.Matches(s.Body))
            {
                var g = m.Groups[1];
                if (!reported.Add(g.Index)) continue;
                yield return new LintFinding(rule.Id, RuleSeverity.Critical,
                    "Model Answers avoid \"also\" as a linking device — use \"In addition,\", \"Additionally,\" or \"To add,\" (WA-05) or a direct sentence. (An adverbial \"also\" inside a clause, as in \"were also noted\", is correct English and is not flagged.)",
                    Quote: g.Value, Start: g.Index, End: g.Index + g.Length);
            }
            yield break;
        }
        foreach (Match m in AvoidLinkerCandidateMajorRe.Matches(s.Body))
        {
            var g = m.Groups[1].Success ? m.Groups[1] : m.Groups[2].Success ? m.Groups[2] : m.Groups[3];
            if (!reported.Add(g.Index)) continue;
            yield return new LintFinding(rule.Id, rule.Severity,
                $"House style (WA-05): \"{g.Value}\" is correct English, not a grammar error. The house prefers however/therefore/thus/consequently/subsequently, or \"In addition,\" / \"Additionally,\" / \"To add,\" for an added point.",
                Quote: g.Value, Start: g.Index, End: g.Index + g.Length);
        }
        foreach (Match m in AlsoRe.Matches(s.Body))
        {
            if (!reported.Add(m.Index)) continue;
            yield return new LintFinding(rule.Id, RuleSeverity.Minor,
                "House style (WA-05): \"also\" is correct English, not a grammar error. To add a point the house prefers \"In addition,\", \"Additionally,\" or \"To add,\".",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
        }
    }

    // Owner clarification (same addendum, §2 "No duplicated request"): "The
    // introduction must state the purpose/request clearly. The closure must
    // not repeat the same request wording/content verbatim." Flags a 4+
    // consecutive-word phrase shared verbatim between the introduction and
    // the closure paragraph.
    // OA-07 — no mechanically duplicated request: the introduction states the
    // primary request; the closure carries only a remaining action or a
    // concise NON-verbatim functional request. Model Answer only: candidates
    // are assessed semantically, never by phrase matching (owner addendum
    // 14 Sep 2026, §6 "do not over-penalise candidates"). The closure REGION
    // is the last two paragraphs (request paragraph + contact-offer
    // paragraph) so the OA-06 split cannot hide a duplicate from this check.
    private static IEnumerable<LintFinding> DetectNoDuplicatedRequest(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!input.IsModelAnswer || s.BodyParagraphs.Count < 2) yield break;
        var intro = s.BodyParagraphs[0];
        // Owner P0 handover (6 Nov 2026, rule 44): a letter may correctly have no closure request. The paragraph before the
        // contact offer is then clinical content, and a clinical phrase it shares with the introduction is not a repeated request.
        if (s.BodyParagraphs.Count >= 3 && ContactOfferMeaningRe.IsMatch(s.BodyParagraphs[^1]) && !SaG4RequestMeaningRe.IsMatch(s.BodyParagraphs[^2])) yield break;
        var closure = string.Join(" ", s.BodyParagraphs.TakeLast(2));
        const int n = 4;
        var introWords = Regex.Matches(intro.ToLowerInvariant(), @"[a-z']+").Select(m => m.Value).ToArray();
        var closureNorm = " " + Regex.Replace(closure.ToLowerInvariant(), @"[^a-z' ]+", " ") + " ";
        for (int i = 0; i + n <= introWords.Length; i++)
        {
            var phrase = string.Join(' ', introWords.Skip(i).Take(n));
            if (closureNorm.Contains(" " + phrase + " ", StringComparison.Ordinal))
            {
                yield return new LintFinding(rule.Id, ModeSeverity(input, rule.Severity),
                    $"The closure repeats the introduction's request wording verbatim (\"{phrase}\"). Open with the primary request; close with only the remaining action or a concise non-verbatim functional request.",
                    Quote: phrase);
                yield break;
            }
        }
    }

    private static IEnumerable<LintFinding> DetectBlankBetweenParagraphs(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.Body.Length > 0 && s.BodyParagraphs.Count == 1 && s.Body.Contains('\n'))
            yield return new LintFinding(rule.Id, rule.Severity, "Separate body paragraphs with exactly one blank line.");
    }

    private static IEnumerable<LintFinding> DetectNoDatePrefix(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var m = Regex.Match(input.LetterText, @"^\s*Date\s*:", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (m.Success)
            yield return new LintFinding(rule.Id, rule.Severity,
                "Do not write 'Date:' before the date. The date stands on its own line.",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
    }

    private static IEnumerable<LintFinding> DetectDateBlankSandwich(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.DateIndex is null) yield break;
        var above = s.DateIndex.Value - 1 >= 0 ? s.Lines[s.DateIndex.Value - 1] : null;
        var below = s.DateIndex.Value + 1 < s.Lines.Length ? s.Lines[s.DateIndex.Value + 1] : null;
        if (above is not null && above.Trim().Length != 0)
            yield return new LintFinding(rule.Id, rule.Severity, "The date must have exactly one blank line above it.");
        if (below is not null && below.Trim().Length != 0)
            yield return new LintFinding(rule.Id, rule.Severity, "The date must have exactly one blank line below it.");
    }

    private static IEnumerable<LintFinding> DetectSalutationLastName(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.SalutationIndex is null) yield break;
        var line = s.Lines[s.SalutationIndex.Value];
        if (Regex.IsMatch(line, @"^Dear\s+(Dr\.?|Mr\.?|Ms\.?|Mx\.?|Mrs\.?|Miss)\s+\w+\s+\w+", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(line, @"Sir/?Madam", RegexOptions.IgnoreCase)
            // "Dear Mr and Mrs Murray," addresses a couple by one shared
            // surname, not a first+last name — the second \w+ that matched
            // is the joining word "and", not a first name.
            && !Regex.IsMatch(line, @"^Dear\s+(Dr\.?|Mr\.?|Ms\.?|Mx\.?|Mrs\.?|Miss)\s+and\s+(Dr\.?|Mr\.?|Ms\.?|Mx\.?|Mrs\.?|Miss)\s+\w+", RegexOptions.IgnoreCase))
        {
            yield return new LintFinding(rule.Id, rule.Severity,
                "Salutation should use LAST name only (e.g. 'Dear Dr Smith,'), not first+last.", Quote: line.Trim());
        }
    }

    // body_forbidden_phrase_the_patient / body_uses_last_name_only are live
    // again (owner Rev7-8 supersedes the 31 Aug G-W-112 relaxation): see
    // DetectThePatientRev8 and DetectFullNameRepeated in WritingRuleEngine.Rev8.cs.

    private static IEnumerable<LintFinding> DetectMinorNaming(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!input.PatientIsMinor || s.ReLineIndex is null) yield break;
        var line = s.Lines[s.ReLineIndex.Value];
        if (Regex.IsMatch(line, @"^\s*Re\s*:\s*(Mr|Ms|Mx|Miss|Mrs|Dr|Master)\s", RegexOptions.IgnoreCase))
            yield return new LintFinding(rule.Id, rule.Severity,
                "For minors (under 18), do NOT use a title in the Re: line. Write the full name only.",
                Quote: line.Trim());
    }

    private static IEnumerable<LintFinding> DetectSincerelyVsFaithfully(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.SalutationIndex is null || s.YoursIndex is null) yield break;
        var salutation = s.Lines[s.SalutationIndex.Value];
        var yours = s.Lines[s.YoursIndex.Value];
        // OA2-17 (14 Sep 2026): a ROLE salutation ("Dear Admissions Officer,")
        // names no person, so the letter still closes "Yours faithfully,".
        // Reading the role as a name made this rule fire Critical on every
        // correct role-addressed transfer letter.
        var isAnonymous = SalutationIsUnnamedRecipient(salutation);
        var usesSincerely = Regex.IsMatch(yours, @"sincerely", RegexOptions.IgnoreCase);
        if (isAnonymous && usesSincerely)
            yield return new LintFinding(rule.Id, rule.Severity,
                "When the salutation is 'Dear Sir/Madam' or 'Dear Doctor', use 'Yours faithfully', not 'Yours sincerely'.",
                Quote: yours.Trim());
        if (!isAnonymous && !usesSincerely)
            yield return new LintFinding(rule.Id, rule.Severity,
                "When the recipient is named, use 'Yours sincerely', not 'Yours faithfully'.",
                Quote: yours.Trim());
    }

    private static IEnumerable<LintFinding> DetectIntroPurpose(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.BodyParagraphs.Count == 0) yield break;
        var intro = s.BodyParagraphs[0];
        // Ultimate Final §17: any professional opening whose purpose is
        // immediately clear must pass — including noun-phrase statements of
        // purpose ("Please accept this referral of Mr Weir"), not only the
        // canonical verb forms. The old \brefer\b boundary never matched
        // "referral"/"referring", falsely flagging a protected alternative.
        var markers = new Regex(@"\b(I am writing to|I am referring|referr?ing|referral|I would like to refer|I am requesting|requesting|refer\w*|updat\w*|transfer\w*|informing you|regarding|for (your|specialist|further) (assessment|management|review))\b",
            RegexOptions.IgnoreCase);
        if (!markers.IsMatch(intro))
            yield return new LintFinding(rule.Id, CandidateAtMostMajor(input, rule.Severity),
                "Introduction does not state the purpose/request. Always include why you are writing.");
    }

    // Candidate lane only: a keyword-level check of a semantic requirement (purpose present, discharge plan
    // present) can weaken the criterion but is never a Critical task failure on its own. A Model Answer
    // keeps the rule's own severity, so its output is unchanged.
    private static RuleSeverity CandidateAtMostMajor(WritingLintInput input, RuleSeverity severity)
        => !input.IsModelAnswer && severity == RuleSeverity.Critical ? RuleSeverity.Major : severity;

    private static readonly Regex CandidateUrgencyRe = new(
        @"\burgen(?:t|tly|cy)\b|\bearliest\s+(?:convenience|opportunity|possible)\b|\bas\s+soon\s+as\s+possible\b|\bwithout\s+delay\b|\bimmediate(?:ly)?\b|\bpromptly?\b|\bsame[\s-]day\b|\bemergency\b",
        RegexOptions.IgnoreCase);

    private static IEnumerable<LintFinding> DetectUrgentIntro(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!string.Equals(input.LetterType, "urgent_referral", StringComparison.OrdinalIgnoreCase)) yield break;
        var intro = s.BodyParagraphs.Count > 0 ? s.BodyParagraphs[0] : "";
        if (input.IsModelAnswer)
        {
            if (!Regex.IsMatch(intro, @"\burgent", RegexOptions.IgnoreCase))
                yield return new LintFinding(rule.Id, rule.Severity,
                    "Urgent referral introduction MUST contain the word 'urgent'.");
            yield break;
        }
        // WA-11 (owner rule W-07, 1 Dec 2026): a candidate's urgency may be worded in any clear way.
        if (!CandidateUrgencyRe.IsMatch(intro))
            yield return new LintFinding(rule.Id, CandidateAtMostMajor(input, rule.Severity),
                "The introduction does not make the urgency clear. Say in the opening that the assessment is needed urgently (any clear wording is accepted, for example \"urgent\", \"as a matter of urgency\" or \"at your earliest convenience\").");
    }

    private static IEnumerable<LintFinding> DetectDischargeNoIdentity(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!string.Equals(input.LetterType, "discharge", StringComparison.OrdinalIgnoreCase)) yield break;
        var intro = s.BodyParagraphs.Count > 0 ? s.BodyParagraphs[0] : "";
        if (Regex.IsMatch(intro, @"\b\d+-year-old\b|\boccupation\b|\baged\s+\d+\b", RegexOptions.IgnoreCase))
            yield return new LintFinding(rule.Id, rule.Severity,
                "Discharge intro must not describe patient identity (age, occupation). The GP already knows the patient.");
    }

    private static Detector DetectForbidden(string pattern, string message) => (rule, input, s) =>
    {
        var m = Regex.Match(s.Body.Length > 0 ? s.Body : input.LetterText, pattern, RegexOptions.IgnoreCase);
        if (!m.Success) return Array.Empty<LintFinding>();
        return new[]
        {
            new LintFinding(rule.Id, rule.Severity, message, Quote: m.Value, Start: m.Index, End: m.Index + m.Length),
        };
    };

    // Rulebook update (31 Aug 2026): "next visit" is standard English and is no longer
    // forbidden (the old requirement to write "on the following visit" instead is dropped).
    // Intentionally inert no-op, wired for "body_forbidden_phrase_next_visit" above.
    private static IEnumerable<LintFinding> DetectNoOp(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        yield break;
    }

    // Root-cause fix (2026-09-06): this used to match ANY date-like substring
    // anywhere in the body, flagging every letter that cites a past visit,
    // admission, or investigation date — which is essential, expected
    // content in a clinical letter, not a violation. The rule's own message
    // ("never write TODAY'S date") means: don't redundantly repeat the
    // letter's own header date inside the body — narrate it as "today" or
    // "on today's visit" instead. Now compares body dates against the
    // header date specifically, rather than flagging any date at all.
    private static IEnumerable<LintFinding> DetectTodaysDateInBody(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.DateIndex is null) yield break;
        var headerLine = s.Lines[s.DateIndex.Value];
        var headerMatch = Regex.Match(headerLine, @"\d{1,2}[\/\.\-\s](\d{1,2}|[A-Za-z]+)[\/\.\-\s]\d{2,4}");
        if (!headerMatch.Success) yield break;
        var headerDateText = headerMatch.Value.Trim();

        // Cross-profession repair (18 Sep 2026): the header date was matched as a bare substring,
        // so a letter dated "5 May 2017" was flagged for the body's "his discharge on 15 May 2017"
        // — the header date sits inside "1|5 May 2017". Mr Joe Black's letter could only pass by
        // dropping the year off a different, legitimate date. A digit may not precede the day.
        var m = Regex.Match(s.Body, @"(?<![\d/.\-])" + Regex.Escape(headerDateText) + @"(?![\d/.\-])",
            RegexOptions.IgnoreCase);
        if (m.Success)
            yield return new LintFinding(rule.Id, rule.Severity,
                "Never repeat today's date (the letter's own header date) in the body. Replace the WHOLE date phrase with 'today' ('presented on 13 June 2020' -> 'presented today'), never leave a preposition before it ('on today', 'at review on today'), and keep an EARLIER visit's own source date.",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
    }

    // Owner clarification (Writing Rule Enforcement Addendum Rev5, 10 Sep
    // 2026, §3 "Urgent closure"): accepted for a CANDIDATE closure — any
    // clear, professional wording that communicates the urgent requested
    // action, not only the exact Model Answer phrase.
    private static readonly Regex CandidateUrgentClosurePhraseRe = new(
        @"at your earliest convenience|as soon as possible|urgently|without delay|at the earliest opportunity|immediate(?:ly)?\s+(?:review|assessment|attention)",
        RegexOptions.IgnoreCase);

    private static IEnumerable<LintFinding> DetectUrgentClosure(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!string.Equals(input.LetterType, "urgent_referral", StringComparison.OrdinalIgnoreCase)) yield break;
        if (input.IsModelAnswer)
        {
            // Model Answer generator/validator: the exact canonical phrase, IN
            // THE CLOSURE, followed by the universal contact-offer sentence
            // (Rev7 §13 "Urgent + universal closure").
            foreach (var f in DetectUrgentClosureModelAnswer(rule, input, s)) yield return f;
            yield break;
        }
        // Candidate grader: do NOT require the exact phrase — accept any
        // clear, professional closure that communicates the urgent
        // requested action (this supersedes the old candidate-facing hard
        // requirement for the exact wording). Checked against the CLOSURE
        // REGION — the last two paragraphs, since the 14 Sep 2026 owner
        // addendum (OA-06) the request and the contact offer may be separate
        // paragraphs — an "urgently" used only in the introduction does not
        // make the closure itself urgent.
        var closure = s.BodyParagraphs.Count > 1
            ? string.Join(" ", s.BodyParagraphs.TakeLast(2))
            : s.BodyParagraphs.Count > 0 ? s.BodyParagraphs[^1] : input.LetterText;
        if (!CandidateUrgentClosurePhraseRe.IsMatch(closure))
            yield return new LintFinding(rule.Id, rule.Severity,
                "Urgent referral closure must clearly request urgent action (e.g. 'at your earliest convenience', 'as soon as possible', or similar professional urgency wording).");
    }

    private static IEnumerable<LintFinding> DetectUrgentTokenNotRepeated(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!string.Equals(input.LetterType, "urgent_referral", StringComparison.OrdinalIgnoreCase)) yield break;
        // Owner clarification (same addendum, §3): a CANDIDATE must never be
        // penalised for repeating "urgent"/"urgently" in a professional
        // closure — this supersedes the prior candidate-facing hard penalty.
        // Only the Model Answer generator/validator still enforces
        // "urgent only in the introduction".
        if (!input.IsModelAnswer) yield break;
        var bodyLessIntro = string.Join("\n\n", s.BodyParagraphs.Skip(1));
        var count = Regex.Matches(bodyLessIntro, @"\burgent", RegexOptions.IgnoreCase).Count;
        if (count > 0)
            yield return new LintFinding(rule.Id, rule.Severity,
                "Use 'urgent' only in the introduction. Use 'at your earliest convenience' in the closure.");
    }

    private static readonly Regex TodayMarkerRe = new(
        @"\b(today|on today['’]?s|presented today|on this visit|this (?:morning|afternoon|evening)|tonight|currently|at present)\b",
        RegexOptions.IgnoreCase);

    // R08.5 / R13.4 / OWN-W-017 — urgent referral body paragraph 1 is today's /
    // the current acute presentation, even when minimal (Rev8 "minimal-today"
    // override). Model Answers additionally keep that paragraph to the current
    // presentation only: remote history (a year other than the letter's own)
    // belongs in the following paragraph(s).
    private static IEnumerable<LintFinding> DetectUrgentBodyStartsToday(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!string.Equals(input.LetterType, "urgent_referral", StringComparison.OrdinalIgnoreCase)) yield break;
        var firstVisit = s.BodyParagraphs.Count > 1 ? s.BodyParagraphs[1] : "";
        if (!TodayMarkerRe.IsMatch(firstVisit))
        {
            yield return new LintFinding(rule.Id, input.IsModelAnswer ? RuleSeverity.Critical : rule.Severity,
                "Urgent referrals must start the body with today's visit / the current acute presentation (as its own paragraph, even if brief) before earlier history.");
            yield break;
        }
        if (!input.IsModelAnswer || s.DateIndex is null) yield break;
        var headerYear = Regex.Match(s.Lines[s.DateIndex.Value], @"(19|20)\d{2}").Value;
        foreach (Match y in Regex.Matches(firstVisit, @"\b(19|20)\d{2}\b"))
        {
            if (y.Value == headerYear) continue;
            yield return new LintFinding(rule.Id, RuleSeverity.Critical,
                $"Keep the first body paragraph of an urgent referral to today's / current presentation only; move earlier history (\"{y.Value}\") to the next paragraph.",
                Quote: y.Value);
            yield break;
        }
    }

    private static IEnumerable<LintFinding> DetectReviewMention(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        // Owner handover 6 Nov 2026: rule 11 says a follow-up is included "if ... relevant", and a regex cannot judge relevance
        // for a reader. A Model Answer gets an editorial flag instead (follow_up_not_mentioned), which needs a written decision.
        if (input.IsModelAnswer) yield break;
        var fu = input.CaseNotesMarkers?.FollowUpDate;
        if (string.IsNullOrWhiteSpace(fu)) yield break;
        if (!Regex.IsMatch(input.LetterText, @"\b(review|reviewed|follow[- ]up|see you (in|again)|appointment)\b", RegexOptions.IgnoreCase))
            yield return new LintFinding(rule.Id, rule.Severity,
                $"Case notes mention a follow-up ({fu}) — closure must reference the review.");
    }

    private static IEnumerable<LintFinding> DetectEnclosureResults(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (input.CaseNotesMarkers?.ResultsEnclosed != true) yield break;
        // A Model Answer uses the exact house phrase; a candidate may word the enclosure any natural way
        // ("results are enclosed", "I enclose a copy", "attached").
        var phrase = input.IsModelAnswer ? @"please find enclosed" : @"\b(?:enclosed|enclose|encloses|enclosing|attached)\b";
        if (!Regex.IsMatch(input.LetterText, phrase, RegexOptions.IgnoreCase))
            yield return new LintFinding(rule.Id, rule.Severity,
                "Results/imaging marked as enclosed — include 'Please find enclosed a copy of the pathology results.'");
    }

    // R11.1 — translating Latin abbreviations is still recommended (rulebook
    // G-W-105, FINAL MASTER 2026-08-31), "unless the task/recipient convention
    // clearly supports [keeping it]" — a condition the engine cannot evaluate
    // deterministically. So this stays advisory-only: downgraded to
    // RuleSeverity.Minor regardless of rule.Severity, matching the established
    // DetectBodyLength advisory pattern above.
    // Owner hard rule (18 Sep 2026): a medication-frequency abbreviation must be written in plain
    // English in a candidate-facing Model Answer, and an answer carrying one must not reach
    // READY/PUBLISHED. Previously this detector emitted RuleSeverity.Minor with "Consider
    // translating ... unless you are confident the recipient's convention supports it" — advisory,
    // so "PRN" could publish despite the check being registered Critical. For a Model Answer the
    // finding now carries the rule's real severity; a CANDIDATE letter keeps the advisory Minor,
    // because a candidate writing "BD" is a style note to feed back, not a publication gate.
    //
    // Accepted clinical abbreviations (MRI, CT, IV, ...) are deliberately NOT in the map: the rule
    // expands frequency shorthand only.
    private static IEnumerable<LintFinding> DetectLatinAbbreviations(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!rule.Params.HasValue || !rule.Params.Value.TryGetProperty("map", out var mapEl)) yield break;
        var severity = input.IsModelAnswer ? ModeSeverity(input, rule.Severity) : RuleSeverity.Minor;
        var verb = input.IsModelAnswer ? "Translate" : "Consider translating";
        // The rule's own map plus the owner glossary extras (QD, QOD, ... — 9 Oct 2026) that no rulebook map lists.
        var entries = mapEl.EnumerateObject().Select(p => (Name: p.Name, English: p.Value.GetString() ?? "")).ToList();
        foreach (var extra in ClinicalAbbreviationGlossary.ExpansionExtras)
        {
            if (!entries.Any(e => string.Equals(e.Name, extra.Token, StringComparison.OrdinalIgnoreCase)))
                entries.Add((extra.Token, extra.English));
        }
        foreach (var (name, english) in entries)
        {
            // Optometry writes OD / OS / OU for the right eye, left eye and both eyes. Reading
            // those as "once a day" would fail a correct optometry letter, so the eye abbreviations
            // stand down for that profession — the frequency tokens (prn, bd, tds, ...) still apply.
            var isOd = IsEyeLateralityToken(name);
            if (isOd && input.Profession == ExamProfession.Optometry) continue;
            // A token is never the start of a longer dotted one ("q.d" inside "q.d.s", "o.d" inside "q.o.d"):
            // QD, QDS, QID and QOD are different instructions and must never be read as each other.
            var re = new Regex($@"(?<![A-Za-z])(?<![A-Za-z]\.){Regex.Escape(name)}(?![A-Za-z])(?!\.[A-Za-z])", RegexOptions.IgnoreCase);
            Match? m = null;
            foreach (Match candidate in re.Matches(s.Body))
            {
                // OD beside an eye cue is the right eye (oculus dexter), not "once a day".
                if (isOd && ClinicalAbbreviationGlossary.IsEyeContext(s.Body, candidate.Index)) continue;
                m = candidate;
                break;
            }
            if (m is not null)
                yield return new LintFinding(rule.Id, severity,
                    $"{verb} the prescription abbreviation \"{name}\" into plain English (\"{english}\").",
                    Quote: m.Value, Start: m.Index, End: m.Index + m.Length,
                    FixSuggestion: english);
        }
        // "q6h" / "q 8 h" style shorthand is not a fixed token list, so it is matched by shape.
        foreach (Match m in LatinEveryNHoursRe.Matches(s.Body))
        {
            var hours = m.Groups["h"].Value;
            yield return new LintFinding(rule.Id, severity,
                $"{verb} the prescription abbreviation \"{m.Value.Trim()}\" into plain English (\"every {SpellSmallNumber(hours)} hours\").",
                Quote: m.Value.Trim(), Start: m.Index, End: m.Index + m.Length,
                FixSuggestion: $"every {SpellSmallNumber(hours)} hours");
        }
    }

    private static readonly Regex LatinEveryNHoursRe =
        new(@"(?<![A-Za-z])q\.?\s?(?<h>\d{1,2})\s?h(?:rs?)?(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Only "od" is ambiguous: omni die (once a day) in a prescription, oculus dexter (right eye) in
    // optometry. "os"/"ou" are eye terms only and are not in the frequency map at all.
    private static bool IsEyeLateralityToken(string token) =>
        token.Replace(".", "").Equals("od", StringComparison.OrdinalIgnoreCase);

    private static string SpellSmallNumber(string digits) => digits switch
    {
        "1" => "one", "2" => "two", "3" => "three", "4" => "four", "6" => "six",
        "8" => "eight", "12" => "twelve", "24" => "twenty-four",
        _ => digits,
    };

    // R12.1 — an isolated contraction is a Genre/Style note, not a catastrophic
    // grammar failure (rulebook DH-W-044 / G-W-117, FINAL MASTER 2026-08-31).
    // Still worth flagging, but downgraded to RuleSeverity.Minor regardless of
    // rule.Severity, matching the established DetectBodyLength advisory pattern
    // above — non-blocking. Cap of 5 findings unchanged.
    private static IEnumerable<LintFinding> DetectContractions(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var re = new Regex(@"\b(?:don't|can't|won't|isn't|aren't|doesn't|didn't|wasn't|weren't|hasn't|haven't|hadn't|I'm|I've|I'll|she's|he's|it's|we're|they're|you're|you'd|we'd|they'd|I'd|we've|they've|you've|couldn't|wouldn't|shouldn't)\b",
            RegexOptions.IgnoreCase);
        var count = 0;
        foreach (Match m in re.Matches(s.Body))
        {
            yield return new LintFinding(rule.Id, RuleSeverity.Minor,
                $"Contraction \"{m.Value}\" is a Genre/Style note — OET letters conventionally avoid it, but an isolated instance is not an automatic failure.",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
            if (++count >= 5) yield break;
        }
    }

    private static IEnumerable<LintFinding> DetectConditionsLowercase(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        string[] forbidden = { "Hypertension", "Asthma", "Diabetes Mellitus", "Gastroenteritis", "Bronchial Asthma", "Myocardial Infarction" };
        foreach (var term in forbidden)
        {
            var re = new Regex($@"(?<![A-Za-z]){Regex.Escape(term)}(?![a-z])");
            var m = re.Match(s.Body);
            if (m.Success)
                yield return new LintFinding(rule.Id, rule.Severity,
                    $"Medical condition '{m.Value}' should be lowercase in running text.",
                    Quote: m.Value, Start: m.Index, End: m.Index + m.Length,
                    FixSuggestion: m.Value.ToLowerInvariant());
        }
    }

    // however / therefore / thus / consequently / in addition as clause
    // joiners: see DetectLinkerRunOn (Rev8.cs). Correct either after a
    // semicolon ("...; however, ...") or starting a new sentence ("... .
    // However, ..."); only a genuine run-on or comma splice joining two
    // complete clauses is an error — adverbial/parenthetical use ("He was
    // therefore referred", "He did not, however, attend") is standard English
    // and is never flagged (Addendum Rev8 §3: "Do not mechanically apply this
    // pattern when the surrounding grammar does not contain two complete
    // clauses").

    // Owner decision (Writing Rule Enforcement Addendum Rev5 governance
    // reply, 10 Sep 2026, §6 "Discharge introduction"): do not require one
    // exact verbatim sentence. The intro must (a) function as an
    // update/discharge communication — mentioning discharge/admission or an
    // explicit "update" framing is enough; the word "discharge" itself is
    // not mandatory when admission/date-range context already makes the
    // episode's conclusion clear — and (b) not rely on routine-referral-only
    // phrasing ("I am writing to refer...") with no discharge/admission
    // framing at all. Verified against all 21 audit-flagged discharge
    // letters under the old exact-phrase rule: every one already uses
    // equivalent professional wording and passes this check; none was a
    // genuine violation.
    private static readonly Regex DischargeFunctionRe = new(
        @"\b(discharg\w*|writing to update|admitted|admission)\b", RegexOptions.IgnoreCase);

    private static readonly Regex RoutineReferralOnlyPhraseRe = new(
        @"^\s*I am writing to refer\b", RegexOptions.IgnoreCase);

    private static IEnumerable<LintFinding> DetectDischargeIntroTemplate(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!string.Equals(input.LetterType, "discharge", StringComparison.OrdinalIgnoreCase)) yield break;
        var intro = s.BodyParagraphs.Count > 0 ? s.BodyParagraphs[0] : "";
        if (RoutineReferralOnlyPhraseRe.IsMatch(intro) && !DischargeFunctionRe.IsMatch(intro))
        {
            yield return new LintFinding(rule.Id, rule.Severity,
                "Discharge intro uses routine-referral wording ('I am writing to refer...') without identifying this as a discharge/update communication.");
            yield break;
        }
        if (!DischargeFunctionRe.IsMatch(intro))
            yield return new LintFinding(rule.Id, rule.Severity,
                "Discharge intro must clearly identify this as an update/discharge communication (mention discharge, admission, or 'writing to update ...'). Equivalent professional wording is fine — an exact template sentence is not required.");
    }

    // FINAL MASTER Writing Rulebook v1.0 (31 Aug 2026), §8 provenance audit:
    // R14.4 is OVERRIDDEN_OR_CORRECTED — "Social/family/past history can be
    // relevant to discharge if it changed or affects ongoing care; do not
    // exclude categorically." A deterministic detector cannot judge
    // relevance, so it must not deduct. Intentionally inert no-op.
    private static IEnumerable<LintFinding> DetectDischargeOmits(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        yield break;
    }

    private static IEnumerable<LintFinding> DetectDischargeAdmittedWith(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!string.Equals(input.LetterType, "discharge", StringComparison.OrdinalIgnoreCase)) yield break;
        var m = Regex.Match(input.LetterText, @"\bwas presented\b", RegexOptions.IgnoreCase);
        if (m.Success)
            yield return new LintFinding(rule.Id, rule.Severity,
                "'Was presented' is incorrect. Use 'was admitted to [hospital] with [condition]'.",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
    }

    // Non-prescribing allied-health professions (Rev5 audit, 10 Sep 2026):
    // dietetics, occupational therapy, speech pathology and physiotherapy
    // discharge plans are legitimately non-pharmacological (diet/exercise/
    // equipment plans, not medication doses) — 6 real production discharge
    // letters across these 4 professions were flagged for lacking
    // "medications with doses" that were never clinically relevant to their
    // discharge plan (physiotherapy example added after the same pattern
    // recurred for Mr Ryan Cooper's exercise-only discharge). Only the
    // post-discharge-instructions half of the check applies to them.
    // A dose can only be demanded when the source records one. A discharge whose only medication is an
    // undosed advisory product ("preservative-free lubricants up to four times daily as required") cannot
    // state a dose without inventing it, which the owner's authority chain forbids (Helen Morris, optometry).
    // With no notes supplied the original demand stands.
    private static bool SourceRecordsDose(string? caseNotes)
        => caseNotes is null
           || Regex.IsMatch(caseNotes, @"\d+(?:\.\d+)?\s*(?:mg|mcg|micrograms?|ml|units?|IU|g)\b", RegexOptions.IgnoreCase);

    private static readonly HashSet<ExamProfession> NonPrescribingProfessions = new()
    {
        ExamProfession.Dietetics, ExamProfession.OccupationalTherapy, ExamProfession.SpeechPathology,
        ExamProfession.Physiotherapy,
    };

    private static IEnumerable<LintFinding> DetectDischargePlanPresent(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (!string.Equals(input.LetterType, "discharge", StringComparison.OrdinalIgnoreCase)) yield break;
        var hasInstr = Regex.IsMatch(s.Body, @"\b(follow[- ]up|review|advised|should|must|recommend)", RegexOptions.IgnoreCase);
        if (NonPrescribingProfessions.Contains(input.Profession) || !SourceRecordsDose(input.CaseNotesText))
        {
            if (!hasInstr)
                yield return new LintFinding(rule.Id, CandidateAtMostMajor(input, rule.Severity),
                    "Discharge plan paragraph must contain post-discharge instructions.");
            yield break;
        }
        // \bmg\b never matched the no-space dose notation used throughout the
        // catalogue ("Neurontin 100mg") — \b requires a \w/\W transition, and
        // digit->letter inside "100mg" isn't one. Root-cause fix (Rev5 audit,
        // 10 Sep 2026): match the unit directly after a number too.
        var hasMeds = Regex.IsMatch(s.Body, @"\d+\s*(mg|mcg|ml)\b|\b(tablet|capsule|prescribed|discharged? with|dose)\b", RegexOptions.IgnoreCase);
        if (!hasMeds || !hasInstr)
            yield return new LintFinding(rule.Id, CandidateAtMostMajor(input, rule.Severity),
                "Discharge plan paragraph must contain medications with doses AND post-discharge instructions.");
    }

    // FINAL MASTER Writing Rulebook v1.0 (31 Aug 2026), §8 provenance audit:
    // R15.2 is OVERRIDDEN_OR_CORRECTED — "Technicality should match the
    // recipient. Allied-health professionals may understand clinical
    // terminology; explain/simplify for the actual reader." A fixed word
    // list cannot judge the actual reader, so it must not deduct.
    // Intentionally inert no-op; register is judged by the AI assessor,
    // which sees the task recipient.
    private static IEnumerable<LintFinding> DetectNonMedicalJargon(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        yield break;
    }

    private static IEnumerable<LintFinding> DetectSentenceLength(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var max = 30;
        if (rule.Params.HasValue && rule.Params.Value.TryGetProperty("maxWords", out var mx) && mx.TryGetInt32(out var m)) max = m;
        var c = 0;
        foreach (var sentence in Regex.Split(s.Body, @"(?<=[.!?])\s+"))
        {
            var wc = Regex.Matches(sentence, @"\b[\w'-]+\b").Count;
            if (wc > max)
            {
                yield return new LintFinding(rule.Id, rule.Severity,
                    $"Sentence is {wc} words — aim for 15–25. Split to improve clarity.",
                    Quote: sentence.Length > 80 ? sentence[..80] + "…" : sentence);
                if (++c >= 3) yield break;
            }
        }
    }

    private static IEnumerable<LintFinding> DetectLinkerDensity(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var max = 2;
        if (rule.Params.HasValue && rule.Params.Value.TryGetProperty("maxPerParagraph", out var mp) && mp.TryGetInt32(out var m)) max = m;
        var linkerRe = new Regex(@"\b(however|therefore|thus|in addition|moreover|furthermore|consequently|nonetheless|nevertheless|subsequently)\b",
            RegexOptions.IgnoreCase);
        foreach (var p in s.BodyParagraphs)
        {
            var count = linkerRe.Matches(p).Count;
            if (count > max)
                yield return new LintFinding(rule.Id, rule.Severity,
                    $"Paragraph uses {count} linkers. Max {max} per paragraph.");
        }
    }

    // ---------------------------------------------------------------------
    // Newly ported detectors (mirror lib/rulebook/writing-rules.ts)
    // ---------------------------------------------------------------------

    // R05.2 — address must not have trailing commas / full stops on any line
    private static IEnumerable<LintFinding> DetectAddressPunctuation(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var boundary = s.DateIndex ?? s.SalutationIndex ?? s.Lines.Length;
        for (int i = 0; i < boundary && i < s.Lines.Length; i++)
        {
            var trimmed = s.Lines[i].Trim();
            if (trimmed.Length == 0) continue;
            if (Regex.IsMatch(trimmed, @"[,.]$"))
            {
                yield return new LintFinding(rule.Id, rule.Severity,
                    $"Address line contains punctuation: \"{trimmed}\". No commas or full stops in the address.",
                    Quote: trimmed);
                continue;
            }
            // Owner addendum OA-11 (14 Sep 2026): address components are
            // copied from the task onto separate lines. A comma JOINING two
            // components on one line — "Elsternwick, Vic 3185" — collapses
            // the line structure and is a Model Answer layout failure;
            // candidates keep the lighter trailing-punctuation check.
            if (input.IsModelAnswer && Regex.IsMatch(trimmed, @",\s+\S"))
                yield return new LintFinding(rule.Id, ModeSeverity(input, RuleSeverity.Major),
                    $"Address components must sit on separate lines: \"{trimmed}\" joins two components with a comma. Copy each component from the task onto its own line.",
                    Quote: trimmed);
        }
    }

    // R06.8 — Re: line must not contain "Age:" (capitalised). 'aged 40' lowercase is OK.
    private static IEnumerable<LintFinding> DetectReLineAgeDob(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.ReLineIndex is null) yield break;
        var reLine = s.Lines[s.ReLineIndex.Value];
        if (Regex.IsMatch(reLine, @"\bAge\s*:", RegexOptions.IgnoreCase))
            yield return new LintFinding(rule.Id, rule.Severity,
                "Use 'aged 40' (lowercase, no colon) not 'Age: 40' in the Re: line.",
                Quote: reLine.Trim());
    }

    // R06.12 — Yours capitalisation + spelling
    private static IEnumerable<LintFinding> DetectYoursSincerelyCapitalisation(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.YoursIndex is null) yield break;
        var yours = s.Lines[s.YoursIndex.Value].Trim();
        // Lowercase 'yours' is wrong (port of TS check)
        if (Regex.IsMatch(yours, @"^yours\s+(sincerely|faithfully)", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(yours, @"^Yours\s+(sincerely|faithfully)"))
        {
            yield return new LintFinding(rule.Id, rule.Severity,
                "Capitalise 'Yours' (capital Y, lowercase s in 'sincerely').",
                Quote: yours);
            yield break;
        }
        // Misspellings of 'sincerely' / 'faithfully'
        if (Regex.IsMatch(yours, @"sincerly|sincerley|sincrely|faithfuly", RegexOptions.IgnoreCase))
            yield return new LintFinding(rule.Id, rule.Severity,
                "Check spelling of the closing phrase (S-I-N-C-E-R-E-L-Y).",
                Quote: yours);
    }

    // R07.1 — intro paragraph must not exceed maxSentences (default 3)
    private static IEnumerable<LintFinding> DetectIntroSentenceCount(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.SalutationIndex is null || s.BodyParagraphs.Count == 0) yield break;
        var max = 3;
        if (rule.Params.HasValue && rule.Params.Value.ValueKind == System.Text.Json.JsonValueKind.Object
            && rule.Params.Value.TryGetProperty("maxSentences", out var ms) && ms.TryGetInt32(out var mv))
            max = mv;
        var intro = s.BodyParagraphs[0];
        var sentences = Regex.Split(intro, @"(?<=[.!?])\s+")
            .Where(x => x.Trim().Length > 0)
            .Count();
        if (sentences > max)
            yield return new LintFinding(rule.Id, rule.Severity,
                $"Introduction has {sentences} sentences. Keep it to {max} maximum.");
    }

    // R09.7 — patient-initiated referral phrase
    private static IEnumerable<LintFinding> DetectClosurePatientRequest(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (input.CaseNotesMarkers?.PatientInitiatedReferral != true) yield break;
        // A candidate may state the request any natural way ("at the request of", "as requested by",
        // "asked to be referred"); a Model Answer keeps the original two forms.
        var requestForms = input.IsModelAnswer
            ? @"\bat (his|her|mr|ms|mrs|miss|dr) .*?(\brequest|\bown request)\b|upon (his|her) request"
            : @"\bat (his|her|their|mr|ms|mrs|miss|dr|the) .*?(\brequest|\bown request)\b|\b(?:upon|on) (?:his|her|their) (?:own )?request\b|\bas requested by\b|\brequested (?:this|the|a) referral\b|\b(?:asked|wishes|wished|requested) (?:to be referred|for (?:a )?referral)\b";
        if (!Regex.IsMatch(input.LetterText, requestForms, RegexOptions.IgnoreCase))
            yield return new LintFinding(rule.Id, rule.Severity,
                "Patient-initiated referral — include 'upon his/her request' or 'at [Name]'s request'.");
    }

    // R09.8 — consent statement
    private static IEnumerable<LintFinding> DetectClosureConsent(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (input.CaseNotesMarkers?.ConsentDocumented != true) yield break;
        // Cross-profession repair (18 Sep 2026): only the SINGULAR "has consented" counted, so
        // Kevin Brown's notes — "Parents consented to referral to the family doctor" — could be
        // stated faithfully only as "his parents have consented", which failed. The passing text
        // the stored answer had used instead was an invented sentence ("Kevin has been informed of
        // the diagnosis and management plan"). Plural consent, and consent recorded as obtained,
        // now count.
        if (!Regex.IsMatch(input.LetterText,
            @"\b(fully informed|ha(?:s|ve) consented|consent was obtained|ha(?:s|ve) been informed|aware of (his|her|their) (diagnosis|management)|signed\b[^.]{0,40}\bconsent)\b",
            RegexOptions.IgnoreCase))
            yield return new LintFinding(rule.Id, rule.Severity,
                "Consent was documented in case notes — include the consent statement in closure.");
    }

    // R09.9 — blank line before "Yours sincerely,"
    private static IEnumerable<LintFinding> DetectBlankBeforeClosing(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.YoursIndex is null || s.YoursIndex.Value == 0) yield break;
        var prev = s.Lines[s.YoursIndex.Value - 1];
        if (prev.Trim().Length > 0)
            yield return new LintFinding(rule.Id, rule.Severity,
                "Leave one blank line between the last body paragraph and 'Yours sincerely,'.");
    }

    // R10.5 — "since" requires present perfect
    //
    // False-positive fix (2026-09-07): the subject alternation is
    // case-insensitive, so "[A-Z][a-z]+" matches ANY word under
    // RegexOptions.IgnoreCase -- including "has" itself. That let the
    // "had" inside a perfectly correct "has had hypertension since 2016"
    // be captured as a standalone past-simple subject+verb ("has" as
    // subject, "had" as verb), flagging grammatically correct text.
    // The negative lookbehind excludes "had" when it is itself preceded
    // by "has "/"have " (i.e. already part of present-perfect "has had"),
    // while still catching genuine past-simple "X had Y since ..." errors.
    private static IEnumerable<LintFinding> DetectSinceRequiresPresentPerfect(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var re = new Regex(
            @"\b(?:she|he|they|the patient|[A-Z][a-z]+(?:\s+[A-Z][a-z]+)?)\s+(?<!has\s)(?<!have\s)(had|has)\s+([a-z]+)\s+since\b",
            RegexOptions.IgnoreCase);
        foreach (Match m in re.Matches(s.Body))
        {
            if (string.Equals(m.Groups[1].Value, "had", StringComparison.OrdinalIgnoreCase))
                yield return new LintFinding(rule.Id, rule.Severity,
                    "With 'since', use present perfect ('has had X since ...'), not past simple.",
                    Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
        }
    }

    // R10.6 — "for [duration]" requires present perfect
    private static IEnumerable<LintFinding> DetectForDurationRequiresPresentPerfect(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var re = new Regex(
            @"\b(she|he|they)\s+had\s+(?!(?:been|had)\b)([a-z ]+?)\s+for\s+(\d+|one|two|three|four|five|six|seven|eight|nine|ten)\s+(years?|months?|weeks?|days?)\b",
            RegexOptions.IgnoreCase);
        foreach (Match m in re.Matches(s.Body))
        {
            yield return new LintFinding(rule.Id, rule.Severity,
                "With 'for [duration]', use present perfect ('has had X for Y').",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
        }
    }

    // R10.8 — present perfect for surgery is valid when no finished-time marker is
    // stated (rulebook G-W-021, FINAL MASTER 2026-08-31): "He has undergone cataract
    // surgery and is recovering well" is correct present-perfect usage when the
    // result still has current/ongoing relevance. Past simple is required only when
    // a specific finished-time expression accompanies the mention (a year, "ago",
    // "in <Month>", "on <date>", "last <year/month/week>") — pairing present
    // perfect with a stated finished time is the actual error, not present-perfect
    // phrasing on its own.
    private static readonly Regex SurgeryFinishedTimeRegex = new(
        @"\b((19|20)\d{2}|ago|in\s+(January|February|March|April|May|June|July|August|September|October|November|December)|on\s+(the\s+)?\d{1,2}(st|nd|rd|th)?|last\s+(year|month|week))\b",
        RegexOptions.IgnoreCase);

    private static IEnumerable<LintFinding> DetectSurgeryPastSimple(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var re = new Regex(
            @"\bhas\s+had\s+(a\s+|an\s+)?([a-z]+(?:ectomy|otomy|ostomy|plasty)|surgery|operation)\b",
            RegexOptions.IgnoreCase);
        var m = re.Match(s.Body);
        if (!m.Success) yield break;

        // Only flag when a finished-time marker appears in a short window right
        // after the matched phrase — that combination is the genuine error.
        var windowStart = m.Index + m.Length;
        var windowEnd = Math.Min(s.Body.Length, windowStart + 40);
        var window = s.Body[windowStart..windowEnd];
        if (!SurgeryFinishedTimeRegex.IsMatch(window)) yield break;

        yield return new LintFinding(rule.Id, rule.Severity,
            "Present perfect combined with a finished-time marker (a year, 'ago', a specific date) is inconsistent: use past simple, e.g. 'had a cholecystectomy in 2018'. Present perfect alone ('has had surgery') is fine when no finished time is stated.",
            Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
    }

    // R10.10 — "X ago" requires past simple
    private static IEnumerable<LintFinding> DetectAgoRequiresPastSimple(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var re = new Regex(
            @"\bhas\s+(\w+ed)\s+(\d+|one|two|three|four|five|six|seven|eight|nine|ten)\s+(years?|months?|weeks?|days?)\s+ago\b",
            RegexOptions.IgnoreCase);
        var m = re.Match(s.Body);
        if (m.Success)
            yield return new LintFinding(rule.Id, rule.Severity,
                "'X ago' always takes past simple, not present perfect. Write 'She presented 3 weeks ago.'",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
    }

    // R05.5 — date format consistency. Distinguishes DD/MM/YYYY (slash-numeric),
    // DD.MM.YYYY (dot-numeric), "1 January 2024" (day-first long), and
    // "January 1, 2024" (month-first long). Global Model Answer Formatting &
    // Sign-Off addendum (owner, 2026-09-06), §2: one consistent style per
    // letter; date/address ordering is unaffected. If two or more distinct
    // styles appear in the same letter, flag major.
    // Month names only — "Hypertension 2010" or "Suite 32" must never be
    // read as a written date.
    private const string MonthNamePattern =
        "(?:January|February|March|April|May|June|July|August|September|October|November|December|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)";

    private static IEnumerable<LintFinding> DetectDateFormatConsistent(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        // Rev8: two-digit-year numeric dates (the Weir "11.08.14" defect) are a
        // style family too; previously only 4-digit years were classified, so
        // "11.08.14" + "13 June 2020" in one letter went unflagged.
        var re = new Regex(
            @"(?<![\d.\/\-])(\d{1,2}\/\d{1,2}\/'?\d{2,4}|\d{1,2}\.\d{1,2}\.'?\d{2,4}|\d{1,2}-\d{1,2}-'?\d{2,4}|\d{1,2}(?:st|nd|rd|th)?\s+" + MonthNamePattern + @",?\s+'?\d{2,4}|" + MonthNamePattern + @"\s+\d{1,2}(?:st|nd|rd|th)?,?\s+\d{4})(?![\d.\/\-]\d)",
            RegexOptions.IgnoreCase);
        var hasSlash = false;
        var hasDot = false;
        var hasDash = false;
        var hasDayFirstLong = false;
        var hasMonthFirstLong = false;
        foreach (Match m in re.Matches(input.LetterText))
        {
            if (m.Value.Contains('/')) hasSlash = true;
            else if (Regex.IsMatch(m.Value, @"^\d{1,2}\.\d")) hasDot = true;
            else if (Regex.IsMatch(m.Value, @"^\d{1,2}-\d")) hasDash = true;
            else if (char.IsDigit(m.Value[0])) hasDayFirstLong = true;
            else hasMonthFirstLong = true;
        }
        var styles = (hasSlash ? 1 : 0) + (hasDot ? 1 : 0) + (hasDash ? 1 : 0) + (hasDayFirstLong ? 1 : 0) + (hasMonthFirstLong ? 1 : 0);
        if (styles > 1)
            yield return new LintFinding(rule.Id, RuleSeverity.Major,
                input.IsModelAnswer
                    ? "Date format must be consistent throughout the letter. Pick ONE style (fully written, slash, or dot) and use it for every date."
                    : "House consistency (WA-10): this letter mixes date styles. Slash, written and dot styles are all acceptable; using one of them for every date reads more consistently. This is not a grammar error.");
    }

    // ---------------------------------------------------------------------
    // Global Model Answer Formatting & Sign-Off Rules (owner addendum,
    // 2026-09-06). Mandatory, system-wide; supersedes any conflicting
    // generated output or earlier implementation behaviour. Applied via the
    // always-on builtin battery in Lint() above, so these three checks run
    // for every profession/letter-type without any rulebook-JSON change.
    // ---------------------------------------------------------------------

    // §1 — no round/square/curly brackets or placeholder brackets anywhere in
    // the final letter (e.g. "[Name]", "(Medical Practitioner)", "{Surname}").
    // Zero tolerance. Owner clarification (Writing Rule Enforcement Addendum
    // Rev5, 10 Sep 2026, §4): curly braces were missing from the original
    // round/square-only pattern — a genuine gap, since a template
    // placeholder like "{Surname}" slipped past undetected.
    private static IEnumerable<LintFinding> DetectNoBrackets(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var count = 0;
        // Paper-Based transcripts carry the reader's own markers ("[?]", "[crossed out: ...]"); they are not
        // the candidate's brackets. Blanked with spaces of the same length so offsets stay true.
        var scan = Regex.Replace(input.LetterText, @"\[(?:\?|illegible|unclear)\]", m => new string(' ', m.Length));
        scan = Regex.Replace(scan, @"\[crossed out:[^\]]*\]", m => new string(' ', m.Length), RegexOptions.IgnoreCase);
        foreach (Match m in Regex.Matches(scan, @"[()\[\]{}]"))
        {
            var start = Math.Max(0, m.Index - 20);
            var end = Math.Min(input.LetterText.Length, m.Index + 20);
            yield return new LintFinding(rule.Id, rule.Severity,
                "No brackets, parentheses, or placeholder brackets are allowed anywhere in the final letter. Rewrite the bracketed content naturally.",
                Quote: input.LetterText[start..end].Trim(), Start: m.Index, End: m.Index + m.Length);
            if (++count >= 5) yield break;
        }
    }

    // §3 — never write "DOB not provided"/"age not given" etc. Omit entirely
    // if unavailable; never present it as a hedge phrase.
    private static IEnumerable<LintFinding> DetectDobAgeForbiddenPhrase(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var m = Regex.Match(input.LetterText,
            @"\b(DOB|date of birth|age)\s*(is\s+)?(not\s+(provided|given|available|stated|known)|unknown)\b",
            RegexOptions.IgnoreCase);
        if (m.Success)
            yield return new LintFinding(rule.Id, rule.Severity,
                "Do not write hedge phrases like 'DOB not provided'. Omit DOB entirely if unavailable, or state the age naturally without brackets.",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
    }

    private static readonly Regex SignoffTitleNamePattern = new(@"\b(Dr|Mr|Mrs|Ms|Mx|Miss)\.?\s+[A-Z][a-zA-Z'-]+");
    private static readonly HashSet<string> SignoffRoleWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "doctor", "nurse", "charge", "staff", "registered", "pharmacist", "physiotherapist", "dentist",
        "radiographer", "podiatrist", "dietitian", "occupational", "therapist", "optometrist", "speech",
        "pathologist", "language", "veterinarian", "veterinary", "surgeon", "practitioner", "general",
        "medical", "midwife", "clinician", "consultant", "specialist", "paramedic", "technician", "officer",
        "assistant", "associate", "senior", "junior",
    };
    private static readonly Regex SignoffOrgOrContactPattern = new(
        @"\b(hospital|clinic|centre|center|unit|department|ward|surgery|health\s?care|nhs|street|road|avenue|lane|drive)\b" +
        @"|[\w.+-]+@[\w-]+\.[\w.-]+|\b\d{3,}[\s-]?\d{3,}\b",
        RegexOptions.IgnoreCase);

    // §4 — the sign-off after "Yours sincerely/faithfully," must be the
    // professional designation ONLY: no invented writer name, no fabricated
    // surname, no hospital/department/address/phone/email beneath it.
    private static IEnumerable<LintFinding> DetectSignoffNoInventedName(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (s.YoursIndex is null) yield break;
        var sigLines = s.Lines.Skip(s.YoursIndex.Value + 1)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();
        if (sigLines.Count == 0) yield break;

        var sigBlock = string.Join(" | ", sigLines);
        var titleName = SignoffTitleNamePattern.Match(sigBlock);
        if (titleName.Success && !(input.TaskText?.Contains(titleName.Value, StringComparison.Ordinal) ?? false))
        {
            yield return new LintFinding(rule.Id, rule.Severity,
                "Sign-off must not include an invented writer name or title (e.g. 'Dr Reynolds'). Use the professional designation only (e.g. 'Doctor'), unless the case notes explicitly give the writer's real name.",
                Quote: titleName.Value);
            yield break;
        }

        foreach (var line in sigLines)
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var looksLikeBareName = words.Length is 2 or 3
                && words.All(w => Regex.IsMatch(w, @"^[A-Z][a-zA-Z'-]*$"))
                && !words.Any(w => SignoffRoleWords.Contains(w));
            // Rule 3: the writer's exact name is allowed when the task supplies it ("You are the GP, Dr Ivan Henjak").
            if (looksLikeBareName && !(input.TaskText?.Contains(line, StringComparison.Ordinal) ?? false))
            {
                yield return new LintFinding(rule.Id, rule.Severity,
                    "Sign-off looks like an invented personal name. Use the professional designation only (e.g. 'Doctor', 'Charge Nurse'), not a name.",
                    Quote: line);
                yield break;
            }
        }

        foreach (var line in sigLines)
        {
            if (SignoffOrgOrContactPattern.IsMatch(line))
            {
                yield return new LintFinding(rule.Id, rule.Severity,
                    "Do not add the hospital, clinic, department, unit, organisation, address, phone number, or email beneath the sign-off. The default signature line is the professional designation only.",
                    Quote: line);
                yield break;
            }
        }
    }

    // R05.6 / OWN-W-003 — year not abbreviated. Rev8 root-cause fix: the old
    // pattern only covered SLASH dates and then excused any match containing
    // "19"/"20" anywhere (so "01/01/19" and "11/08/20" passed); dot dates
    // ("11.08.14" — the live Weir Model Answer) and dash dates were never
    // checked at all.
    private static readonly Regex AbbreviatedYearRe = new(
        @"(?<![\d.\/\-])\d{1,2}([\/.\-])\d{1,2}\1'?\d{2}(?![\d])" +
        @"|\b" + MonthNamePattern + @"\s+'\d{2}\b" +
        @"|\b\d{1,2}(?:st|nd|rd|th)?\s+" + MonthNamePattern + @",?\s+'?\d{2}(?!\d)",
        RegexOptions.IgnoreCase);

    private static IEnumerable<LintFinding> DetectYearNotAbbreviated(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        var count = 0;
        foreach (Match m in AbbreviatedYearRe.Matches(input.LetterText ?? string.Empty))
        {
            yield return new LintFinding(rule.Id, input.IsModelAnswer ? RuleSeverity.Critical : rule.Severity,
                $"Do not abbreviate the year in \"{m.Value}\" — write the full four-digit year.",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
            if (++count >= 5) yield break;
        }
    }

    // FINAL MASTER Writing Rulebook v1.0 (31 Aug 2026), §8 provenance audit:
    // R01.5 is OVERRIDDEN_OR_CORRECTED — "Suspected cancer does not
    // automatically define task type independently of the task/context;
    // preserve urgency exactly as supported." Urgency follows the writing
    // task, which a letter-only detector cannot see. Intentionally inert
    // no-op; urgency is judged by the AI assessor from task + case notes.
    private static IEnumerable<LintFinding> DetectCancerSuspectedUrgent(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        yield break;
    }

    private static IEnumerable<LintFinding> DetectVisitContentTense(OetRule rule, WritingLintInput input, LetterStructure s)
    {
        if (string.IsNullOrWhiteSpace(s.Body)) yield break;
        // Owner Clarifications Addendum (14 Sep 2026, §4.1/§4.3): the canonical
        // referral introduction defines the patient with the present perfect
        // ("Mr Weir, who has presented with features suggestive of ...") and
        // house rule 8 explicitly allows present perfect in the introduction.
        // The visit-content tense rule therefore applies from the SECOND body
        // paragraph onward — narrative visit prose, never the opening.
        var verbs = "presented|examined|prescribed|admitted|referred|advised|counselled|reviewed|commenced|attended";
        var re = new Regex(@"\b(has|have|had)\s+(?:been\s+)?(" + verbs + @")\b", RegexOptions.IgnoreCase);
        var introLength = s.BodyParagraphs.Count > 0 ? s.BodyParagraphs[0].Length : 0;
        var hits = 0;
        foreach (Match m in re.Matches(s.Body))
        {
            if (m.Index < introLength) continue;
            if (!input.IsModelAnswer)
            {
                // Candidate lane (owner handoff, 6 Oct 2026, section 3): present perfect can be correct
                // ("I have advised ..."), and past perfect ("had advised") is valid, so judge the clause,
                // not the verb pair. Only has/have + participle WITH a finished-time marker in the same
                // clause is the real inconsistency, and never in the first person.
                if (string.Equals(m.Groups[1].Value, "had", StringComparison.OrdinalIgnoreCase)) continue;
                var before = s.Body[Math.Max(0, m.Index - 8)..m.Index];
                if (Regex.IsMatch(before, @"\b(?:I|we)\s+$", RegexOptions.IgnoreCase)) continue;
                var windowStart = m.Index + m.Length;
                var clause = s.Body[windowStart..Math.Min(s.Body.Length, windowStart + 60)];
                var clauseEnd = clause.IndexOfAny(new[] { '.', ';', '!', '?', '\n' });
                if (clauseEnd >= 0) clause = clause[..clauseEnd];
                if (!SurgeryFinishedTimeRegex.IsMatch(clause)
                    && !Regex.IsMatch(clause, @"\byesterday\b", RegexOptions.IgnoreCase)) continue;
                yield return new LintFinding(rule.Id, RuleSeverity.Minor,
                    $"\"{m.Value}\" is used with a finished time; use past simple for something that happened at a stated time.",
                    Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
                if (++hits >= 3) yield break;
                continue;
            }
            yield return new LintFinding(rule.Id, rule.Severity,
                $"Visit content should use past simple. \"{m.Value}\" looks like present perfect.",
                Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
            hits++;
            if (hits >= 3) yield break;
        }
    }

    private static IEnumerable<LintFinding> DetectNumericalValuesHaveUnits(OetRule rule, WritingLintInput input, LetterStructure s)
    {
    var keywords = new[]
    {
        "glucose",
        "hba1c",
        "temperature",
        "blood pressure",
        "pulse",
        "heart rate",
        "respiratory rate",
        "weight",
        "height",
        "BMI",
        "haemoglobin",
        "sodium",
        "potassium",
        "creatinine"
    };
        // /min (pulse/respiratory rate) and a bare X/Y ratio (blood pressure,
        // conventionally never needs "mmHg" spelled out) each already carry
        // their own implicit unit \u2014 added 2026-09-06 after this flagged
        // "pulse 66/min" and "blood pressure 120/60" as missing a unit.
        // The bare alternatives used to be unanchored, so the letter "g" inside
        // the KEYWORD itself satisfied the check: glucose, haemoglobin, weight
        // and height could never fire. Word boundaries make every keyword live.
        var unitRe = new Regex(@"(mmol\/l|mg\/dl|g\/dl|g\/l|kg\/m|\bmg\b|\bkg\b|\bg\b|\bcm\b|\bmm\b|\bmL\b|mmHg|bpm|breaths\/min|\/min|\u00b0c|celsius|\u00b0f|fahrenheit|mmol|%|\d+\s*\/\s*\d+)", RegexOptions.IgnoreCase);
        var findings = 0;
        foreach (var keyword in keywords)
        {
            // BMI is dimensionless: a candidate is never asked for a unit on it. The Model Answer lane keeps
            // the keyword so its output is unchanged.
            if (!input.IsModelAnswer && keyword == "BMI") continue;
            // False-positive fix (2026-09-07): "[^.\n]{0,30}" excludes '.'
            // entirely, so it stops dead at the DECIMAL POINT in a value
            // like "37.4\u00b0C" or "17.3" -- truncating the snippet to
            // "temperature of 37" before the unit that follows the decimal
            // ever appears, and flagging a value that plainly has one. A
            // '.' is only excluded when it is NOT immediately between two
            // digits (i.e. a genuine sentence end, not a decimal point).
            // 30 characters was too short once the word-boundary fix above
            // brought `weight`, `height`, `glucose` and `haemoglobin` back to
            // life: "her weight, with a body mass index of 32 kg/m2" puts the
            // unit 41 characters after the keyword, so the check reported a
            // perfectly united value as unitless. Widening only ever makes the
            // rule more permissive.
            var re = new Regex(@"\b" + Regex.Escape(keyword) + @"\b(?:\.(?=\d)|[^.\n]){0,48}", RegexOptions.IgnoreCase);
            foreach (Match m in re.Matches(input.LetterText))
            {
                var snippet = m.Value;
                // A digit inside a word is not a value: "blood pressure and
                // HbA1c level were normal" has no number, but the "1" of HbA1c
                // made it look like an unitless result (Sylvia Meadows, Senior
                // Assessor audit 16 Sep 2026). Only a digit that does not
                // follow a letter starts a value.
                if (!Regex.IsMatch(snippet, @"(?<![A-Za-z])\d") || unitRe.IsMatch(snippet))
                {
                    continue;
                }
                // Owner handover 6 Nov 2026 (rule 22a: never invent a unit the source does not supply). "on day 8" is a date, and a
                // Model Answer value the source itself prints without a unit keeps it that way.
                if (input.IsModelAnswer)
                {
                    var values = Regex.Matches(Regex.Replace(snippet, @"\bday\s+\d+\b", " ", RegexOptions.IgnoreCase), @"(?<![A-Za-z\d.])\d+(?:\.\d+)?").Select(v => v.Value).ToList();
                    if (values.Count == 0 || (input.CaseNotesText is { Length: > 0 } source && values.All(v => Regex.IsMatch(source, @"(?<![\d.])" + Regex.Escape(v) + @"(?![\d.]*\d)(?!\s*(?:mmol|mg|g/|kg|cm|mm|mL|mEq|%|\u00b0))", RegexOptions.IgnoreCase))))
                    {
                        continue;
                    }
                }

                yield return new LintFinding(rule.Id, rule.Severity,
                    $"Investigation value missing its unit: \"{snippet.Trim()}\".",
                    Quote: snippet, Start: m.Index, End: m.Index + snippet.Length);
                findings++;
                if (findings >= 3) yield break;
            }
        }
    }

    private static IEnumerable<LintFinding> DetectMarkerDependentNoop(OetRule rule, WritingLintInput input, LetterStructure s)
        => [];

    // Rulebook update (31 Aug 2026): the rulebook JSON's forbiddenPatterns arrays for
    // "next visit" (R08.7/R10.14) and "the patient" (R08.14/R12.2/G-W-112) still contain
    // the legacy regexes (rulebook JSON is out of scope for this change). Those two
    // checkIds' own Detector functions above are already inert no-ops for the same
    // rulebook update, so this generic JSON-driven pattern runner is told to skip the
    // same checkIds — otherwise it would independently re-flag the identical phrase.
    private static readonly HashSet<string> ForbiddenPatternCheckIdsNoLongerEnforced = new(StringComparer.Ordinal)
    {
        "body_forbidden_phrase_next_visit",
        "body_forbidden_phrase_the_patient",
        "body_uses_last_name_only",
    };

    // Forbidden patterns baked into the JSON (not tied to a specific checkId)
    private static IEnumerable<LintFinding> RunForbiddenPatterns(OetRule rule, string text, bool isModelAnswer)
    {
        if (rule.ForbiddenPatterns is null) yield break;
        if (!string.IsNullOrWhiteSpace(rule.CheckId) && ForbiddenPatternCheckIdsNoLongerEnforced.Contains(rule.CheckId))
            yield break;
        foreach (var pat in rule.ForbiddenPatterns)
        {
            Regex re;
            try { re = new Regex(pat, RegexOptions.IgnoreCase); }
            catch { continue; }
            var m = re.Match(text);
            if (m.Success)
            {
                // A candidate reads this message, so it never names the rule id.
                var message = isModelAnswer
                    ? $"Rule {rule.Id}: \"{m.Value}\" violates the pattern."
                    : $"Reword \"{m.Value}\": it does not suit a formal clinical letter.";
                yield return new LintFinding(rule.Id, rule.Severity, message,
                    Quote: m.Value, Start: m.Index, End: m.Index + m.Length);
            }
        }
    }
}
