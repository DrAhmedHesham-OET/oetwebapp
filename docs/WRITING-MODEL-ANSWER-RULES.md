# OET Writing Model Answer Rules — PERMANENT OWNER DIRECTIVES

**Authority:** product owner (Dr Ahmed Hesham) — Writing Rule Enforcement Addendum Rev7-8 (11 Sep 2026), Writing Master Specification "ULTIMATE FINAL" (13 Sep 2026) the FINAL WRITING OWNER CLARIFICATIONS ADDENDUM (14 Sep 2026, rules OA-01..OA-15) ADDENDUM TWO (14 Sep 2026, rules OA2-01..OA2-20), OWNER CLARIFICATIONS ROUND 3 (15 Sep 2026, rules OA3-01..OA3-05), the final Medicine layout/punctuation patch (16 Sep 2026, rules OA4-01..OA4-03) the SENIOR ASSESSOR RELEASE AUDIT (16 Sep 2026, rules OA5-01..OA5-38) and the CROSS-MODEL AUDIT remediation (17 Sep 2026, rules OA6-01..OA6-02; active validator `writing-rules.cross-profession.2026-09-18.1`, rule pack `2.5.0-cross-model-audit`). Latest owner clarification supersedes conflicting older internal wording — but every factual/source claim is settled by the ORIGINAL SOURCE PDF, never by an audit sentence alone (e.g. the Weir source records DOB 20 Sep 1970; the Taylor task spells "Dr Malcom Still").
**Applies to:** every person or AI agent who generates, repairs, validates, imports, or assesses OET Writing Model Answers in this repository — regardless of which tool or agent is used.
**Enforcement:** every language rule below is enforced by a named deterministic detector in the deployed validator (`WritingRuleEngine` / `WritingRuleEngine.Rev8`), registry rows `OA-01..OA-15`, `OA2-01..OA2-20`, `OA3-01..OA3-05`, `OA4-01..OA4-03`, `OA5-01..OA5-38` and `OA6-01..OA6-02` in `docs/canonical-rules/OET_AI_Rules_Master.jsonl`, provenance rows in `WritingRuleProvenance`, and pinned by regression tests (`WritingRev8RegressionFixtureTests.cs` — five clean-letter positives plus every injected defect — `WritingOwnerAddendumTwoRegressionFixtureTests.cs` — regression classes R2-01..R2-18, each proving BOTH that the injected defect is caught and that the valid alternative passes — and `WritingSeniorAuditG1RegressionTests.cs` .. `WritingSeniorAuditG7RegressionTests.cs` for the Senior Assessor Release Audit classes, each proving the audited defect fires for a Model Answer, valid alternatives pass, the candidate lane stays silent and the clean fixtures stay clean). The Senior Assessor Release Audit detectors live in `WritingRuleEngine.SeniorAuditG1.cs` .. `G7.cs` and run for **Model Answers only**. If a rule here and the validator ever disagree, BOTH are wrong — fix the validator and update this doc together. A stored Ready flag is valid only for the exact validator version it was verified under: any rule-pack change (bump of `WritingRuleEngine.ValidatorVersion`) invalidates affected answers until revalidated.

---

## 1. THE $0 HARD RULE (no exceptions)

Never call a paid AI API for Writing work: no generation, no semantic validation, no grading. The coding agent writes, repairs, and semantically reviews every letter **itself**, using:
- deterministic validation: `POST /v1/admin/writing/tasks/{id}/model-answer/validate` with `{"letterText": ..., "includeSemantic": false}` — free, ~2 s;
- import with `{"letterText": ..., "includeSemantic": false}` (default is `true` — always pass `false` explicitly);
- the agent's own documented semantic review against the rule map (handoff: `.tools-state/rev8-writing/AGENT-HANDOFF-WRITING-REV10.md`).
Only the owner can lift this rule, explicitly, in writing.

**Owner exception 2026-10-03 (Jev semantic review):** the owner explicitly approved ONE path: the Jev semantic review (`jev.writing.modelreview`, `JevWritingModelReview`, flag `TypeSafe:WritingModelReviewEnabled`, default OFF, about $42 per billion input tokens). When `TypeSafe:Enabled` and that flag are on, it runs as the semantic layer of the gate (only when semantic validation is requested, i.e. `includeSemantic` true) INSTEAD of the paid free-text Claude validator, never both. Jev returns only typed probabilities; the findings are static code-owned checklist messages, and Jev never writes or alters letter text. If Jev is unavailable while semantic validation was requested, the gate HOLDS the letter with `model_answer_semantic_validator_unavailable` (transient; reason in `SemanticError`), exactly like an unavailable paid validator: never a pass, never a fallback to the paid validator. `includeSemantic: false` stays $0 with no Jev call, and every paid free-text AI validator, generator and grader for Writing work remains forbidden.

## 2. THE WORKFLOW PRINCIPLE (owner, verbatim intent)

> CASE NOTES + WRITING TASK + CURRENT RULES → produce the best clinically accurate OET Model Answer → validator checks that answer correctly.
> NOT: validator has a limitation → rewrite good clinical English strangely → make the regex stop detecting it → report PASS.

- **If correct professional wording exposes a weakness in the validator, FIX THE VALIDATOR.** Never restructure correct clinical English so a regex stops seeing it (that is a bypass, not a fix). Historical examples: the medication parser was taught dose ranges ("5-10 mg") and combination strengths ("Targin, 20/10 twice daily"); the intro tense check was taught the canonical present-perfect opening ("Mr Weir, who has presented with ...") instead of banning the owner's own preferred openings.
- **Targeted repair only:** existing best draft → identify exact defect → targeted repair → revalidate. Full regeneration only if the content itself is fundamentally wrong.
- **Every new defect type the owner flags becomes a permanent regression test** (positive: the corrected letter lints clean; injection: the deliberately re-introduced defect fires its specific rule; control: valid alternatives produce zero false positives) before any further letters are produced. See `WritingRev8RegressionFixtureTests.cs` for the pattern.
- **Status is determined by the actual saved text + exact source + active rules, never by a stored Ready flag.** A false-clean validator result is not release evidence.

## 3. CONTENT SELECTION PRINCIPLE

The 180–200-word body cap means selection is a tested skill: **do NOT copy every case-note fact into the letter.** Priority order when space forces a choice:
1. NEVER drop: allergies (with reaction type), current medicines with dose + frequency, infection findings + antibiotics given, pain/functional story, smoking/alcohol **with their daily frequencies**, the requested services, follow-up appointments.
2. Drop first (lowest clinical value for the recipient): prosthesis/implant brands, operative approach, drains, pets, entitlement cards (DVA etc.), transient mild symptoms, medicines already **ceased**, day-numbering administrative details.
3. Never buy word count by deleting a clinical fact; buy it from connective tissue.
4. Whatever the writer claims was retained MUST be in the final letter — explanation and letter are always consistent.
5. The never-drop list in item 1 yields to §3A for a reader who already knows the patient (owner decision, 4 Nov 2026).

## 3A. KNOWN READER — RECIPIENT-AWARE CONTENT SELECTION (owner P0 brief 3 Nov 2026; owner decisions 4 Nov 2026)

Read the Writing Task first and decide who the reader is to the patient (`WritingReaderKnowledge.Classify`).

- **A reader who already knows the patient** (`known_treating_doctor`): the patient's own GP, the referring GP or doctor
  (a radiography report, a physiotherapy reply) and the patient's own specialist
  ("Mrs Paloma's oncologist"). Never retell established medical history, family history, social history, habits,
  occupation, unchanged long-term medicines, previous prescriptions or routine facts they hold. Include only (a) new or
  changed information, (b) information essential to the requested action or to safety, (c) detail the task expressly
  requires, and keep even that concise. Unchanged medicines, smoking/alcohol and "no known allergies" are omitted unless
  (a), (b) or (c) applies (owner decision D1).
- **A new GP, new specialist or new team** (`new_doctor`, for example "new GP", "has no doctor yet", "introduce ... to Dr X"):
  concise relevant background for safe continuation of care. Every other reader (`other`): relevance for their role (§3, OA2-13).
- **Unclear** (`unclear`: a GP, but neither the task nor the notes say whether they know the patient): write for a reader
  who may not know the patient, and the answer goes to the Exceptions Register for human review.
  A GP's name, title or a discharge, update or follow-up letter alone does not establish familiarity (DEC-019, pp. 64–66).
  Candidate assessment uses the same source principle without an academic hold; see `WritingRev8HouseStyle.GpHandoverPolicy`.
- **An explicit task requirement always wins.** "His recent history and current medications" (Roden), "summarising the
  client's history" (Martinez), "relevant medication history" (Barta) are answered concisely, never deleted.
- **Word count stays 180-200** (owner decision D2): reach it with findings, the reasons for the request and safety advice,
  never by retelling what the reader knows.
- **Enforcement.** The generator runs the selection step before writing (`WritingReaderKnowledge.PromptSection`, Model
  Answer rule 42 in `WritingRev8HouseStyle`); the semantic validator has checklist item 11; every validation report carries
  `reader` (relationship, evidence, task requirements, `needsHumanReview`, and `knownBackground`: the letter sentences that
  restate a background case-note line for a known reader). `knownBackground` is a review aid and never blocks or deducts:
  whether a fact is new, changed, action-critical or task-required is a relevance judgement (FINAL MASTER §8, R14.4), made
  by the semantic review, the independent reviewer and the owner's sign-off. The validator self-check has a "Reader" group.
  `ValidatorVersion` is unchanged: this rule added no deterministic detector or severity, and the four validator
  false-positive fixes shipped with the same audit (commit `dcbb6c890`) only remove findings, so no verified answer can
  start to fail (precedent §4A.7).
- **Care homes** (owner decision D7): a care home or nurse-in-charge writing about its own resident already holds the
  resident's long-standing, unchanged diagnoses and non-drug allergies. Leave them out, but always state a drug allergy
  when the letter is about medicines.
- **Candidate grading** (owner decision D5): leaving out what a reader who knows the patient already holds is never an
  omission unless the task asks for it, or it is new, changed or bears on the request or safety (firewall item 28 in
  `WritingRev8HouseStyle.CandidateGradingRules`); Addendum Five R4 (medicine reconciliation) carries the same guard.
  Including such a fact concisely is not an error either. No grade band changed.

## 3B. PUBLICATION GATE, DISCHARGE OPENING AND ONE JUSTIFIED REQUEST (owner P0 handover, 6 Nov 2026)

This section supersedes older wording where they differ (rules 43, 44 and 45 of `WritingRev8HouseStyle.ModelAnswerCanonicalRules`).

- **A Ready flag or a validator pass is not evidence of editorial correctness.** Every published answer needs a separately recorded,
  source-grounded sign-off (`WritingModelAnswerSignOffs`): how the original page was read, the source comparison, recipient and function with
  their evidence, defects and fix, two independent reviewers, and the exact hashes of the answer text, the task and notes, and the source PDF.
  `ApproveAsync` refuses without a current one (`model_answer_editorial_signoff_required`; admin switch `writing.model_answer_signoff_required`).
  A change to the text, the notes or the PDF makes it stale. Reviewers are named as they are: an AI reviewer is never recorded as a person, and
  the owner's own sign-off is a separate field only a person sets (Admin > Writing > Model Answer register).
- **Editorial flags are review aids, never a keyword hard-fail** (`WritingModelAnswerEditorialCheck`, Model Answers only): each needs a written
  disposition before an approval. They live outside the deterministic validator, so `ValidatorVersion` is unchanged and no stored answer is
  hidden by them. The one validator change only removes a finding: `closure_request_paragraph` no longer demands a closure request when the
  letter asks for nothing else (rule 44).
- **Discharge opening (rule 43):** planned = "is being discharged" / "will be discharged"; completed = "was discharged" / "has been discharged";
  no proven admission or discharge = the simple update or referral form, whatever the catalogue says. "Into your care" only when the task
  supports it. Never a compressed "Mrs X, discharged today, and request ...".
- **One justified request (rule 44):** a closure request is a different DOCUMENTED next step. If the only source-supported action is already in
  the introduction, there is no closure request. Nothing is added because it sounds reasonable. The table row below that once offered
  "encourage Mrs Meadows to attend her endocrinologist's appointment" as a correct closure is superseded: the source documents no such request.
- **Relevance test (rule 45):** Source, Knowledge, Need, Space, Conflict, for every sentence. Never by keyword.
- **Semantic layer.** Production has `TypeSafe:WritingModelReviewEnabled` on, but a gate call with `includeSemantic: false` never reaches it, and
  every import under the $0 rule uses that. So the audit runs the Jev review on each corrected letter through `validate` with
  `includeSemantic: true` (the owner's 3 Oct 2026 exception), and its findings go to the reviewers rather than holding the letter by themselves.
- **Candidates are never affected.** None of this is a candidate rule: any accurate, reader-appropriate wording stands under the official
  criteria, and a grader never reads a Model Answer.

## 4. LANGUAGE RULES (each enforced — wrong → right, all real corrections)

| Rule | Wrong (from real cases) | Right |
|---|---|---|
| Premium clinical register, even when the case notes are colloquial | "feeling tired, stressed and sluggish" | "with fatigue, stress and lethargy" |
| No vague durations or note-form comparatives (OA-08) | "has been overweight long term" / "for a long time" | "has long been overweight" (14 Sep 2026 owner preference) |
| No emotional/judgmental observations | "He appeared anxious with shortness of breath." | "He had shortness of breath." |
| Weak preposition in exam findings | "bruising to her left arm" | "bruising on her left arm" |
| Passive voice for medications (OA-09) | "amitriptyline ceased" / "dexamethasone continued six-hourly" | "amitriptyline was discontinued" / "dexamethasone was continued every six hours" |
| Passive voice for treatment change (OA-09) | "Treatment changed to benzylpenicillin" | "Treatment was changed to benzylpenicillin" |
| Incomplete complement structures (OA-09) | "Examination showed afebrile" | "On examination, she was afebrile" |
| Impossible quantities (OA-08) | "drinking over six to ten standard drinks daily" | "drinking six to ten standard drinks daily" |
| Named objects (source fidelity) | "possible removal" | "possible tophus removal" / "possible removal of the tophus" |
| Coordinated results (OA-10) | "the white cell count was 14.0, the CRP was 150" (comma splice) | "The white cell count was 14.0x10^9/L and the C-reactive protein level was 150." |
| Result nouns need a head word (OA2-11) | "a cholesterol of 6.37 mmol/L" / "a CRP of 150" | "the cholesterol level was 6.37 mmol/L" / "the C-reactive protein level was 150" |
| Counts are counts, not bare plurals (OA2-08) | "Lumbar puncture showed 1000 white cells" | "Lumbar puncture showed a white cell count of 1000" |
| Never force a preposition (OA2-08) | a regex demanding "at" or "of" | "the temperature was 37.8 °C" and "a temperature of 37.8 °C" are BOTH correct |
| Supine position (OA2-10) | "on supine position" | "when supine" / "while supine" / "when lying supine" / "in the supine position" |
| No narrative semicolon (OA2-07) | "...twice daily; dexamethasone was continued..." / "...in 2010; kidney stones were noted..." | a full stop, or a clean "and" — the semicolon is reserved for medication lists |
| Background placement (OA2-12) | history, habits or social facts inside the opening current-problem paragraph | a dedicated background paragraph immediately before the closure |
| Descriptive numbers as words (OA2-15) | "20 cigarettes daily" / "a 48-hour ketamine infusion" | "twenty cigarettes daily" / "a forty-eight-hour ketamine infusion" (doses, dates, vitals and lab values stay numeric) |
| Role salutation (OA2-17) | "Dear Sir/Madam," or "Dear Admitting Officer," for a task naming "The Admissions Officer" | "Dear Admissions Officer," — and a role is not a name, so the letter still closes "Yours faithfully," |
| Allied-health reader (OA2-18) | translating diabetes mellitus / hypothyroidism / arthrosis for an occupational therapist | keep the clinical term; decide inclusion by what matters to their functional, safety or therapy role |
| Contact offer (OA2-19) | "Please do not hesitate to contact me with any queries." | "Should there be any queries, kindly do not hesitate to contact me." |
| One medication identity (OA2-18/R2-18) | "colchicine, also known as Lengout" repeated in two paragraphs | name it once, then use one consistent identity |
| Vital signs carry no invented diagnosis (OA2-14) | "He was hypotensive." | "His blood pressure was 88/70 mmHg." |
| Re: line identity is a source fact (OA2 §2) | "Re: Mr John Smith, DOB: 1 January 1980" when the source records no DOB (an invented DOB) | "Re: Mr John Smith" (or ", aged N" when the source gives an age). Source check: the Weir source PDF DOES record DOB 20 Sep 1970, so the Weir Re: line is "Re: Mr Michael Weir, DOB: 20 September 1970" — the production notes lost that DOB (data fix) |
| English frequencies — no Latin | "Lipitor, 20 mg nocte" | "Lipitor, 20 mg at night" |
| Medication list punctuation (OA2-16 latest override) | "Zyloric 300 mg" / comma-only lists / "; and" before the final drug | comma after drug: "Zyloric, 300 mg daily"; 2 drugs: "Drug, dose and Drug, dose"; 3+: "Drug, dose; Drug, dose and Drug, dose" — semicolons BETWEEN pairs, NO semicolon before the final "and" |
| Legitimate dose formats are first-class | (parser used to miss these) | ranges "5-10 mg four-hourly", combination strengths "Targin, 20/10 twice daily", unitless dose + frequency |
| Value/unit spacing and units (OA-15) | "37.8°C", "22 /min" | "37.8 °C", "22 breaths/min" (bpm, mmHg, °C, breaths/min are the vital-sign units) |
| Never strip clinical precision for word count | "smoking 20 cigarettes" | "smoking 20 cigarettes daily" |
| Diabetes house form (OA-12, Model Answer only) | "type 2 diabetes mellitus" in a Model Answer | "type two diabetes mellitus" (candidates keep "type 2" unpenalised) |
| Introduction purpose (OA-01/02/04) | "I am writing to update you regarding Ms Garcia's diagnosis and treatment." / "given a working assessment of possible MS" | "I am writing to update you regarding Ms Isabel Garcia's treatment for bacterial meningitis and request follow-up of her close contacts." / "I am writing to request your neurological assessment and management of Mr Weir, who has presented with features suggestive of multiple sclerosis." |
| Full name in the introduction (OA-03) | full name repeated anywhere in the body | allowed ONCE in the intro purpose clause ("regarding Ms Isabel Garcia"), then title + surname |
| Closure paragraphing (OA-06/07) | request merged into a body paragraph; contact offer merged into the request paragraph; verbatim request repeat | request sentence STARTS its own paragraph; universal contact offer is a separate FINAL paragraph; closure = remaining action only |
| Address block (OA-11) | "Elsternwick, Vic 3185" on one line | each component on its own line, copied from the task |
| No duplicated request | closure repeating the intro's request wording verbatim | reword one side (keep the closure wording that grounds); phrase matching never applies to candidates |
| Sentence length | >30 tokens | split (hyphenated words count as one; no minimum) |
| Anonymous recipient | "Dear Sir/Madam" + "Yours sincerely" | "Dear Sir/Madam" + "Yours **faithfully**" |
| Recipient spelling (source fidelity) | letter "Dr Malcolm Still" when the Taylor task spells "Dr Malcom Still" (or vice versa) | copy the task's spelling exactly — the Taylor source says "Dr Malcom Still" (checked when the task carries "Address the letter to ...") |
| Invented letter date (source fidelity) | letter dated 30 May 2015 when the notes' latest date is 23 May 2015 | use the source-supported treatment date (checked whenever the canonical notes are supplied) |
| Full name in the Re: line only (WA-12, owner 1 Dec 2026; supersedes the OA3-01 / OA2-04 / OA-03 introduction allowance) | "I am writing regarding Ms Isabel Garcia, ..." after "Re: Ms Isabel Garcia" | "I am writing regarding Ms Garcia, ..."; title + surname at the first mention of every body paragraph, then pronouns (a candidate who repeats the full name gets house coaching only) |
| Neutral recorded observation (WA-12, owner 1 Dec 2026) | "visibly anxious" removed although the notes record it | keep a clinically relevant observation the case notes record ("Mr Weir was visibly anxious and short of breath"); affect the notes do not record and judgemental labels stay out |
| Additive linkers (WA-05/WA-06, owner 1 Dec 2026) | "She also has hypertension." / "..., and also ..." as a connective | "In addition," / "Additionally," / "To add,"; the avoidance of but, so, hence, furthermore and moreover stays (for candidates: house coaching, never a grammar error) |
| Re: line and DOB layout (WA-07, owner 1 Dec 2026) | a forced comma or position | any of: "Re: Mrs Ann Donoghue, DOB: 12/03/1950"; the DOB right-aligned on the same line; the DOB on the next line (the validator reads it as part of the Re: line); always "Re:" and "DOB:", no brackets, no invented data |
| Word count (WA-08, owner 1 Dec 2026) | a deduction because a candidate's body is 168 words | generated Model Answers still aim for 180-200 body words; for candidates the count is information only |
| Doses in digits (WA-09, owner 1 Dec 2026) | "Salbutamol, six puffs" | "Salbutamol, 6 puffs"; digits for age, dates, vitals, results, doses and measurements; descriptive numbers in words |
| Date family (WA-10, owner 1 Dec 2026) | a mixed family called a grammar error | one family per letter (slash, written or dot); address and date in either order; for candidates house consistency only, and a.m./am or spacing is never penalised |
| Patient-name spelling is hard source fidelity (OA3-02) | "Mr David Taylr" / "Mr Davod Taylor" / Re: surname altered when the notes spell it exactly | copy the canonical notes' spelling everywhere (inert when the notes never name the patient; another person's name is never a spelling error) |
| DOB has priority over age (OA3-03) | "Re: Mr David Taylor, aged 55", or no DOB, when the notes record "DOB 01/08/1965" | "Re: Mr David Taylor, DOB: 1 August 1965"; "aged X" is correct only when the source supplies no DOB |
| Canonical "at" result wording (OA3-04, supersedes OA-10) | "a reduced glucose of 10 mg/dL" / headless "white cell count 14.0x10^9/L" | "a reduced glucose level at 10 mg/dL" / "the white cell count was 14.0x10^9/L" (Model Answer only; candidates keep every grammatical alternative) |
| HbA1c and LDL-C wording (WA-02, owner 25 Nov 2026) | "an HbA1c of 10%" / headless "HbA1c 10%" / "HBA1C" / "LDLC" / an expanded "LDL cholesterol" for a clinician reader | "HbA1c at 10%" or "an HbA1c level of 10%"; "LDL-C at 3.7 mmol/L"; standard notation HbA1c and LDL-C (generation style only: a candidate's "an HbA1c of 10%", "HBA1C" or "LDLC" is accepted, `docs/WRITING-FALSE-POSITIVE-WA-2026-11-25.md`) |
| No dangling treatment modifier (OA3-05) | "A catheter urine culture grew Staphylococcus saprophyticus, treated with five days of Keflex." | "... grew Staphylococcus saprophyticus, and Mr McDonald was treated with Keflex for five days." |
| Complete sentences, no fragments (OA5, audit §3.1) | "With poorly controlled diabetes, ... after a myocardial infarction." / "However, no effusion." / "Lives with her long-term boyfriend, ..." / "And prescribed eflornithine cream ..." / "... if clinically indicated. At your earliest convenience." | "Mr Mathis has poorly controlled diabetes, ..." / "... on the medial aspect, with no effusion." / "Ms Hoffmann lives with ..." / "Eflornithine cream was also prescribed ..." / "... if clinically indicated, at your earliest convenience." |
| Coordinated passive clauses keep their auxiliary (OA5, OA2-09) | "The Department of Human Services was notified, and family immunisation discussed." / "... and atorvastatin, 20 mg daily added." | "..., and family immunisation was discussed." / "..., and atorvastatin, 20 mg daily, was added." |
| Parallel "with" lists (OA5) | "with a petechial rash on the abdomen and legs, bruising on the left arm and unable to touch her chin to her chest" | "... bruising on the left arm and inability to touch her chin to her chest" / "..., and was unable to touch her chin to her chest" |
| No malformed word forms (OA5) | "is an ex-smokes of 35 years" / "has been continued smoking" / "social drinks alcohol" | "smoked for thirty-five years and quit seven years ago" / "has continued smoking" / "drinks alcohol socially" |
| No preposition before "today" (OA5) | "presented on today" / "At review on today, ..." / "Pathology on today showed ..." / "By today, attacks had become ..." | "presented today" / "At today's review, ..." / the real earlier source date ("On 4 January 2018, ...") |
| Possessive after a patient name (OA5) | "Mrs Clarke temperature was ..." / "in view of Mrs MacIntyre history" / "Erika fasting sugars" | "Mrs Clarke's temperature was ..." / "in view of Mrs MacIntyre's history" / "Her fasting sugars" |
| No typographic corruption (OA5) | "on the medial aspect . However" / "type two diabetes mellitus mellitus" / "... symptoms. today, Ms Day presented" | "on the medial aspect. However" / "type two diabetes mellitus" / "... symptoms. Today, Ms Day presented" |
| Introductory adverbial comma, every form (OA4-02 + OA5) | "On examination she appeared healthy" / "On admission Ms Pristiely's blood pressure" / "In August 2019 Mr Mills" | "On examination, she appeared healthy" / "On admission, Ms Pristiely's blood pressure" / "In August 2019, Mr Mills" |
| Descriptive numbers, no mixed forms, past-event ages in words (OA2-15 + OA5) | "30 to thirty-five cigarettes" / "5-six cigarettes" / "40 units of alcohol weekly" / "had an appendectomy at 15" | "thirty to thirty-five cigarettes" / "five to six cigarettes" / "forty units of alcohol weekly" / "had an appendectomy at age fifteen" (identification ages such as "aged 61" stay digits) |
| Time notation and superscript units (OA5) | "8am" / "BMI 29.2 kg/m2" / "18,000 cells per mm3" | "8 am" / "BMI 29.2 kg/m²" / "18,000 cells per mm³" |
| Vital signs always carry units (OA-15 + OA5) | "blood pressure 148/98" / "Pulse 96, blood pressure 110/70" | "blood pressure 148/98 mmHg" / "pulse 96 bpm, blood pressure 110/70 mmHg" |
| Generic medicine names lowercase (OA5) | "and Indomethacin, 25 mg twice daily" / "Frusemide, 40 mg daily" | "and indomethacin, 25 mg twice daily" / "frusemide, 40 mg daily" |
| Age agrees with the DOB at the letter date (OA5) | "Mr Greenbaum, a 23-year-old lawyer" with DOB 5 October 1994 in a letter dated 25 September 2020 | "Mr Greenbaum, a 25-year-old lawyer", or no age at all |
| Minors: DOB-derived child status (OA5) | "Re: Ms Sally Webster, DOB: 10 November 2003" and "Ms Webster" in a letter dated 21 February 2020 | "Re: Sally Webster, DOB: 10 November 2003" and "Sally" in the body |
| An adult is never called by the first name alone (OA5) | "I am writing to refer Erika for ..." / "Erika fasting sugars remain ..." | "I am writing to refer Miss Stone for ..." / "Miss Stone's fasting sugar levels remain ..." |
| Re: line title agrees with the pronouns (OA5) | "Re: Mr Betty Weston" with "Her sleep ...", "She reported ..." | the title and the pronouns both follow the source |
| "was born on" in the notes is a DOB (OA3-03 + OA5) | "Re: Mrs Mary Clarke" when the notes say "Mrs Mary Clarke was born on 17 September 1960" | "Re: Mrs Mary Clarke, DOB: 17 September 1960" |
| Re: line age when the source has no DOB (OA5) | "Re: Mr Allen Mathis" when the notes say "61 years old" and record no DOB | "Re: Mr Allen Mathis, aged 61" |
| Recipient block is exactly the task's content (OA5) | "Dr Helena Rao / City Eye Centre / 45 Bridge Street" for "a neuro-ophthalmologist"; "Dr Anne Childers" for "Dr Anne Childers MBBS FRANZCOG"; "London" without "NW1 2TG" | "Neuro-Ophthalmologist"; "Dr Anne Childers MBBS FRANZCOG"; "London" then "NW1 2TG" |
| Bare role recipient keeps the role salutation (OA2-17 + OA5) | "Gynaecology Registrar" recipient with "Dear Doctor," | "Dear Gynaecology Registrar," (still "Yours faithfully,"); a specialty-only recipient is a role too: "Cardiologist" → "Dear Cardiologist,", "a neuro-ophthalmologist" → "Dear Neuro-Ophthalmologist," (both "Yours faithfully,") |
| Sign-off shape (OA5) | "Yours sincerely, Doctor" followed by "Doctor" again | "Yours sincerely,", one blank line, "Doctor" |
| Letter type follows the task function (OA-05 + OA5) | an Emergency Registrar task whose notes say "needs admission ... for stabilisation" catalogued and written as LT-RR | re-catalogue as LT-UR and write the urgent contract |
| No paraphrased duplicate request (OA-07, OA2-05 + OA5) | intro "request your neurological assessment and management" + closure "assess Mr Weir and advise on further management" | the closure carries one DISTINCT next step ("consider MRI if clinically indicated") |
| Canonical request paragraph before the contact offer (OA-06 + OA5) | "Please monitor for signs of post-traumatic stress disorder ..." / no request paragraph | "I would be grateful if you could monitor Ms Wu for ..." as its own paragraph immediately before the contact offer |
| Discharge introduction states the ongoing-care request (OA-01 + OA5) | "I am writing to introduce Ms Pristiely, admitted on 2 August 2019 ... and discharged today." | "... and to request your ongoing monitoring during her recovery." |
| Background never opens or mixes into current paragraphs (OA2-12 + OA5) | remote history as the first body paragraph; smoking/allergies beside today's working diagnosis | current presentation first; background in one dedicated paragraph before the closure |
| No unidiomatic request wording (OA5) | "per this referral" / "for dermatologist review" | delete "per this referral" / "for dermatological review" |
| No emotional or affective observations (OA5; mental-health letters exempt) | "He is anxious and dyspnoeic" / "quite worried" / "in distress" / "no obvious anxiety" | state the symptom or reported concern neutrally, or omit it |
| No note-style query (OA5) | "acute asthma with query pneumonia" / "?pneumonia" | "acute asthma with suspected pneumonia" |
| Fatigue, not tiredness (OA5) | "has experienced tiredness, sore eyes ..." | "has experienced fatigue, sore eyes ..." |
| No illogical diagnostic wording (OA5) | "confirm the working diagnosis of possible fibromyalgia" / "A viral infection was assessed" | "assess Ms Topp and clarify the possible diagnosis of fibromyalgia" / "The assessment was a viral infection." |
| Neutral behaviour wording (OA5) | "medication non-compliance" / "defaulted on her follow-up" / "bizarre behaviour" / "drinks heavily" | "difficulty adhering to his medication" / "did not attend her follow-up appointment" / the observed behaviour / the exact quantity and frequency |
| Weight-based doses and alphanumeric brands are list items (OA5) | "isoniazid, 5 mg/kg daily, rifampin, 10 mg/kg daily, ..." / "insulin NovoMix30 25 units" | "isoniazid, 5 mg/kg daily; rifampin, 10 mg/kg daily; ... and ethambutol, 2.8 g twice weekly" / "NovoMix30, 25 units" |
| Formulation stays with the medicine (OA5) | "Salbutamol, 5 mg, nebules were given" | "Salbutamol nebules, 5 mg, were given" |
| One coherent medication frequency (OA5) | "glipizide, 5 mg twice daily each morning" | "glipizide, 5 mg twice daily" or "glipizide, two 5 mg tablets each morning" (whichever the source supports) |
| Chronology must be possible on the letter date (OA5) | "hurt his back at work on today and presented four days later" / "her last period of today" / "warfarin was recommenced on 26 February" in a letter dated 25 February 2015 | "hurt his back on 17 March and presented today, four days later" / "her last menstrual period was on 26 June 2019" / date the letter on the source's today |
| Letter date = the source's today / latest documented encounter (OA5) | MacIntyre dated 26 June 2019 (the LMP) when the source says Today's Date 24/08/19; Betty Johnson dated 25 February 2015 when the notes run to 21/03/15 | 24 August 2019; 21 March 2015 (numeric note dates count; appointments, planned dates and the LMP never do) |
| Owner-required material fact (OA2-14 + OA5) | Weir letter with dizziness and blackouts but no blood pressure | "His blood pressure was 88/70 mmHg." |
| HARD GLOBAL RULE: one functional request, never in both the introduction and the closure (OA6-01, judged by request concept, not wording) | intro "request follow-up of close contacts" + closure "contact close family and friends, ..."; intro "request your ongoing care pending outpatient endocrinological review" + closure "monitor Mrs Meadows's symptoms and electrolytes until her endocrinologist's appointment"; intro "for regular wound dressing" + closure "... for dressing changes"; intro "request your psychiatric assessment" + closure "confirm the diagnosis and provide further management" | the closure carries one DISTINCT source-supported step: "advise Ms Garcia's close contacts on prompt medical attention and observation, and consider chemoprophylaxis"; "encourage Mrs Meadows to attend her endocrinologist's appointment"; "visit Ms Sorocco daily for the first week and then once or twice weekly"; "provide further management"; "clarify the possible diagnosis" and "arrange bronchoscopy and biopsy to establish the diagnosis" remain correct |
| The closure requests only what the case notes plan (OA6-02) | "monitor Mrs Meadows's symptoms and electrolytes" when no case-note line plans that monitoring (a recorded result such as "Electrolytes: low sodium, high potassium" is not a plan) | request an action the notes plan: "arrange ... haemoglobin testing and INR monitoring" when the notes say "Haemoglobin should be checked" / "Refer to Queensland Medical Laboratory for INR monitoring" |
| A tablet count before the strength is one medication item (OA5 row + parser fix, 17 Sep 2026) | (validator used to read "two" as a drug name) | "Glipizide, two 5 mg tablets each morning, was continued." |
| QD and QOD are never written as abbreviations (owner, 9 Oct 2026; medication safety: QD is misread as QID) | "indapamide, 2.5 mg QD" / "warfarin, 5 mg q.o.d." | "indapamide, 2.5 mg once daily" / "warfarin, 5 mg every other day" |
| A medication frequency equals the case notes' frequency, by meaning (owner, 9 Oct 2026; Daniels) | the scan reads "Indapamide 2.5mg 1q.d." (once daily) and the answer says "indapamide, 2.5 mg four times daily" | "indapamide, 2.5 mg once daily". QD = once daily, QID = QDS = four times daily, QOD = every other day, Q6H = every six hours (NOT four times daily) |

Grounding note: premium wording still grounds — "fatigue, stress and lethargy" maps to case notes saying "tired, stressed and sluggish" (proven in production). Grounding is sentence-level traceability, not verbatim copying.

## 4A. CLINICAL ABBREVIATIONS AND SOURCE TRUTH (owner directive, 9 Oct 2026)

One permanent glossary, `ClinicalAbbreviationGlossary` (`Services/Rulebook/ClinicalAbbreviationGlossary.cs`), serves the Model Answer generator and validator, the candidate grader and the reviewer. `AiGatewayService` appends its `PromptSection` (guardrail 12) to every Writing system prompt, so no assessor depends on conversational memory. Capitalisation, dots and spacing vary (QD = Q.D. = q.d. = qd); two tokens are never fuzzy-matched to each other.

| Frequency | Meaning | | Administration | Meaning |
|---|---|---|---|---|
| QD / q.d. (quaque die) | once daily | | AC (ante cibum) | before meals |
| QID / q.i.d. (quater in die) | four times daily | | PC (post cibum) | after meals (also "presenting complaint") |
| QDS (quater die sumendum) | four times daily | | PO (per os) | orally |
| QOD / q.o.d. (quaque altera die) | every other day | | SL | sublingually |
| OD / o.d. (omni die) | once daily, **or right eye** | | IV | intravenously |
| BD / BID | twice daily | | IM | intramuscularly |
| TDS / TID | three times daily | | SC | subcutaneously |
| OM / mane | every morning | | | |
| nocte | every night | | | |
| HS / qHS | at bedtime | | | |
| PRN (pro re nata) | as needed | | | |
| STAT (statim) | immediately | | | |
| SOS (si opus sit) | if necessary | | | |
| Q4H / Q6H / Q8H | every four / six / eight hours | | | |

1. **Never confuse** QD (once daily), QID and QDS (four times daily) and QOD (every other day). An interval (Q6H) is not a count (QDS).
2. **OD depends on context:** omni die beside an oral dose; oculus dexter in ophthalmology/optometry or beside eye drops, OS or OU. The validator treats OD next to an eye cue as laterality (no frequency, no Latin finding); an undecided OD is reported, never guessed.
3. **Original case notes are the primary source of truth** for medicine, dose, frequency and route; history and diagnoses; symptoms, findings and results; dates and timelines; allergies and adverse reactions; actions completed versus still required; recipient and purpose. A Model Answer never overrides them, and a grader never penalises a clinically correct candidate wording that merely differs from the Model Answer. When the extracted note list and the original page disagree, the original page wins and the discrepancy is reported.
4. **Completed versus required:** "Notify the patient's doctor" is a pending action; "the patient's doctor has already been notified" is a completed one. Never turn one into the other and never invent an action the notes do not record. Prompt-level for the generator, semantic validator, grader and reviewer; for Model Answers the deterministic `completed_action_unsupported` (Critical, source-gated, conservative) fires when the letter says "has been notified / was referred / has been arranged, booked or scheduled / has been contacted" and the notes mention that action ONLY in plan form ("Notify", "Refer", "Arrange/Book/Schedule", "Contact") and never in a completed form (notified, informed, told, referred, referral, arranged, appointment, contacted ...). Ceiling: the reverse direction (a request for something the notes show as done) is not checked, because the retyped notes mix tenses ("Follow-up was arranged" for a planned review).
5. **Unclear or poorly scanned abbreviation:** never guess (QD is not QID because of a faint scan or an OCR slip). Check the page image/PDF; if unresolved, say so for owner review. The Daniels slip was exactly this: the scan reads `1q.d.` and the transcribed note said "four times daily".
6. **Detectors:** `medication_frequency_source_mismatch` (Model Answer Critical, source-gated on the canonical case notes; a candidate lane, if a caller ever supplies notes, gets a Minor coaching note only) and `latin_abbreviations_translated` (now also qd, q.d., o.d., qod, q.o.d., qhs, sos; never reads "q.d" inside "q.d.s" or "o.d" inside "q.o.d"; skips OD beside an eye cue). Meaning, not spelling: every frequency the notes give a medicine counts, and a letter is wrong only when its frequency matches none of them; once daily / every morning / at night / at bedtime are one family but morning versus night conflict. Ceiling: only the first frequency after a medicine mention is judged, brand/generic pairs are matched by the same word only, and neither the total daily dose in "1500 mg daily divided every eight hours" nor a weaning rate such as "by 5 mg weekly" is a frequency.
7. **Not bumped on purpose:** `ValidatorVersion` was NOT changed (a bump hides every stored Model Answer until re-import). The detector applies to every new validation, import and revalidation. The previously verified 223 answers were audited once, by a read-only prototype of the same logic (Medicine 55 from the 16 Sep export + 168 other-profession letters from the 22 Sep set, against the 21 Sep production notes): 122 medicine+frequency pairs in 61 letters were compared and no letter still contains a frequency abbreviation. Two mismatches: Pharmacy "ADR report re Mrs Daniels" ("four times daily" vs the scan's `1q.d.`, once daily; repair to "once daily") and Medicine "Erika Stone" ("glipizide, 5 mg twice daily each morning" vs the notes' "two tablets each morning"; the 16 Sep export, so confirm the live text). Repairs are re-imported with `includeSemantic: false`.

8. **Source precedence: CASE NOTES / SOURCE PDF > MODEL ANSWER (owner directive, 9 Oct 2026; permanent).** (a) A candidate is graded from the case notes, the task and the official criteria only. The stored Model Answer is display-only after grading (`WritingAssessmentV11ResultService.LoadVerifiedTaskModelAnswerAsync`); no grader, reviewer, applier or prompt builder reads it, so a wrong Model Answer can never penalise a candidate. Never feed a Model Answer to a grader or reviewer. If the extracted notes and the original page disagree, the original page wins and the discrepancy is reported (glossary rule C). (b) When an answer disagrees with the notes on identity, DOB or age, a date, the recipient, a medicine frequency, a completed-versus-planned action, a requested action the notes never plan, a vital sign re-labelled with a diagnosis or a discharge the notes do not support (`SourceFidelityChecks` in `WritingTaskModelAnswerService`), publishing is blocked: `ApproveAsync` refuses with `model_answer_source_conflict`, and when the case notes of a task change (`WritingTaskCaseNotesService.ReplaceAsync`: the editor and the PDF extraction) the published answer is re-checked against them and, on a conflict, held for admin review and hidden from candidates (`HoldReason: model_answer_source_conflict`). The admin repairs the text, re-imports it with `includeSemantic: false` and approves. A style finding never holds a published answer. Ceiling: a medicine dose, a side (laterality) and diagnosis wording have no deterministic source check; they rest on the documented semantic review and on the 9 Oct 2026 full audit below.
9. **Source grounding (grader and reviewer).** No finding may call a fact invented or not in the case notes when it is in the full extracted source (`WritingSourcePresence`, used by the applier, the reviewer prompt and the pipeline fallback). The verifier proves only dates (a DOB first of all), degrees (ROM) and vital signs / body measurements; a dose, frequency, duration, age, diagnosis or name is never suppressed by code and the reviewer is shown the matching source line instead. A sign on ANOTHER value in the same sentence ("flexion was 90 degrees with extension to -5 degrees") no longer blocks the proof for the claimed value (9 Oct 2026); a qualifier on the claimed value itself (`<90`, `~90`, `-90`, `90+`, `90 +/- 5`) still does. The 14 SourceGrounding and Precedence probes of the Validator self-check exercise this on the live server (the Physiotherapy DOB and 90-degree knee flexion, a real absence, the other side, a dose, the reviewer prompt, the grader prompt).

**One-click evidence:** Admin > Writing > "Validator self-check" (`POST /v1/admin/writing/validator-self-check`, `WritingValidatorSelfCheck.cs`) runs 45 golden cases (31 abbreviation and action cases: every frequency pair below, scan and table forms, OD vs right eye, completed vs pending actions incl. informed / initiated / encouraged / counselled; plus 14 source-grounding and source-precedence probes) through the deployed validator on the server and shows pass/fail per case. On-demand, admin-only, never CI, no database write, no AI call (owner-confirmed 9 Oct 2026). The matrix, for reference or to run by hand (no automated QA exists, see AGENTS.md): case note "Notify the patient's doctor" with the letter "Dr X has been notified" must be held (`completed_action_unsupported`), while the note "Notified Dr X" with the same sentence must pass; case notes `Indapamide 2.5mg 1q.d.` with the letter "four times daily" must be held, "once daily" must pass; the same for QID/QDS ("four times daily" passes, "once daily" is held), QOD ("every other day" passes, "daily" is held), BD ("twice daily"), TDS ("three times daily"), PRN ("as needed"), `1noct` ("at night"), and a medication table line `Nitrazepam 5mg 1noct`. A letter that contains "QD" or "q.o.d." must be held by `latin_abbreviations_translated`.

## 5. DETECTOR ↔ RULE MAP (as of 17 Sep 2026, cross-model audit — validator `writing-rules.cross-profession.2026-09-18.1`)

| Owner rule | Detector |
|---|---|
| OA2-01 owner gate over a clean validator | no detector — expressed as the regression suite itself plus the §13 evidence package: a visible defect with a PASS is a validator defect |
| OA2-02 admission/discharge must be evidenced | `discharge_function_missed` (notes prove admission AND discharge but the letter is a vague simple update) + `discharge_language_unsupported` (the opposite direction) |
| OA2-03 introduction purpose / no invented request | `intro_purpose_vague` + `closure_request_paragraph` |
| OA2-04 full patient identity, once, in the purpose clause | `body_uses_last_name_only` (allows "regarding/on Ms Isabel Garcia") + `re_line_full_name` + `re_line_identity_unsupported` |
| OA2-05 request placement, no mechanical duplication | `no_duplicated_request` + `closure_request_paragraph` |
| OA2-06 closure paragraphing is structural | `closure_request_paragraph` (Model Answer only) |
| OA2-07 no narrative semicolon | `semicolon_overuse` (ANY prose semicolon in a Model Answer; medication lists exempt) + `results_comma_splice` |
| OA2-08 result/vital grammar, no forced preposition | `result_noun_fragment` + `numerical_values_have_units`; no detector forces "at" or "of" |
| OA2-09 complete auxiliaries | `incomplete_clinical_construction` (incl. OA5 gapped passive auxiliary "..., and family immunisation discussed" and "with"-list parallelism "... and unable to touch ...", both Model Answer only) + `medication_passive_grammar` + `treatment_change_grammar` |
| OA2-10 supine wording | `supine_position_wording` |
| OA2-11 result head nouns | `result_head_noun` |
| OA2-12 dedicated late background paragraph | `background_paragraph_placement` (Model Answer only) |
| OA2-13 task- and reader-aware relevance | semantic validator checklist item 9 (not machine-checkable) |
| OA2-14 material vital sign, no invented interpretation | `vital_sign_interpretation_unsupported` + `owner_required_fact_missing` (Model Answer only; owner list in WritingRuleEngine.SeniorAuditG6.cs: Weir notes carrying 88/70 require "88/70 mmHg" in the body) |
| OA2-15 descriptive numbers as words | `number_style_words_vs_digits` + `lifestyle_frequency_precision` (both accept number-words) |
| OA2-16 medication separator override | `medication_list_punctuation` (no semicolon before the final "and") |
| OA2-17 role-based salutation | `role_salutation_matches_task` + role-aware `yours_sincerely_vs_faithfully` |
| OA2-18 allied-health readers | `non_medical_no_jargon` stays an intentional no-op; enforced through the prompt + the R2-15 false-positive control |
| OA2-19 canonical contact template | `canonical_contact_template` (Model Answer only) |
| OA2-20 house style is not candidate scoring | `WritingRuleProvenance` candidate behaviours + the candidate false-positive firewall in `WritingRev8HouseStyle.CandidateGradingRules` |
| OA2 Taylor brand/generic duplication | `brand_generic_duplication` |
| OA-01/OA-04 vague introduction purpose | `intro_purpose_vague` (working-assessment hand-off fires in both modes; topic-only intro fires for Model Answers when the letter carries a request) |
| OA-03 Re-line identity / intro full-name allowance | `re_line_full_name` + `body_uses_last_name_only` (one purpose-clause full name allowed in the intro) |
| OA-05 discharge vs simple update | `discharge_language_unsupported` (derived admission/discharge markers; never fires for LT-DG classification decisions) |
| OA-06 closure paragraphing | `closure_request_paragraph` (Model Answer only) |
| OA-07 duplicate request | `no_duplicated_request` (Model Answer only; closure region = last two paragraphs) |
| OA-08 sentence control | `semicolon_overuse` + `illogical_quantity_range` + `register_colloquial` (incl. "overweight long term", "bruising to her/his/the ...") |
| OA-09 voice + grammar | `incomplete_clinical_construction` + `medication_passive_grammar` (incl. "continued") + `treatment_change_grammar` |
| OA-10 results coordination | `results_comma_splice` (finite-clause splices; decimal-safe) |
| OA-11 address block | `address_punctuation` (Model Answer: any comma-joined components) |
| OA-12 diabetes words / descriptive numbers | `diabetes_type_words` (Model Answer only) + `number_style_words_vs_digits` |
| OA-13 abbreviations | `register_colloquial` ("MRI imaging") |
| OA-14 per-paragraph naming | `paragraph_start_patient_name` |
| OA-15 units + spacing | `value_unit_spacing` + `numerical_values_have_units` + `respiratory_rate_unit_style` (bare "22 /min") |
| Source fidelity: letter date | `letter_date_unsupported` (needs canonical notes, the task or the scenario TodayDate; Model Answer: equals an explicit today's date, never earlier than the latest documented encounter, never later than every documented date; written and numeric note dates both read) |
| Source fidelity: recipient spelling | `recipient_name_mismatch` (needs the task's "Address the letter to ..." block) |
| Note-form medication voice | `medication_passive_grammar` |
| Smoking/drinks daily frequency | `lifestyle_frequency_precision` |
| Colloquial/vague/judgmental wording (incl. "for a long time", "appeared anxious") | `register_colloquial` — **no case-notes exemption by design** |
| Latin abbreviations (incl. nocte, mane; QD, QOD, o.d., qhs, sos since 9 Oct 2026) | `latin_abbreviations_translated` |
| Pending action never presented as completed (9 Oct 2026, section 4A) | `completed_action_unsupported` (Model Answer Critical; source-gated; `WritingRuleEngine.CompletedAction.cs`) |
| Medication frequency equals the case notes' frequency (9 Oct 2026, section 4A) | `medication_frequency_source_mismatch` (Model Answer Critical; source-gated; `WritingRuleEngine.MedicationFrequency.cs`) |
| Dose/list syntax (ranges, ratios, semicolons) | `medication_list_punctuation` + `MedicationItemRe` |
| Minor/adult naming (age attribution) | `WritingPatientAgeExtractor` (relatives' ages never classify the patient); for Model Answers the DOB-derived age at the letter date decides (0-17 child, 18 adult) before any naming detector runs, and `minor_naming_convention` also flags a titled child reference in the body |
| OA3-01 introduction full-name freedom | `body_uses_last_name_only` (intro free; post-introduction recurrence fires) |
| OA3-02 patient-name spelling fidelity | `patient_name_spelling` (needs canonical notes that name the patient) |
| OA3-03 DOB priority over age | `re_line_dob_priority` (needs canonical notes carrying a DOB) |
| OA3-04 canonical "at" result wording | `result_at_wording` (Model Answer only) + `result_noun_fragment` (of -> at repair) |
| OA3-05 no dangling treatment modifier | `dangling_treatment_modifier` (both modes) |
| OA4-01 address and render layout | `address_slash_separator` (slash-joined address components) + `salutation_re_same_line` (salutation and Re: on one physical line) + `address_punctuation` |
| OA4-02 introductory adverbial comma | `intro_adverbial_comma` (Model Answer only; OA5 extends it to every phrase and date form whatever word follows) |
| OA4-03 patient title fidelity | `patient_title_mismatch` (title switch inside the letter; OA5 adds the Re: line title vs the letter's pronouns, Model Answer only) |
| OA5 complete sentences / no fragments (audit §3.1) | `sentence_fragment` (Model Answer only: linker + verb with no subject, coordinator start, bare-verb start, subjectless ", and was" clause, and verbless sentences) |
| OA5 malformed word forms (converge-run damage) | `malformed_word_form` (Model Answer only: "a/an ex-/former smokes/drinks", "has been continued smoking", "social drinks alcohol"; doubled words belong to `typographic_corruption`) |
| OA5 malformed "today" phrases | `malformed_today_phrase` (Model Answer only; "on/at/since today", "<visit noun> of today", "by today" + past narration, sentence-initial "By today") |
| OA5 possessive after a patient name | `missing_possessive_name` (Model Answer only; title + surname or the Re: line first name directly followed by a possessed noun phrase from a closed lexicon) |
| OA5 typographic corruption | `typographic_corruption` (Model Answer only; space before punctuation, doubled words except had/that and capitalised place names, lowercase sentence start) |
| OA5 descriptive numbers, time notation, vital units, generic names | `number_style_words_vs_digits` + `value_unit_spacing` + `numerical_values_have_units` + `conditions_lowercase` (each extended with a Model-Answer-only branch: mixed ranges / alcohol / past-event ages; "8am" and "kg/m2"; a unit directly after every vital value; capitalised generic medicines mid-sentence) |
| OA5 age / DOB consistency | `age_dob_inconsistent` (Model Answer only; DOB-derived age at the letter date, else the notes-stated age; relatives' and past-event ages ignored) |
| OA5 adult first-name use | `body_uses_last_name_only` (Model Answer branch: a bare first name for a known adult) |
| OA5 "was born on" DOB | `re_line_dob_priority` (Model Answer branch: "<patient> was born on <date>" in the notes when no DOB label exists) |
| OA5 Re: line age when the source has no DOB | `re_line_age_when_no_dob` (Model Answer only; needs canonical notes that state the patient's age and carry no DOB/"born on" entry; patient age via `WritingPatientAgeExtractor`) |
| OA5 recipient block copied exactly from the task | `address_content_unsupported` (Model Answer only; needs the exact Writing Task with a "letter ... to"/"write to" recipient instruction; token containment against task + notes, dropped name/post-nominal/postcode check; defers misspelled recipient names to `recipient_name_mismatch`) |
| OA5 bare role salutation | `role_salutation_matches_task` (Model Answer branch: a role recipient line written without "The") |
| OA5 sign-off shape | `signoff_designation_present` (Model Answer branch: text after the closing phrase, repeated designation, extra lines) |
| OA5 letter type follows the task function (OA-05, DECISIONS C.17) | `letter_type_function_mismatch` (Model Answer only; source-gated: a routine-referral task whose case notes carry a present urgent plan or whose Writing Task addresses the letter to an emergency role; negated/past lines and suspected cancer alone never fire) |
| OA5 request function and closure | `no_duplicated_request` (paraphrased duplicate) + `closure_request_paragraph` (canonical "I would be grateful ..." paragraph before the contact offer, all professions except LT-OT) + `intro_purpose_vague` (discharge/"introduce" intro without an ongoing-care request) — each branch Model Answer only |
| OA5 background placement in any body paragraph | `background_paragraph_placement` (Model Answer branch: background opening a paragraph before current content, or mixed into a current paragraph) |
| OA5 register and neutral behaviour wording | `register_colloquial` (Model Answer branches: emotional observations with a mental-health exemption, "query X"/"?X", "tiredness", "confirm the working diagnosis of possible X", "<condition> was assessed", "per this referral", "dermatologist review") + `judgmental_labels` (compliance, defaulted, bizarre behaviour, drinks heavily) |
| OA5 medication syntax extensions | `medication_list_punctuation` (Model Answer branches: weight-based doses and alphanumeric brands, stranded formulation; `semicolon_overuse` exempts the extended list) + `medication_frequency_conflict` (Model Answer only; a multiple daily count followed directly by one time-of-day slot) |
| OA5 narrated chronology | `narrated_chronology_contradiction` (Model Answer only; no notes needed: a past event dated after the letter date, "today ... and ... N days later", "last period of today" in a pregnancy; future/planned sentences exempt) |
| OA6-01 same functional request in introduction and closure (HARD GLOBAL RULE) | `no_duplicated_request` branch `DetectCmaDuplicatedRequestConcept` (Model Answer only; request concepts compared between the introduction and the closure request sentence: contact follow-up, interim care until the same review, dressing, diagnosis confirmation after an assessment request; stands down when the verbatim or family branch already reports the letter) |
| OA6-02 closure requests only what the notes plan | `request_action_unsupported` (Model Answer only; source-gated on the canonical case notes: a monitor/check/repeat/measure/track/test request for blood pressure, electrolytes, renal function, INR, haemoglobin, glucose, weight, symptoms, medications, liver function, lipids, thyroid function, full blood count or oxygen saturation needs a case-note line that plans monitoring of that parameter) |

Every check id carries provenance (authority tag + score-bearing/coaching-only/accept-alternative) in `WritingRuleProvenance.cs` and an OET criterion mapping in `WritingAssessmentV11RuleEngine.CheckIdCriteria`; the completeness contract is test-enforced.

## 6. SCOPE GATE

Medicine (5 live types: DG Garcia, NM Weston, RR Weir, TR McDonald, UR Taylor — Medicine has no OT unless the production catalogue gains one; never invent a fake task) → repaired, revalidated and stored under the current rule-pack hash → **STOP: full owner-review pack** → owner approval → Nursing → owner review → remaining professions → Track B → 224 catalogue. Each gate requires explicit owner approval. All five Medicine letters are permanent regression fixtures; treat them as the reference standard.

**Senior Assessor Release Audit scope note (16 Sep 2026):** every OA5 detector and every OA5 branch added to an existing detector runs for **Model Answers only** — candidate scoring, the parity snapshots and the candidate false-positive firewall are unchanged (firewall item 26 in `WritingRev8HouseStyle.CandidateGradingRules`). The rule rows are global (all six canonical packs), and `closure_request_paragraph`'s canonical-request branch applies to every profession except Other Letters, so non-Medicine Model Answers that open the pre-contact paragraph with "Please ..." will also be held. Source-data fixes the validator cannot make: add the Weir DOB row (20 Sep 1970) and the Priya Sharma 10/02/19 and MacIntyre "Today's Date: 24/08/19" entries to production notes; re-catalogue Cochrane and OET test 14 as LT-UR. Bumping the validator hides every stored Model Answer (all professions) until each is re-imported with `includeSemantic=false` and re-approved.

---

*Handoff trail: `.tools-state/rev8-writing/AGENT-HANDOFF-WRITING-REV8.md` → `REV9` → `REV10` → `REV11` → `REV12` (local machine). This document is the permanent, in-repo home of the rules.*
