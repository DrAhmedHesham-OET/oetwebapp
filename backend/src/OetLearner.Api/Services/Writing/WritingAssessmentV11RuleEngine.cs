using System.Text.RegularExpressions;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Writing;

public sealed record WritingAssessmentRuleFinding(
    string RuleId,
    string Category,
    string Severity,
    string Message,
    string? Quote,
    string? FixSuggestion,
    int? StartOffset,
    int? EndOffset,
    string PrimaryCriterionCode,
    string SecondaryCriterionCodesJson = "[]",
    // Ultimate Final §15.1 — every finding states its authority layer and
    // whether it is score-bearing for a candidate or coaching-only house
    // style (the official-vs-house firewall §15.3).
    string ProvenanceTag = WritingProvenanceTags.OwnerModelAnswerCanonical,
    string CandidateBehavior = WritingCandidateBehaviors.CoachingOnly,
    // The detector's own severity before WritingCandidateSeverityPolicy calibrated it for the
    // candidate. Admin audit only (FeatureRecordJson); never shown to a candidate.
    string? EngineSeverity = null,
    // Internal evidence for a scored writing omission (owner GP-handover policy, 18 Dec 2026). Admin audit only.
    string? SourceEvidence = null,
    string? InternalReason = null);

/// <summary>
/// v1.1 adapter around the deterministic Writing Rulebook engine: assigns
/// exactly one primary OET criterion (and a display category) to each
/// <see cref="WritingRuleEngine"/> finding. It adds NO rules of its own, so
/// the candidate grader, the Model Answer generator and the Model Answer
/// validator share one rule set (Writing Rule Enforcement Addendum Rev8 §7).
/// The former house-style battery (semicolon-only R12.9-R12.11, a comma
/// before "for which"/causal "as", R06.10/R06.11 Re:-line naming) was
/// removed: it flagged the owner-correct sentence-initial "However, ..." and
/// the Rev8 Re: form "Mr David Taylor, aged 55". Linker and patient-naming
/// rules are enforced by the engine's Rev8 detectors (linker_comma_and_case,
/// linker_*_punctuation, paragraph_start_patient_name,
/// body_uses_last_name_only, minor_naming_convention).
/// </summary>
public sealed class WritingAssessmentV11RuleEngine(WritingRuleEngine ruleEngine)
{
    private const string DetectorErrorRuleId = "BUILTIN.internal_detector_error";

    public IReadOnlyList<WritingAssessmentRuleFinding> Evaluate(WritingLintInput input)
    {
        var lint = ruleEngine.Lint(input);
        // A crashed detector is an internal fault, not a finding about the candidate's letter (and a
        // false positive on a clean one). The engine has already logged it server-side; a Model Answer
        // still sees it so it can never publish unreviewed.
        var kept = input.IsModelAnswer
            ? lint
            : lint.Where(f => !string.Equals(f.RuleId, DetectorErrorRuleId, StringComparison.Ordinal)).ToList();
        var findings = kept.Select(f => ToFinding(f, input.Profession)).ToList();
        if (input.IsModelAnswer) return findings;

        // Candidate lane: calibrate each severity (advisory, caps, repeats), keeping the engine's own.
        var calibrated = WritingCandidateSeverityPolicy.CalibrateAll(
            kept.Select((f, i) => new WritingSeverityInput(
                ResolvedCheckId(f.RuleId, input.Profession), findings[i].Severity, FromGrader: false)).ToList());
        return findings
            .Select((f, i) => f with { Severity = calibrated[i], EngineSeverity = f.Severity })
            .ToList();
    }

    /// <summary>
    /// Kept for callers that still pass the case-note snapshot. Patient naming
    /// is now enforced inside <see cref="WritingRuleEngine"/> from the letter
    /// itself, so the snapshot is no longer needed.
    /// </summary>
    public IReadOnlyList<WritingAssessmentRuleFinding> Evaluate(
        WritingLintInput input,
        string? caseNotesSnapshot)
        => Evaluate(input);

    public static string PrimaryCriterionFor(string? ruleId) => Classify(ruleId).Criterion;

    private static readonly (string Criterion, string Category) Purpose = ("purpose", "purpose");
    private static readonly (string Criterion, string Category) Content = ("content", "content");
    private static readonly (string Criterion, string Category) Excess = ("conciseness_clarity", "irrelevant_excess");
    private static readonly (string Criterion, string Category) Register = ("genre_style", "register_jargon");
    private static readonly (string Criterion, string Category) Layout = ("organisation_layout", "layout_format");
    private static readonly (string Criterion, string Category) Language = ("language", "language");
    private static readonly (string Criterion, string Category) Grammar = ("language", "grammar");
    private static readonly (string Criterion, string Category) Punctuation = ("language", "punctuation");

    /// <summary>
    /// Explicit criterion + category for every <see cref="WritingRuleEngine.SupportedCheckIds"/>
    /// entry (the BUILTIN.* rule ids). Replaces the old substring heuristic,
    /// which sent no_contractions, year_not_abbreviated and others to
    /// "content" by accident. A new detector MUST be added here — the
    /// regression test fails otherwise.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, (string Criterion, string Category)> CheckIdCriteria =
        new Dictionary<string, (string Criterion, string Category)>(StringComparer.OrdinalIgnoreCase)
        {
            ["address_punctuation"] = Layout,
            ["address_slash_separator"] = Layout,
            ["age_not_duplicated_in_intro"] = Excess,
            ["ago_requires_past_simple"] = Grammar,
            ["blank_before_closing_phrase"] = Layout,
            ["blank_line_after_re_line"] = Layout,
            ["blank_line_between_paragraphs"] = Layout,
            ["body_forbidden_phrase_next_visit"] = Language,
            ["body_forbidden_phrase_the_patient"] = Register,
            ["body_forbidden_phrase_yesterday"] = Language,
            ["body_no_todays_date"] = Language,
            ["body_uses_last_name_only"] = Register,
            ["cancer_suspected_flagged_urgent"] = Purpose,
            ["closure_contact_offer"] = Layout,
            ["closure_contains_management"] = Layout,
            ["closure_mentions_consent_if_flagged"] = Content,
            ["closure_mentions_patient_request_if_flagged"] = Content,
            ["closure_mentions_review_if_required"] = Purpose,
            ["conditions_lowercase"] = Language,
            ["content_requires_allergy_for_atopic"] = Content,
            ["content_requires_smoking_drinking"] = Content,
            ["date_blank_line_sandwich"] = Layout,
            ["date_format_consistent"] = Layout,
            ["dob_age_forbidden_phrase"] = Layout,
            ["dob_colon_format"] = Layout,
            ["discharge_admitted_with_past_simple"] = Grammar,
            ["discharge_intro_no_identity"] = Excess,
            ["discharge_intro_template"] = Purpose,
            ["discharge_all_investigations_listed"] = Excess,
            ["discharge_language_unsupported"] = Content,
            ["discharge_omits_knownto_gp"] = Content,
            ["discharge_plan_present"] = Content,
            ["emotional_wording"] = Register,
            ["enclosure_results_phrase"] = Content,
            ["for_duration_requires_present_perfect"] = Grammar,
            ["illogical_quantity_range"] = Content,
            ["incomplete_clinical_construction"] = Grammar,
            ["intro_contains_purpose"] = Purpose,
            ["intro_opens_i_am_writing_to"] = Purpose,
            ["intro_purpose_vague"] = Purpose,
            // A missing comma after an introductory phrase is punctuation, not
            // purpose (Senior Assessor Release Audit, 16 Sep 2026).
            ["intro_adverbial_comma"] = Punctuation,
            ["intro_sentence_count"] = Excess,
            ["judgmental_labels"] = Register,
            ["latin_abbreviations_translated"] = Language,
            ["letter_body_length"] = Excess,
            ["letter_date_unsupported"] = Content,
            ["letter_paragraph_count"] = Layout,
            ["letter_structure_order"] = Layout,
            ["linker_avoid_words"] = Language,
            ["linker_comma_and_case"] = Punctuation,
            ["linker_density"] = Excess,
            ["linker_however_punctuation"] = Punctuation,
            ["linker_in_addition_punctuation"] = Punctuation,
            ["linker_therefore_punctuation"] = Punctuation,
            ["medication_list_punctuation"] = Punctuation,
            ["medication_passive_grammar"] = Grammar,
            ["lifestyle_frequency_precision"] = Content,
            ["min_body_paragraphs"] = Layout,
            ["minor_naming_convention"] = Register,
            ["model_answer_layout"] = Layout,
            ["no_asap_in_letter"] = Register,
            ["no_contractions"] = Register,
            ["no_date_prefix"] = Layout,
            ["no_brackets_in_letter"] = Layout,
            ["no_duplicated_request"] = Excess,
            ["non_medical_no_jargon"] = Register,
            ["number_style_words_vs_digits"] = Language,
            ["numerical_values_have_units"] = Language,
            ["paragraph_start_patient_name"] = Register,
            ["patient_name_spelling"] = Content,
            ["patient_title_mismatch"] = Register,
            ["re_line_age_dob"] = Layout,
            ["re_line_full_name"] = Layout,
            ["re_line_dob_priority"] = Layout,
            ["recipient_name_mismatch"] = Content,
            ["register_colloquial"] = Register,
            ["relationship_label_patient_reference"] = Register,
            ["respiratory_rate_unit_style"] = Language,
            ["results_comma_splice"] = Grammar,
            ["result_at_wording"] = Language,
            ["salutation_last_name_only"] = Layout,
            ["salutation_re_adjacent"] = Layout,
            ["salutation_re_same_line"] = Layout,
            ["sentence_length_guard"] = ("conciseness_clarity", "language"),
            ["dangling_treatment_modifier"] = Grammar,
            ["semicolon_overuse"] = Grammar,
            ["signoff_designation_present"] = Layout,
            ["signoff_no_invented_name"] = Layout,
            ["since_requires_present_perfect"] = Grammar,
            ["surgery_past_simple"] = Grammar,
            ["treatment_change_grammar"] = Grammar,
            ["treatment_for_not_from"] = Grammar,
            ["urgent_body_starts_today"] = Layout,
            ["urgent_closure_phrase"] = Purpose,
            ["urgent_intro_contains_urgent"] = Purpose,
            ["urgent_token_not_repeated"] = Excess,
            ["vague_clinical_object"] = Content,
            ["value_unit_spacing"] = Punctuation,
            ["diabetes_type_words"] = Language,
            ["closure_request_paragraph"] = Layout,
            ["visit_content_tense_basic_check"] = Grammar,
            ["visit_paragraphization_check"] = Layout,
            ["year_not_abbreviated"] = Layout,
            ["yours_sincerely_capitalisation"] = Layout,
            ["yours_sincerely_vs_faithfully"] = Layout,
            // Owner Clarifications Addendum TWO (14 Sep 2026), OA2-01..OA2-20.
            ["discharge_function_missed"] = Purpose,
            ["result_noun_fragment"] = Language,
            ["supine_position_wording"] = Language,
            ["result_head_noun"] = Language,
            ["background_paragraph_placement"] = Layout,
            ["vital_sign_interpretation_unsupported"] = Content,
            ["role_salutation_matches_task"] = Layout,
            ["canonical_contact_template"] = Layout,
            ["re_line_identity_unsupported"] = Content,
            ["brand_generic_duplication"] = Excess,
            // Senior Assessor Release Audit (16 Sep 2026, OA5) — Model Answer only.
            ["sentence_fragment"] = Grammar,
            ["malformed_word_form"] = Grammar,
            ["malformed_today_phrase"] = Grammar,
            ["missing_possessive_name"] = Grammar,
            ["typographic_corruption"] = Punctuation,
            ["age_dob_inconsistent"] = Content,
            ["letter_type_function_mismatch"] = Purpose,
            ["medication_frequency_conflict"] = Content,
            ["narrated_chronology_contradiction"] = Content,
            ["owner_required_fact_missing"] = Content,
            ["re_line_age_when_no_dob"] = Layout,
            ["address_content_unsupported"] = Layout,
            // Cross-model audit (17 Sep 2026, OA6) — Model Answer only.
            ["request_action_unsupported"] = Content,
            ["medication_frequency_source_mismatch"] = Content,
            ["completed_action_unsupported"] = Content,
        };

    /// <summary>
    /// Owner registry rows (docs/writing-rev8/owner-rules-rev8.json) that carry
    /// check_ids, mapped to their first check_id so they share its criterion.
    /// Rows without a check_id (OWN-W-019/031/035/037/038) fall back to content.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> OwnerRuleCheckIds =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["OWN-W-001"] = "blank_line_after_re_line",
            ["OWN-W-002"] = "salutation_re_adjacent",
            ["OWN-W-003"] = "date_format_consistent",
            ["OWN-W-004"] = "dob_colon_format",
            ["OWN-W-005"] = "no_brackets_in_letter",
            ["OWN-W-006"] = "number_style_words_vs_digits",
            ["OWN-W-007"] = "emotional_wording",
            ["OWN-W-008"] = "judgmental_labels",
            ["OWN-W-009"] = "body_forbidden_phrase_the_patient",
            ["OWN-W-010"] = "paragraph_start_patient_name",
            ["OWN-W-011"] = "body_uses_last_name_only",
            ["OWN-W-012"] = "relationship_label_patient_reference",
            ["OWN-W-013"] = "intro_opens_i_am_writing_to",
            ["OWN-W-014"] = "closure_contact_offer",
            ["OWN-W-015"] = "urgent_closure_phrase",
            ["OWN-W-016"] = "urgent_token_not_repeated",
            ["OWN-W-017"] = "urgent_body_starts_today",
            ["OWN-W-018"] = "urgent_intro_contains_urgent",
            ["OWN-W-020"] = "no_duplicated_request",
            ["OWN-W-021"] = "linker_avoid_words",
            ["OWN-W-022"] = "linker_comma_and_case",
            ["OWN-W-023"] = "medication_list_punctuation",
            ["OWN-W-024"] = "value_unit_spacing",
            ["OWN-W-025"] = "age_not_duplicated_in_intro",
            ["OWN-W-026"] = "signoff_no_invented_name",
            ["OWN-W-027"] = "letter_body_length",
            ["OWN-W-028"] = "min_body_paragraphs",
            ["OWN-W-029"] = "body_no_todays_date",
            ["OWN-W-030"] = "no_contractions",
            ["OWN-W-032"] = "discharge_intro_template",
            ["OWN-W-033"] = "register_colloquial",
            ["OWN-W-034"] = "closure_contains_management",
            ["OWN-W-036"] = "model_answer_layout",
        };

    private static readonly Regex LegacySectionRe = new(@"^R(\d{1,2})\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static (string Criterion, string Category) Classify(string? ruleId)
    {
        var id = ResolveCheckId(ruleId);
        if (CheckIdCriteria.TryGetValue(id, out var mapped)) return mapped;

        // Legacy profession books (R03..R16) report the rule id, not the
        // check id: map by rulebook section.
        var section = LegacySectionRe.Match(id);
        if (!section.Success) return Content;
        return int.Parse(section.Groups[1].Value) switch
        {
            3 or 14 or 16 => Content,          // content selection, discharge, assessment criteria
            4 or 5 or 6 or 8 or 9 => Layout,   // layout, address/date, salutation/Re:, body, closure
            7 or 13 => Purpose,                // introduction, urgent referral
            10 => Grammar,                     // tenses
            11 or 12 => Language,              // medications, grammar/vocabulary/linkers
            15 => Register,                    // non-medical recipients
            _ => Content,
        };
    }

    /// <summary>
    /// Normalises any emitted rule id (BUILTIN.*, OWN-W-*, check id, legacy
    /// R*) to the check id vocabulary shared by <see cref="CheckIdCriteria"/>
    /// and <see cref="WritingRuleProvenance"/>.
    /// </summary>
    internal static string ResolveCheckId(string? ruleId)
    {
        var id = (ruleId ?? string.Empty).Trim();
        // "AI:<rule id>" is a rule the AI grader cited. "AI.<criterion>" (a rule-less grader finding) has
        // no registry entry and is left as it is: an unregistered grader id.
        if (id.StartsWith("AI:", StringComparison.OrdinalIgnoreCase)) id = id["AI:".Length..];
        if (id.StartsWith("BUILTIN.", StringComparison.OrdinalIgnoreCase)) id = id["BUILTIN.".Length..];
        if (OwnerRuleCheckIds.TryGetValue(id, out var ownerCheckId)) return ownerCheckId;
        return id;
    }

    // A legacy profession's rule-wired finding carries the rulebook rule id (R03.4), not the check id:
    // resolve it through the rulebook first so a genuine grammar check is not read as house style.
    private string ResolvedCheckId(string ruleId, ExamProfession profession)
        => ruleEngine.CheckIdForRule(profession, ruleId) ?? ResolveCheckId(ruleId);

    private WritingAssessmentRuleFinding ToFinding(LintFinding finding, ExamProfession profession)
    {
        var (criterion, category) = Classify(finding.RuleId);
        var provenance = WritingRuleProvenance.For(ResolvedCheckId(finding.RuleId, profession));
        return new WritingAssessmentRuleFinding(
            finding.RuleId,
            category,
            finding.Severity.ToString().ToLowerInvariant(),
            finding.Message,
            finding.Quote,
            finding.FixSuggestion,
            finding.Start,
            finding.End,
            criterion,
            SecondaryCriterionCodesJson: "[]",
            ProvenanceTag: provenance.Tag,
            CandidateBehavior: provenance.CandidateBehavior);
    }
}
