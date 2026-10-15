# Allied Writing rulebook: R01-R16 reconciliation (16 Oct 2026)

Status: **analysis only, nothing removed.** The 172 legacy rules (R01-R16) are still in `rulebooks/writing/other-allied-health/rulebook.v1.json` next to the 346 shared rules. This report supports the owner decision on what to remove.

## Key finding

The 68 deterministic checks are **not unique to the R-block.** `WritingRuleEngine.Lint` runs every supported detector for every profession through an always-on baseline (`BuiltInSeverityByCheckId`); the R-block only wires the same detectors a second time (and to the same default parameters). All 59 distinct check ids are supported, and every parameter in the R-block equals the detector default. Removing the block loses no detector.

## Counts

- DETERMINISTIC: 67
- PATTERN: 3
- CONFLICT: 3
- DUPLICATE: 10
- UNIQUE: 89

## Conflicts (remove or fix)

- **R08.7** 'Next visit' is acceptable English: title says "Next visit is acceptable" but its own pattern and detector forbid it (engine no longer enforces).
- **R11.3** Multiple medications format: semicolon before the final "and" in a medication list; OA2-16 / OWN-W-023 / G-W-131 say NO semicolon before the final "and".
- **R14.8** Discharge meds format: discharge medication list repeats the same "; and" form; superseded by OWN-W-023.

Also noted (not contradictions): R12.9, R12.10, R12.11 allow "; however," which OWN-W-022 and DH-W-038 also allow for candidates; OA2-07 only forbids narrative semicolons in a Model Answer.

## Differences that removal would change (allied only)

- Severity: R06.7 (`body_uses_last_name_only`), R08.14 and R12.2 (`body_forbidden_phrase_the_patient`) and R09.5 (`enclosure_results_phrase`) are Critical in the R-block; the engine default (what Medicine, Nursing, Pharmacy and Physiotherapy use) is Major. R06.7 and the two "the patient" patterns are already inert (`ForbiddenPatternCheckIdsNoLongerEnforced`).
- Pattern-only rules: R11.5 (`\bPO\b`, write "oral" in full) is the only forbidden pattern with no detector and no shared-rule twin. R12.3 (smoker/drinker) and R12.22 (non-compliant) are covered by the always-on judgemental-label detector. R05.8, R08.9, R13.10, R14.6 and R14.12 duplicate their own built-in detector, so allied letters are flagged twice today.

## Deterministic (68 rules, 59 checks): safe to remove, detector runs anyway

| Rule | Severity | Title | Check id | Closest shared rule (similarity) |
|---|---|---|---|---|
| R01.5 | critical | Suspected cancer: preserve urgency as supported | cancer_suspected_flagged_urgent | G-W-060 (0.15) |
| R03.4 | critical | Smoking and drinking included when relevant | content_requires_smoking_drinking | OW-010 (0.22) |
| R03.6 | critical | Allergy inclusion is relevance/safety driven | content_requires_allergy_for_atopic | DH-W-050 (0.11) |
| R03.8 | major | Letter length guide 180-200 words | letter_body_length | OWN-W-027 (0.13) |
| R03.9 | major | Max 4 body paragraphs | letter_paragraph_count | OWN-W-028 (0.11) |
| R04.1 | major | Letter structure order | letter_structure_order | OA5-18 (0.19) |
| R04.2 | critical | No blank line between Salutation and Re: line | salutation_re_adjacent | OWN-W-002 (1) |
| R04.4 | major | One blank line between body paragraphs | blank_line_between_paragraphs | OWN-W-002 (0.19) |
| R05.2 | critical | Address capitalisation and punctuation | address_punctuation | G-W-093 (0.14) |
| R05.5 | major | Date format consistency | date_format_consistent | G-W-138 (0.09) |
| R05.6 | major | Never abbreviate the year | year_not_abbreviated | OWN-W-004 (0.18) |
| R05.8 | critical | No 'Date:' prefix | no_date_prefix | OWN-W-004 (0.17) |
| R05.9 | major | One blank line above and below date | date_blank_line_sandwich | OWN-W-001 (0.14) |
| R06.1 | critical | Standard salutation form | salutation_last_name_only | OWN-W-009 (0.16) |
| R06.3 | critical | No blank line between salutation and Re: | salutation_re_adjacent | OWN-W-002 (0.44) |
| R06.7 | critical | Re: line full name; body last name only | body_uses_last_name_only | OWN-W-011 (0.47) |
| R06.8 | major | Age / DOB handling in Re: line | re_line_age_dob | OWN-W-011 (0.23) |
| R06.10 | critical | Children: no title; first name in body | minor_naming_convention | OA5-14 (0.18) |
| R06.11 | critical | Yours sincerely vs faithfully | yours_sincerely_vs_faithfully | DH-W-043 (0.3) |
| R06.12 | minor | Yours sincerely capitalisation | yours_sincerely_capitalisation | DH-W-043 (0.08) |
| R07.1 | major | Introduction concise | intro_sentence_count | OWN-W-027 (0.11) |
| R07.3 | critical | Purpose/Request mandatory | intro_contains_purpose | OW-013 (0.11) |
| R07.6 | critical | Urgent intro must contain 'urgent' | urgent_intro_contains_urgent | G-W-031 (0.16) |
| R07.7 | critical | Discharge: no patient identity in intro | discharge_intro_no_identity | OW-019 (0.11) |
| R08.1 | critical | Minimum 2 body paragraphs | min_body_paragraphs | OWN-W-029 (0.17) |
| R08.3 | critical | Previous visits combined or summarised | visit_paragraphization_check | DH-W-014 (0.13) |
| R08.5 | critical | Urgent referral: body starts with today's visit | urgent_body_starts_today | OWN-W-017 (0.21) |
| R08.8 | critical | Never write today's date in body | body_no_todays_date | OWN-W-029 (0.4) |
| R08.9 | major | No 'Yesterday' | body_forbidden_phrase_yesterday | OWN-W-029 (0.38) |
| R08.14 | critical | Never 'the patient' as the person reference | body_forbidden_phrase_the_patient | OWN-W-009 (0.38) |
| R09.2 | critical | Urgent closure: 'at your earliest convenience' | urgent_closure_phrase | OWN-W-016 (0.26) |
| R09.3 | major | Use 'urgent' once | urgent_token_not_repeated | OWN-W-016 (0.35) |
| R09.4 | critical | Follow-up / review date must appear | closure_mentions_review_if_required | OWN-W-019 (0.12) |
| R09.5 | critical | Enclosed results instead of dumping values | enclosure_results_phrase | OWN-W-006 (0.07) |
| R09.7 | major | Patient-initiated referral | closure_mentions_patient_request_if_flagged | OWN-W-020 (0.1) |
| R09.8 | major | Consent statement | closure_mentions_consent_if_flagged | DH-W-003 (0.1) |
| R09.9 | major | Blank line before closing phrase | blank_before_closing_phrase | OA5-18 (0.28) |
| R10.2 | critical | Visits = past simple | visit_content_tense_basic_check | G-W-013 (0.15) |
| R10.5 | critical | 'Since' + starting point = present perfect | since_requires_present_perfect | G-W-016 (0.25) |
| R10.6 | critical | 'For' + duration = present perfect | for_duration_requires_present_perfect | G-W-017 (0.18) |
| R10.8 | critical | Procedures: past simple or present perfect by time reference | surgery_past_simple | G-W-021 (0.38) |
| R10.10 | critical | 'X ago' = past simple | ago_requires_past_simple | G-W-018 (0.19) |
| R10.14 | critical | 'Next visit' -> 'on the following visit' | body_forbidden_phrase_next_visit | OA4-02 (0.08) |
| R11.1 | critical | Translate Latin abbreviations | latin_abbreviations_translated | OA5-25 (0.14) |
| R11.8 | critical | Relevant numerical values keep their units | numerical_values_have_units | DH-W-029 (0.15) |
| R12.1 | critical | No contractions | no_contractions | OWN-W-030 (0.14) |
| R12.2 | critical | Never 'the patient' in body | body_forbidden_phrase_the_patient | OWN-W-009 (0.35) |
| R12.5 | critical | Conditions lowercase | conditions_lowercase | G-W-042 (0.09) |
| R12.9 | critical | 'However' punctuation | linker_however_punctuation | OWN-W-022 (0.49) |
| R12.10 | major | 'Therefore' / 'Thus' punctuation | linker_therefore_punctuation | OWN-W-022 (0.29) |
| R12.11 | major | 'In addition' punctuation | linker_in_addition_punctuation | OWN-W-022 (0.24) |
| R12.19 | major | Sentence length 15-25 words | sentence_length_guard | G-W-004 (0.18) |
| R12.20 | major | Max 1-2 linkers per paragraph | linker_density | OA-14 (0.09) |
| R13.2 | critical | Urgent intro must contain 'urgent' | urgent_intro_contains_urgent | OWN-W-018 (0.12) |
| R13.3 | critical | Urgent closure phrase | urgent_closure_phrase | OWN-W-016 (0.3) |
| R13.4 | critical | Urgent body starts today | urgent_body_starts_today | OWN-W-029 (0.19) |
| R13.10 | critical | 'ASAP' -> 'at your earliest convenience' | no_asap_in_letter | OWN-W-016 (0.2) |
| R14.2 | critical | Discharge intro template | discharge_intro_template | OA5-22 (0.13) |
| R14.3 | critical | Discharge: no identity in intro | discharge_intro_no_identity | OW-019 (0.11) |
| R14.4 | critical | Discharge: known history only if changed or relevant | discharge_omits_knownto_gp | DH-W-029 (0.15) |
| R14.6 | critical | Admission phrasing | discharge_admitted_with_past_simple | OA2-02 (0.19) |
| R14.7 | critical | Discharge plan is most important | discharge_plan_present | G-W-073 (0.07) |
| R14.9 | critical | Select the admission investigations the reader needs | discharge_all_investigations_listed | OW-007 (0.19) |
| R14.10 | critical | Follow-up dates mandatory in discharge | closure_mentions_review_if_required | G-W-108 (0.1) |
| R14.12 | critical | Treatment FOR, not FROM | treatment_for_not_from | G-W-079 (0.1) |
| R14.14 | major | Enclose results reference | enclosure_results_phrase | OWN-W-009 (0.1) |
| R15.2 | critical | Match technicality to the recipient | non_medical_no_jargon | OW-020 (0.4) |

## Pattern-only

| Rule | Severity | Title | Check id | Closest shared rule (similarity) |
|---|---|---|---|---|
| R11.5 | minor | Routes conventions |  | OWN-W-023 (0.09) |
| R12.3 | major | No 'smoker/drinker' labels |  | G-W-113 (0.16) |
| R12.22 | major | No patient labels |  | OWN-W-008 (0.24) |

## Duplicates of the shared rules (candidates to remove)

| Rule | Severity | Title | Check id | Closest shared rule (similarity) |
|---|---|---|---|---|
| R06.13 | minor | Signature: professional designation only |  | OWN-W-026 (0.4) |
| R08.2 | major | Today's visit has its own paragraph |  | DH-W-014 (0.33) |
| R08.15 | major | Name vs pronoun pattern |  | OWN-W-010 (0.36) |
| R09.1 | info | Closure ends with a contact offer |  | OWN-W-014 (0.35) |
| R10.13 | major | Reported speech: that-clause, ING or noun |  | DH-W-033 (0.45) |
| R12.4 | minor | Replace colloquial terms |  | OWN-W-033 (0.64) |
| R12.8 | minor | Descriptive numbers as words |  | OWN-W-006 (0.49) |
| R12.16 | minor | 'As' (because) comma |  | G-W-086 (0.31) |
| R13.6 | critical | Ongoing conditions on active meds must be mentioned |  | OWN-W-019 (0.63) |
| R16.1 | info | Six marking criteria |  | OW-001 (0.55) |

## Unique prose with no shared counterpart (needs a read before any removal)

| Rule | Severity | Title | Check id | Closest shared rule (similarity) |
|---|---|---|---|---|
| R01.1 | info | Six OET letter types |  | DH-W-002 (0.15) |
| R01.2 | info | Default is Routine Referral |  | DH-W-002 (0.13) |
| R01.3 | info | Assessment / management requests are routine |  | DH-W-009 (0.17) |
| R01.4 | info | Urgent identifiers |  | DH-W-009 (0.14) |
| R01.6 | info | Discharge letter identifiers |  | G-W-026 (0.14) |
| R01.7 | info | Non-medical professional list |  | OWN-W-026 (0.08) |
| R01.8 | major | Cancer screening vs suspected cancer |  | G-W-133 (0.06) |
| R02.1 | info | Total exam time 45 minutes |  | OW-032 (0.23) |
| R02.2 | critical | Five-minute reading-only window |  | OW-032 (0.2) |
| R02.3 | info | Target 30 minutes writing + 10 minutes review |  | OW-032 (0.17) |
| R02.4 | info | Paper layout |  | OW-031 (0.14) |
| R02.5 | info | Written task elements |  | OWN-W-037 (0.13) |
| R02.6 | info | Diagnosis location fallback |  | OW-005 (0.17) |
| R02.7 | info | Today's date = letter date |  | G-W-108 (0.13) |
| R02.8 | info | Diagnosis types treated identically |  | G-W-076 (0.09) |
| R03.1 | info | Three data categories |  | OW-031 (0.08) |
| R03.2 | critical | Marks for inclusion AND exclusion |  | OW-031 (0.11) |
| R03.3 | info | Recipient specialty drives relevance |  | DH-W-024 (0.13) |
| R03.5 | major | Divorce / living situation - conditional |  | OW-021 (0.1) |
| R03.7 | major | Family history - conditional |  | DH-W-029 (0.14) |
| R04.3 | info | Computer-based Enter convention |  | OWN-W-002 (0.14) |
| R05.1 | info | Address components |  | OA-11 (0.11) |
| R05.3 | info | Address copied from case notes |  | OW-031 (0.16) |
| R05.4 | info | Date = today's visit date |  | OWN-W-029 (0.19) |
| R05.7 | minor | Leading zero for single-digit dates |  | G-W-038 (0.13) |
| R06.2 | info | Optional comma / dot |  | G-W-091 (0.15) |
| R06.4 | major | Special salutations |  | OA2-17 (0.22) |
| R06.5 | major | Non-medical salutation rules |  | DH-W-043 (0.15) |
| R06.6 | info | Re: line format |  | OWN-W-011 (0.19) |
| R06.9 | minor | Age forms in running text |  | G-W-067 (0.07) |
| R07.2 | major | Intro must contain identity + purpose |  | OW-003 (0.16) |
| R07.4 | minor | Unique identity elements |  | G-W-001 (0.1) |
| R07.5 | info | Routine referral intro template |  | G-W-031 (0.22) |
| R07.8 | info | Discharge intro template |  | OA5-22 (0.14) |
| R07.9 | minor | Avoid gentleman/lady appositives |  | G-W-051 (0.15) |
| R08.4 | info | Subjective + Objective + Management |  | DH-W-015 (0.14) |
| R08.6 | minor | Prefer elapsed time over exact dates |  | OWN-W-029 (0.19) |
| R08.10 | minor | 'Over the last X' starts a paragraph |  | G-W-019 (0.17) |
| R08.11 | major | Duration adjective hyphenation |  | OWN-W-034 (0.12) |
| R08.12 | minor | Condition change vocabulary |  | DH-W-028 (0.07) |
| R08.13 | minor | Advice vocabulary |  | OWN-W-034 (0.18) |
| R09.6 | major | Medication list attachment |  | OWN-W-006 (0.09) |
| R10.1 | info | Intro tense options |  | OWN-W-035 (0.22) |
| R10.3 | major | Present perfect only if symptom persists |  | G-W-017 (0.14) |
| R10.4 | major | Ongoing facts = present simple |  | DH-W-029 (0.17) |
| R10.7 | major | Smoking/drinking tense |  | G-W-017 (0.18) |
| R10.9 | minor | 'Over the last X' first sentence = present perfect |  | G-W-019 (0.23) |
| R10.11 | minor | Medical records present simple |  | G-W-014 (0.12) |
| R10.12 | major | Past perfect is valid for earlier-past chronology |  | DH-W-032 (0.27) |
| R11.2 | minor | Single medication format |  | OA2-16 (0.1) |
| R11.4 | minor | Trade vs generic capitalisation |  | OA5-12 (0.14) |
| R11.6 | minor | Elevated / reduced phrasing |  | OWN-W-006 (0.07) |
| R11.7 | minor | Level article rules |  | G-W-008 (0.12) |
| R11.9 | minor | 'an MRI' / 'an X-ray' |  | G-W-036 (0.18) |
| R11.10 | minor | Numerals with units |  | G-W-106 (0.13) |
| R11.11 | minor | Clinic scheduling fractions |  | DH-W-047 (0.14) |
| R12.6 | minor | Eponymous diseases capitalised |  | G-W-103 (0.06) |
| R12.7 | minor | Trade names and abbreviations |  | G-W-101 (0.15) |
| R12.12 | minor | 'In addition to' takes noun/ING |  | G-W-009 (0.2) |
| R12.13 | minor | Proximity rule |  | G-W-057 (0.14) |
| R12.14 | minor | Reverse rule |  | G-W-009 (0.14) |
| R12.15 | minor | Despite vs although |  | G-W-084 (0.27) |
| R12.17 | minor | 'For which' comma |  | G-W-091 (0.16) |
| R12.18 | minor | Coordinating adjectives |  | G-W-127 (0.29) |
| R12.21 | minor | Appositive commas |  | G-W-092 (0.14) |
| R13.1 | info | Three elements change for urgent |  | OWN-W-016 (0.24) |
| R13.5 | major | Urgent structure |  | OWN-W-019 (0.19) |
| R13.7 | major | Exclude resolved conditions |  | DH-W-017 (0.11) |
| R13.8 | major | Penicillin allergy conditional |  | OW-007 (0.1) |
| R13.9 | info | Omit empty PMH paragraph |  | OW-013 (0.11) |
| R13.11 | minor | A&E and ED capitalised |  | G-W-103 (0.08) |
| R14.1 | info | Hospital doctor -> GP |  | OA2-02 (0.09) |
| R14.5 | major | Discharge allergy exception |  | OA2-02 (0.06) |
| R14.11 | major | Discharge consent |  | OWN-W-011 (0.1) |
| R14.13 | major | Discharge tense follows time reference |  | G-W-015 (0.21) |
| R15.1 | info | Non-medical list |  | OW-010 (0.07) |
| R15.3 | major | Non-medical salutation |  | DH-W-043 (0.17) |
| R15.4 | major | Non-medical content |  | OW-007 (0.12) |
| R15.5 | minor | Exclude out-of-scope details |  | OW-008 (0.1) |
| R15.6 | minor | Family dentist = specialist-style |  | DH-W-029 (0.12) |
| R15.7 | critical | Imperative plan items = for GP |  | DH-W-010 (0.11) |
| R15.8 | major | Mental health referral conventions |  | OA5-17 (0.07) |
| R16.2 | critical | Purpose 0-3 scale only |  | OW-001 (0.1) |
| R16.3 | critical | No single criterion weighting decides pass/fail |  | OW-028 (0.08) |
| R16.4 | major | Genre and Style significant |  | DH-W-044 (0.1) |
| R16.5 | critical | Language does not need to be perfect |  | OW-001 (0.11) |
| R16.6 | info | No universal regulator pass threshold |  | OW-028 (0.17) |
| R16.7 | critical | Real-clinic test |  | G-W-123 (0.08) |
| R16.8 | info | Assessment is holistic |  | G-W-120 (0.06) |
