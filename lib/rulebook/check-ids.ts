/**
 * Rulebook Check-ID Registry
 *
 * A single source of truth mapping each `RuleKind` to the set of `checkId`s
 * that have a backing deterministic detector / enforcer. Before this module,
 * check-id literals were scattered across the coverage matrix, the engines and
 * the tests, so it was easy for a rule to claim a `checkId` that no detector
 * actually implements.
 *
 * The generic coverage-matrix validator (`coverage-matrix.ts`) and the
 * browser-safe dashboard classifier (`coverage.ts`) both ask this registry the
 * one question that matters: *"is this checkId backed by a real enforcer for
 * this kind?"* — so a rule can never silently claim deterministic enforcement
 * it does not have.
 *
 * This module RE-EXPORTS the existing source-of-truth sets; it never
 * duplicates them. Add a new kind's detector set here when its engine lands
 * (Phase 2 adds `listening`/`reading` authoring detectors).
 *
 * Browser-safe: imports only static rule modules (no `node:fs`/`registry.ts`),
 * so the admin dashboard can import it client-side.
 */

import type { RuleKind } from './types';
import { SUPPORTED_SPEAKING_CHECK_IDS } from './speaking-rules';
import { SUPPORTED_LISTENING_CHECK_IDS } from './listening-rules';
import { SUPPORTED_READING_CHECK_IDS } from './reading-rules';
import { LISTENING_EXAM_MODE_ENFORCERS, READING_EXAM_MODE_ENFORCERS } from './exam-mode-rules';

/**
 * Frozen review truth: the writing check-ids that had a deterministic
 * detector when the TypeScript writing engine was retired (R-a). The .NET
 * engine is the sole runtime now; the parity fixtures pin its behavior.
 * Any change here must land in WritingRuleEngine.SupportedCheckIdSet too
 * (owner addenda since R-a: 2026-09-06/07 formatting, Rev5 2026-09-10,
 * Rev8 2026-09-11 — see check-ids.test.ts for the per-addendum breakdown).
 */
const SUPPORTED_WRITING_CHECK_IDS: ReadonlyArray<string> = Object.freeze([
  'address_punctuation',
  'address_slash_separator',
  'age_not_duplicated_in_intro',
  'ago_requires_past_simple',
  'background_paragraph_placement',
  'blank_before_closing_phrase',
  'blank_line_after_re_line',
  'blank_line_between_paragraphs',
  'body_forbidden_phrase_next_visit',
  'body_forbidden_phrase_the_patient',
  'body_forbidden_phrase_yesterday',
  'body_no_todays_date',
  'body_uses_last_name_only',
  'brand_generic_duplication',
  'canonical_contact_template',
  'cancer_suspected_flagged_urgent',
  'closure_contact_offer',
  'closure_contains_management',
  'closure_mentions_consent_if_flagged',
  'closure_mentions_patient_request_if_flagged',
  'closure_mentions_review_if_required',
  'closure_request_paragraph',
  'conditions_lowercase',
  'content_requires_allergy_for_atopic',
  'content_requires_smoking_drinking',
  'dangling_treatment_modifier',
  'date_blank_line_sandwich',
  'date_format_consistent',
  'diabetes_type_words',
  'discharge_admitted_with_past_simple',
  'discharge_all_investigations_listed',
  'discharge_function_missed',
  'discharge_intro_no_identity',
  'discharge_intro_template',
  'discharge_language_unsupported',
  'discharge_omits_knownto_gp',
  'discharge_plan_present',
  'dob_age_forbidden_phrase',
  'dob_colon_format',
  'emotional_wording',
  'enclosure_results_phrase',
  'for_duration_requires_present_perfect',
  'illogical_quantity_range',
  'incomplete_clinical_construction',
  'intro_contains_purpose',
  'intro_opens_i_am_writing_to',
  'intro_adverbial_comma',
  'intro_purpose_vague',
  'intro_sentence_count',
  'judgmental_labels',
  'latin_abbreviations_translated',
  'letter_body_length',
  'letter_date_unsupported',
  'letter_paragraph_count',
  'letter_structure_order',
  'linker_avoid_words',
  'linker_comma_and_case',
  'linker_density',
  'linker_however_punctuation',
  'linker_in_addition_punctuation',
  'linker_therefore_punctuation',
  'lifestyle_frequency_precision',
  'medication_list_punctuation',
  'medication_passive_grammar',
  'min_body_paragraphs',
  'minor_naming_convention',
  'model_answer_layout',
  'no_asap_in_letter',
  'no_brackets_in_letter',
  'no_contractions',
  'no_date_prefix',
  'no_duplicated_request',
  'non_medical_no_jargon',
  'number_style_words_vs_digits',
  'numerical_values_have_units',
  'paragraph_start_patient_name',
  'patient_title_mismatch',
  'patient_name_spelling',
  're_line_age_dob',
  're_line_dob_priority',
  're_line_full_name',
  're_line_identity_unsupported',
  'recipient_name_mismatch',
  'register_colloquial',
  'relationship_label_patient_reference',
  'respiratory_rate_unit_style',
  'result_at_wording',
  'result_head_noun',
  'result_noun_fragment',
  'results_comma_splice',
  'role_salutation_matches_task',
  'salutation_last_name_only',
  'salutation_re_adjacent',
  'salutation_re_same_line',
  'sentence_length_guard',
  'semicolon_overuse',
  'signoff_designation_present',
  'signoff_no_invented_name',
  'since_requires_present_perfect',
  'supine_position_wording',
  'surgery_past_simple',
  'treatment_change_grammar',
  'treatment_for_not_from',
  'urgent_body_starts_today',
  'urgent_closure_phrase',
  'urgent_intro_contains_urgent',
  'urgent_token_not_repeated',
  'vague_clinical_object',
  'value_unit_spacing',
  'vital_sign_interpretation_unsupported',
  'visit_content_tense_basic_check',
  'visit_paragraphization_check',
  'year_not_abbreviated',
  'yours_sincerely_capitalisation',
  'yours_sincerely_vs_faithfully',
  // Senior Assessor Release Audit (2026-09-16, OA5) — Model Answer only.
  'sentence_fragment',
  'malformed_word_form',
  'malformed_today_phrase',
  'missing_possessive_name',
  'typographic_corruption',
  'age_dob_inconsistent',
  'letter_type_function_mismatch',
  'medication_frequency_conflict',
  'narrated_chronology_contradiction',
  'owner_required_fact_missing',
  're_line_age_when_no_dob',
  'address_content_unsupported',
  // Cross-model audit (2026-09-17, OA6-02): Model Answer only.
  'request_action_unsupported',
  // Medication-frequency source fidelity (2026-10-09): source-gated, Model Answer Critical.
  'medication_frequency_source_mismatch',
  // Completed versus planned actions (2026-10-09): Model Answer only, source-gated.
  'completed_action_unsupported',
]);

/** Writing rules with a deterministic detector (frozen, see above). */
export const WRITING_CHECK_IDS: ReadonlySet<string> = new Set(SUPPORTED_WRITING_CHECK_IDS);

/** Speaking rules with a deterministic detector in `speaking-rules.ts`. */
export const SPEAKING_CHECK_IDS: ReadonlySet<string> = new Set(SUPPORTED_SPEAKING_CHECK_IDS);

/** Listening exam-mode rules with a backing enforcer in `exam-mode-rules.ts`. */
export const LISTENING_EXAM_MODE_CHECK_IDS: ReadonlySet<string> = new Set(
  Object.keys(LISTENING_EXAM_MODE_ENFORCERS),
);

/** Reading exam-mode rules with a backing enforcer in `exam-mode-rules.ts`. */
export const READING_EXAM_MODE_CHECK_IDS: ReadonlySet<string> = new Set(
  Object.keys(READING_EXAM_MODE_ENFORCERS),
);

/** Listening authoring rules with a deterministic detector in `listening-rules.ts`. */
export const LISTENING_AUTHORING_CHECK_IDS: ReadonlySet<string> = new Set(SUPPORTED_LISTENING_CHECK_IDS);

/** Reading authoring rules with a deterministic detector in `reading-rules.ts`. */
export const READING_AUTHORING_CHECK_IDS: ReadonlySet<string> = new Set(SUPPORTED_READING_CHECK_IDS);

const EMPTY: ReadonlySet<string> = new Set<string>();

/**
 * RuleKind → supported deterministic check-ids. Kinds without a deterministic
 * engine yet map to the empty set (NOT missing) so callers can ask about any
 * kind without a guard. Phase 2 fills in `listening`/`reading` authoring sets.
 */
export const CHECK_ID_REGISTRY: Readonly<Record<RuleKind, ReadonlySet<string>>> = Object.freeze({
  writing: WRITING_CHECK_IDS,
  speaking: SPEAKING_CHECK_IDS,
  'listening-exam-mode': LISTENING_EXAM_MODE_CHECK_IDS,
  'reading-exam-mode': READING_EXAM_MODE_CHECK_IDS,
  listening: LISTENING_AUTHORING_CHECK_IDS,
  reading: READING_AUTHORING_CHECK_IDS,
  // No deterministic detector set registered yet:
  grammar: EMPTY,
  pronunciation: EMPTY,
  vocabulary: EMPTY,
  conversation: EMPTY,
  remediation: EMPTY,
}) as Record<RuleKind, ReadonlySet<string>>;

/** The deterministic check-ids supported for a kind (empty set if none yet). */
export function supportedCheckIds(kind: RuleKind): ReadonlySet<string> {
  return CHECK_ID_REGISTRY[kind] ?? EMPTY;
}

/** True when `checkId` has a backing deterministic detector/enforcer for `kind`. */
export function isSupportedCheckId(kind: RuleKind, checkId: string): boolean {
  return supportedCheckIds(kind).has(checkId);
}
