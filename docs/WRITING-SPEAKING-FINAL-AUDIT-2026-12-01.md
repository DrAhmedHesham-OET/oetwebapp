# Writing & Speaking final quality audit: engineering record (owner brief 1 Dec 2026)

Source: owner brief "Final Writing & Speaking Quality Audit and Acceptance Requirements" (AI Command Centre, 1 Dec 2026,
release decision NOT READY FOR ACCEPTANCE). This file is the engineering half of the evidence pack the brief asks for: what was
changed, why, where, and the honest status of every gate. **Nothing here was compiled, run or tested on a workstation** (AGENTS.md
compute rule and NO AUTOMATED QA rule): compilation happens in `Build images`, and everything else is **not tested - owner QA**.
The brief's final milestone (READY FOR OWNER ACCEPTANCE) needs the owner's own sign-off and stays open.

## 1. Owner Writing rules W-01..W-09 (section 01) and their registry ids

W-01..W-09 are audit labels. They are now canonical registry rows `WA-05`..`WA-13` (`docs/canonical-rules/OET_AI_Rules_Master.jsonl`,
registry release `v1.6-final-audit`, SHA-256 `1653ad92ec9867294fb27b01da751ca43fe19c77a2b1935fdad5bf566f4f9e32`; every Writing pack at
`2.7.0-final-audit`; table and reconciliation in `docs/canonical-rules/README.md`).

| Label | Id | Model Answer (generation, validator) | Candidate grading |
|---|---|---|---|
| W-01 additive linkers | WA-05 | "In addition," / "Additionally," / "To add,"; connective also/but/so/hence/furthermore/moreover held (`linker_avoid_words`, Factory `ConnectiveAlso`) | house coaching, never a grammar error (firewall 41, guard `additive_linker`); a real fault in the sentence stays |
| W-02 "To add," | WA-06 | accepted | accepted; a finding against the phrase alone is a false positive (firewall 42, guard `additive_linker`) |
| W-03 Re:/DOB | WA-07 | comma, right-aligned or next-line DOB all accepted: `ParseLetter` joins a DOB continuation line to the Re: line | layout never a finding (firewall 43, guard `reference_line_layout`); an invented or wrong DOB stays real |
| W-04 word count | WA-08 | generated answers still aim for 180-200 body words | information only: `letter_body_length` is Info for candidates, message "This is information only"; a length-only finding is replaced (firewall 3 and 44, guard `word_count_guide`) |
| W-05 numbers | WA-09 | digits for doses and clinical values, "6 puffs" (rule 18) | "6 puffs" never rewritten (firewall 45, guard `dose_digits`); a changed dose stays real |
| W-06 dates & layout | WA-10 | one date family (`date_format_consistent`) | coaching only (provenance `CoachingOnly`, firewall 46, guard `date_format_family`); a.m./am and spacing never penalised; an extra full stop or a wrong date stays real |
| W-07 urgent referrals | WA-11 | structure rule 16 (urgency in the introduction, acute visit first, history, active conditions with medicines, closure) | judged by function: `urgent_intro_contains_urgent` accepts any clear urgency wording for candidates (firewall 47) |
| W-08 name & wording | WA-12 | full name only in the Re: line (supersedes OA3-01/OA2-04/OA-03; `DetectFullNameRepeated` no longer exempts the introduction; Factory `CheckFullNameRepeat`); a neutral observation the notes record is kept (`AffectRecordedInNotes` in `register_colloquial`) | full-name repetition is coaching (firewall 18); a neutral recorded observation is never a finding (firewall 48, guard `neutral_observation`) |
| W-09 professional output | WA-13 | no brackets/placeholders/contractions, correct sign-off and designation, source meaning preserved (rule 4) | brackets coaching unless clarity suffers (firewall 49); transcription markers such as `[illegible]` are not the candidate's brackets |

"Never double-count a finding across criteria" is now firewall wording ("one problem is reported ONCE, under ONE criterion") and a
reviewer instruction ("keep the stronger one and rule the other duplicate").

Versions moved: `WritingRev8HouseStyle.Version` `owner-final-audit-wa-2026-12-01.1`, reviewer prompt `writing-review.v6`
(`writing.review.v6`, `writing.review.enh.v6`), candidate grading version `2026-12-01.1`. `WritingRuleEngine.ValidatorVersion` is unchanged on
purpose, so no stored Model Answer is hidden by this release.

Files: `Services/Rulebook/WritingRev8HouseStyle.cs`, `WritingRuleEngine.cs`, `WritingRuleEngine.Rev8.cs`, `WritingRuleEngine.SeniorAuditG5.cs`,
`WritingRuleProvenance.cs`, `AiGatewayService.cs` (guardrail 10), `Services/Writing/WritingValidWordingGuard.cs`,
`Services/Writing/Review/WritingReviewPrompt.cs`, `Services/Writing/WritingGradingParityCheck.cs`, `Services/Writing/WritingValidatorSelfCheck.cs`,
`WritingSubmissionEvaluationPipeline.cs`, the registry, the builder and the 13 packs.

## 2. Gate A evidence: the 31 reported findings

The owner's two reports were letter-only runs without case notes or task, so source-dependent points stay unverifiable until the originals are
supplied (the brief says the same). "Now" is what the code does after this release; it is the designed behaviour, **not a re-run**.

### Donoghue (typed, 11 findings)

| # | Brief | Now |
|---|---|---|
| 1 She also experiencing | REVISE: real missing auxiliary | kept: the guard never demotes a message about a missing auxiliary or fragment (`StructureDefect`); self-check AU-N01 |
| 2 Recounselling regarding... | REVISE | grader point stays; the firewall forbids changing the meaning ("counselled again") |
| 3 Assess urgently serum sodium | KEEP | unchanged |
| 4 Her mother's falling ... right hip | REVISE | unchanged (real determiner point) |
| 5 On 01 January 2024 | STYLE | coaching only: guard `date_format_family`, provenance of `date_format_consistent`; self-check AU-W06a |
| 6 SSRI and thiazide | KEEP | unchanged |
| 7 alternative antidepressant | KEEP | unchanged |
| 8 sertraline-indapamide interaction | KEEP | unchanged; certainty kept (firewall WA-04) |
| 9 To add, | REJECT | false positive, no deduction: guard `additive_linker`; self-checks AU-W01a, AU-W01c |
| 10 ...highly appreciated | STYLE | grammatical; not deleted (firewall "never forced rewrites") |
| 11 Re:/DOB alignment | REJECT | layout accepted: guard `reference_line_layout`, `ParseLetter` next-line DOB; self-checks AU-W03a/b and the WA-07 rows |
| 168 words | no penalty | Info only; self-check AU-W04 |
| "yesterday" | house precise-timing preference | coaching message for candidates, Model Answer still avoids it |

### Sullivan (handwritten, 20 findings)

| # | Brief | Now |
|---|---|---|
| 1 Patric/Patrick, 2 telmisarton, 3 Sabutamol, 10 concers, 14 Your sincerely, 18 "2 a.m. ." | VERIFY against the handwriting | see section 3 (OCR-uncertain spans are separated from candidate errors) |
| 4 comma splice | KEEP | unchanged |
| 5 deterioration / list | REVISE, keep visible anxiety if source-supported | the observation is kept (WA-12) |
| 6 in further symptoms worsening | KEEP | unchanged; "ED" is a familiar abbreviation (firewall 12) |
| 7 recommend withholding of | REVISE | "recommend" itself is valid; grader keeps only the clarity point |
| 8 Concederation / semicolon | KEEP | spelling real; brackets are house style (WA-13) |
| 9 inhaled corticosteroid; such as | KEEP | unchanged |
| 11 RR at 22 | REVISE | "at" accepted (WA-01); RR is a familiar clinical abbreviation for a GP (firewall 12) |
| 12 inhaler dose / upto | KEEP | real; the guard never demotes a frequency or "up to" message (`DoseDefect`) |
| 13 To add / episode subsiding | REVISE | "To add" not wrong (guard), the fragment after it stays real; self-checks AU-W01a, AU-N02 |
| 15 08/01/2024 | STYLE | coaching only (WA-10) |
| 16 concerns of / hyphen | REVISE | "regarding" itself is never flagged |
| 17 Please if you have... | KEEP | unchanged |
| 19 Salbutamol, 6 puffs | REJECT | digits kept: guard `dose_digits`; self-checks AU-W05, AU-N05, the WA-09 Model Answer row |
| 20 visibly anxious | REJECT | neutral observation kept: guard `neutral_observation`, `AffectRecordedInNotes`; self-checks AU-W08, AU-N07, AU-N08 and the WA-12 rows |
| 197 words, full-name repetition | fine / check | Info only; full-name repetition is coaching (WA-12) |

Self-check rows (Admin > Writing hub > Validator self-check; on demand, never CI): parity cases `AU-W01a`..`AU-W08` and negative controls
`AU-N01`..`AU-N10` (`WritingGradingParityCheck`), the prompt contract rows for firewall 41-49 and "Never double-count", and the Model Answer
rows of group "Final audit" (`WritingValidatorSelfCheck`: full name in the introduction, recorded/unrecorded affect, linkers, "6 puffs",
transcription markers, the four Re:/DOB layouts).

## 3. Writing assessment (section 04)

**Root cause of "Donoghue as an image returned 0 words"** (code reading; the original file was not available to replay):
the page reader labels every printed line `origin: "printed"` and keeps only handwritten lines (`WritingPaperSourceCheck.JoinHandwritten`),
so a typed or printed letter came back as `""`. The reader treated `""` as a success (only null failed), the OCR fallback ran only on null,
the endpoint returned 200 with a warning, and the page card showed a green "Read: 0 words" that the letter text then silently dropped.

Fixed in the Command Centre reader only (`AiccWrLetterReader`; candidate Paper-Based grading is unchanged):

- A page whose lines are all printed is a **typed page**: its text is kept (booklet text still removed), reason `typed_page`.
- Every empty read carries a reason (`blank`, `all_text_excluded_as_printed`, `unreadable`, `rotated_or_cropped`, `provider_error`) and its
  word count. A 0-word read is a **failed** card with "Retry (about $X)", "Try the second reader (about $X)" and "Type this page instead (free)".
  The second paid reader never runs silently (`aicc.wr.read_fallback_requires_confirm`, on).
- Assess is disabled while any page has no text or the pages changed after the text was built, and it names the page. The server refuses fewer
  than `aicc.wr.assess_min_words` (30) words (`writing_assess_too_short`).
- **Handwriting**: the check dialog shows each page image beside its transcript with uncertain spans (`[?]`, `[crossed out: ...]`) highlighted;
  rotating a read page asks first and marks it "Needs reading again". The admin must tick "I have checked the transcript against the pages"
  (enforced on the server, `writing_assess_transcript_unconfirmed`). A finding that touches an uncertain span is classified
  `verify_transcription` ("Check the handwriting before treating this as the candidate's error"), never an error.
- **Letter only**: quality levels per criterion, Content reads "Not assessed: no case notes", no overall score, no /500. Layout checks accept a
  DOB line under Re: and either order of date and address; body length is information only. Findings pass through the valid-wording guard.
  Prompt `aicc-wr-letter-only.2026-12-02.1` carries the owner rules.
- **Full assessment**: case notes and task by upload or a linked platform task ("Use a platform task", searched by id, code or title); the
  writer's role comes from the task. A transcribed letter is graded as a paper transcript. The Model Answer is never loaded.
- **Every finding** carries a criterion, quote, explanation, severity, correction, a rule id (the registry row, `WA-nn` from the guard, or
  `criterion:<name>` for a grader finding) and a classification: `error`, `house_style`, `acceptable_alternative` or `verify_transcription`.
  The report shows them in three groups; only errors are faults.
- **Stored and reused**: the run stores the source, confirmed transcript, page metadata (hash, size, page number; no page bytes), the primary
  grade before review, the reviewer result, prompt/house-style/rulebook versions and the final report; the report download rebuilds from the
  stored run without a new paid call.
- **Spend**: Assess shows its estimate (`aicc.wr.assess_full_estimate_usd` 0.40, `aicc.wr.assess_letter_only_estimate_usd` 0.05,
  `aicc.wr.read_page_estimate_usd` 0.02), asks for confirmation, and is refused while the review switch or Writing paid-calls switch is off or a
  dollar limit is reached. Each page read and each run writes a Command Centre ledger row; the report's Cost box shows estimate and actual
  (the actual is the run's AI usage rows when they can be tied to it, otherwise shown as unknown).

Endpoints (base `/v1/admin/ai-command-centre/writing`): `POST /assess/read-page` (new fields `allowFallback`, `draftId`),
`GET /assess/estimates`, `GET /assess/tasks?query=`, `POST /assess` (new optional fields).

## 4. Writing Factory (sections 05-06)

- **Exam-style candidate case notes** (`AiccOetPdf.AddCaseNotes`): profession title, reading 5 and writing 40 minutes, patient block, section
  headings as sub-headers, facts as plain bullets, and a Writing Task box with "Write to:", the purpose and "In your answer". Candidate pages
  print only "Version N": no hash, status, approver, line ids, relevance labels or model answer. A "Candidate view" card on the asset page shows
  the same paper.
- **Headings are not patient facts**: a heading line (short, ends in a colon, no digit, or a date only) is stored as `kind: heading`, excluded from
  relevance, evidence and fact counts (the melanoma draft's six disagreements included headings).
- **Human relevance decisions**: each relevance disagreement has Keep author / Accept reviewer with an optional note, who and when
  (`POST /v1/admin/ai-command-centre/writing/versions/{versionId}/relevance-decisions`, audited `writing.relevance_decision_recorded`). An open
  disagreement shows as a Medium issue on the analysis screen and in the review pack.
- **Urgent referral, active treatment** (`AiccWrEvidenceMap.CheckUrgentOngoingTreatment`): in an urgent referral a current medicine whose line is
  neither cited nor labelled background/irrelevant is a High finding; a labelled one is listed as information with the label as its recorded
  justification. Nothing irrelevant is inserted automatically.
- **Full name after the Re: line** (`AiccWrValidators.CheckFullNameRepeat`, WA-12): the melanoma introduction's "Mrs Helen Marlowe" is now caught.
  Why it was missed before: OA3-01 (15 Sep 2026) allowed the full name in the introduction and the platform validator exempted it; WA-12 withdraws it.
- **Length is a style signal**: the 90-word paragraph and introduction guides are worded as a style signal naming the guide, never an error.
- **Linkers**: "also" is flagged only as a connective; "In addition", "Additionally", "To add" never.
- **Reference tasks**: case-note generation is shown up to `aicc.wr.reference_tasks_count` published tasks of the same profession (same letter type
  first) as LAYOUT reference only, through the case-note answer guard, never a model answer, ids recorded in `_generation.referenceTaskIds`.
- **Exports**: Case Notes PDF (candidate only), Model Answer PDF, Pack, and the new full internal **review pack** (`kind=review-pack`, any status,
  watermarked while unapproved). An unapproved draft only ever prints the DRAFT - NOT APPROVED watermark.
- **Status wording**: `code_validated` now reads "Automatic checks passed - not reviewed" on every Command Centre panel; a "what this check
  does not cover" line sits under the rulebook check, and the hash badge reads "File intact".
- **Open asset**: a failed analysis now shows the error, the version picker and "Try again" instead of an empty page.

Tunables: `aicc.wr.reference_tasks_enabled` (on), `aicc.wr.reference_tasks_count` (1, 0-3), `aicc.wr.reference_task_max_chars` (6000, 1000-20000);
`aicc.wr.discouraged_connectors` default now includes `also` (a saved admin value wins).

Round 2 (2 Dec 2026):
- **Apply this correction**: a finding that carries a correction has an "Apply this correction" button
  (`POST /v1/admin/ai-command-centre/writing/versions/{versionId}/apply-correction` `{correctionId}`, editor tier, audited
  `writing.correction_applied`). It creates a new draft version; the approved or live version is never edited in place.
- **Rules applied are logged**: each generation records the rule ids it was given (`_generation.rules`), shown on the asset page.
- **Purpose safety check** (`AiccWrValidators.CheckPurposeSafety`): the candidate sees `task.purpose`, so a relevance label, a case-note line id,
  a mention of the model answer, or a number, date, dose or titled name that is not in the case notes or task is a Medium finding.
- **Import cap counts facts only** (headings no longer count towards the import limit).
- **Every export format as a review copy**: an unapproved draft downloads as PDF, DOCX, JSON or Markdown marked DRAFT - NOT APPROVED in the
  content and the file name, audited as a review copy (`reviewCopy=true`); a clean export still needs the approval.
- **Letter assessment**: each page shows whether it was edited by hand, the report sums the cost of every run, and each new run gets a new
  draft id; house-style recognition now uses the guard's own kind (`WritingFindingClassifications.For`), not its message text.

## 5. Speaking Factory (section 07)

- **Three outputs from one scenario**: candidate card PDF, role-player card PDF (setting, role, background and prompts only: no persona,
  hidden facts or banner) and a separate **internal persona PDF (CONFIDENTIAL)** (`kind=persona`); the pack is candidate page + role-player page,
  no cover page. UI labels say "Role-player card" and "internal AI persona".
- **Disclosure triggers are topics, not phrases**: any question that reasonably asks about the topic unlocks a fact; optional `alsoAccept`
  equivalents; question detection works on every clause of a line. Two facts sharing a trigger topic is a High finding (the breathlessness
  brother's-death conflict class). A "never" fact needs a stated purpose (High otherwise).
- **Five-minute feasibility**: more than `aicc.speaking.max_tasks` (5) tasks or a background over `aicc.speaking.max_background_words` (120) is High;
  a card over its one-page word guide is a Low warning (a word count, not a page measurement).
- **No guarantees** (Medium), task lines that carry a hidden fact's keyword (Medium), persona safety-net, branches and a LIKELY ending (never a
  forced script; a missing ending is Medium, no longer blocking). The generator is told the same, plus no specialist diagnostic knowledge and no
  invented clinical timing; clinical timing it cannot source goes to `clinicalReviewNotes`, printed in the persona PDF for the clinical reviewer
  (the warfarin INR timing).
- **Simulation**: an early disclosure is certain only when no question or reassurance came first; otherwise it is a non-blocking advisory.
  The judge now also reports `invented_fact` (High).
- **Live acceptance**: the real-audio test runs a preparation countdown (`aicc.speaking.live_test_prep_seconds`, 180) then a speaking countdown
  (`aicc.speaking.live_test_speak_seconds`, 300) with a one-minute notice; three new checklist points (no invented facts, natural turn-taking,
  natural close); "Discard and restart" on both tests (`.../card-tests/{id}/abandon`, `.../live-tests/{id}/abandon`, audited); the text card test
  can download its transcript.

Round 2 (2 Dec 2026):
- **The live call ends at speaking time**: when the speaking countdown reaches zero (plus `aicc.speaking.live_test_grace_seconds`, 10) the call
  is closed (peer connection and microphone), not left to the provider's own limit (`aicc.speaking.live_test_end_at_time`, on).
- **Live transcript**: the patient's lines are shown as they are spoken and can be downloaded.
- **Text card test countdowns**: preparation and role-play countdowns like the exam.
- **Card times from tunables**: the published card times read `aicc.speaking.card_prep_seconds` (180) and `aicc.speaking.card_roleplay_seconds`
  (300).
- **Separate export parts**: the Library exports a scenario as the candidate card, the role-player card or the persona on its own
  (`part=candidate|roleplayer|persona`), or all three together.
- **Specialist and timing checks** (advisory, word matching, never blocking): a candidate task that asks for specialist knowledge
  (`aicc.speaking.specialist_task_terms`) is a Medium finding; a clinical timing in the cards or persona (next week, in N days, every N hours,
  INR or blood-test timing) that the clinical review notes do not mention is a Low "needs clinical confirmation" finding, also printed in the
  persona PDF. Question detection is stricter: a clause is a question only when it starts with a question word or an inverted auxiliary with a
  subject ("do you", "is it"), so "If you have pain, do let me know" is a request.

## 6. Owner workflow and cost (sections 08-09)

**One-screen workflow (section 07).** Every Writing task and Speaking scenario page now carries one action bar (`VersionWorkflow`,
`asset-action-bar.tsx`) that shows the order of work (review, approve, stage, publish) and does Start review, Approve, Stage, Publish, Unpublish
and Rollback in place; Preview, Edit, Validate, Request revision and the PDF downloads stay on the same page. The bar is also in Library and
publishing and in the Review centre. A disabled button prints the exact reason as a visible line. The status badge explains its state
(`AiccStateMachine.Describe`), and the approval panel (`GET /v1/admin/ai-command-centre/versions/{versionId}/approval-status`, database reads
only) lists each required check as done, missing, stale, failed or pending, with blockers and the next action. Findings show their rule id
(`version-findings.tsx`). Approval still needs a Super Admin on the server, never publishes, and the approved PDF downloads without a new
model call. "Open" keeps the asset and version in the address (`url-state.ts`), so a refresh or re-login reopens the same item, and an item that
cannot be shown says why instead of an empty page.

**Cost ledger (section 08).** Every Command Centre provider call writes one ledger row with a new detail column (`AiccLedgerEntries.DetailJson`,
migration `20270321090000_AiccLedgerDetailJson`, additive and nullable): job, step, asset and version ids, operation, reviewer role,
provider and model (requested and served), input, output, cache-read and cache-write tokens, OCR pages, retries, start and finish times,
estimated cost and the provider's reported charge, a billing account label, the funding source, the outcome and a platform-written failure
reason (never the provider's raw error text, never a key, never patient text).

- **Billing account**: `<provider row> / key <first 12 hex of SHA-256>` (the key itself is never stored or shown); subscription rows say
  "subscription account (no API key)".
- **Funding** is the platform's inference from the admin-entered credit grants (Admin > AI Pipelines > Credits & grants): `api_credit` while an active
  API-credit grant has balance, `cash` once it is spent or expired, `subscription` for a subscription account, `unverified` when nothing is
  recorded. It is not read from the provider's billing console: reconciling it against the Claude Console is the owner's step (Gate F).
- **Usage ledger tab**: ranges include This month and Last month, daily and monthly totals, cost per job and per step, a "Calls with no job"
  line, a breakdown by provider, model, operation, funding or account, and **Export CSV** (Super Admin only,
  `GET /v1/admin/ai-command-centre/ledger/export.csv`, 37 columns, spreadsheet-formula guard). The per-call list is in the CSV
  (`GET .../ledger/calls` serves it to the API but the tab shows totals).
- **Operations tab**: a period report (`GET .../ops/reconciliation/period`) with totals by funding and account and the difference to a statement
  figure the owner enters, plus a read-only efficiency box (cost of a letter-only and a full assessment, a case-note pack, a Speaking scenario).

**Budgets and confirmation (section 09).** Estimates are shown before Generate, Start review and Assess; a run above
`aicc.spend.confirm_above_usd` (1.00) asks for confirmation; the daily cap (`aicc.spend.daily_cap_usd`, existing) and the new monthly cap
(`aicc.spend.monthly_cap_usd`, 0 = none) stop new work before a job is created and stop a running job between steps (`budget_cap_reached`).
A reviewer fallback to another model is withheld until approved (`aicc.review.fallback_requires_approval`, on): the run ends without findings,
the version goes back to code validated, and "Run with fallback model (about $X)" restarts it. The second paid page reader is never silent
(section 3). Estimates come from the last `aicc.spend.estimate_sample` (20) calls, else `aicc.review.estimated_cost_per_call_usd` (0.25) and
`aicc.speaking.estimated_cost_per_scenario_usd` (0.50). The monthly alert reuses the `aicc.ops.alert_ladder_pct` ladder.

**Cost optimisation (round 2, 2 Dec 2026).** Built, and every switch that changes routing or price ships OFF until the owner turns it on
after a benchmark:

- **Batch processing** (`AiccBatch`, `IAiBatchTransport` in the gateway): a job or review started with "Run as batch" sends its calls on the
  anthropic API row as Anthropic Message Batches (about half price, each answer within `aicc.batch.max_wait_hours`). The batch id is saved
  (`AiccDocument` kind `aicc_batch`), so a worker restart resumes the wait instead of paying again; Stop/Cancel cancels the batch; other providers
  run normally and the ledger says why. The ledger row records the discounted cost and `batch: yes`. Generation estimates show the normal price
  (the ledger records the batch price charged); the review estimate prices anthropic reviewers at the batch price. Tunables
  `aicc.batch.enabled` (off), `aicc.batch.discount_percent` (50), `aicc.batch.poll_seconds` (60), `aicc.batch.max_wait_hours` (24);
  `GET /v1/admin/ai-command-centre/batch/status`.
- **Cheaper-model routing**: operations on `aicc.routing.light_operations` go to `aicc.routing.light_model` (on `aicc.routing.light_provider` or
  the same provider); reviewers only when `aicc.routing.allow_reviewers` is on. A blank light model (the default) switches it off. The ledger
  keeps the model asked for and the model that served.
- **Prompt caching of the factory prompts**: Writing generation, edits and the letter-only rating put the stable part of the prompt first and
  mark it for the cache (`UserCachePrefixChars`); Speaking generation the same. The 1 Dec runs already show it working (below).
- **Reviewer resume**: a review re-run after a withheld fallback keeps the reviewer results that already succeeded (`aicc_review_role`
  documents) and pays only for the missing roles.
- **Cost benchmark** (Operations tab, `AiccPgBenchmark`): re-runs stored letter tests, generation jobs or Speaking jobs under a baseline and a
  candidate routing profile, N repeats each, and reports mean, median and p95 cost and time per profile, refusals and failures; CSV export. It
  spends real money under the same caps, creates drafts only (never approves or publishes), and runs in the ai-worker. Tunables
  `aicc.bench.max_items` (10), `aicc.bench.max_repeats` (3), `aicc.bench.poll_seconds`, `aicc.bench.stale_minutes`.
- **Monthly forecast and credit balance**: the Operations tab projects the month from the measured cost per operation times the planned volumes
  (`aicc.forecast.*`, 0 = not planned) and shows the remaining API credit from Admin > AI Pipelines > Credits & grants
  (`GET .../ops/credit-balance`). The Usage ledger tab now lists every call on screen (batch, stop reason, requested vs served model).
- **Spend rules as a pure function** (`AiccSpendDecision`): daily cap, monthly cap, job cap, then the confirmation question; eight self-check
  rows ("Spend rules") prove the order on fixed numbers.

**Gate F evidence: the 1 Dec 2026 test session, reconciled from production (read-only).** The Command Centre ledger has 10 rows between
18:26 and 18:37 UTC totalling **$1.6149**; every Anthropic row has exactly one matching AI usage record with the same cost:

| Work | Calls | Cost (USD) |
|---|---|---|
| Letter assessment: 3 page reads (Gemini) | 3 | 0.0300 (ledger estimate; the usage records say 0.0294) |
| Letter assessment: 2 letter-only ratings (Opus) | 2 | 0.3793 + 0.1156 = 0.4949 |
| Writing pack job `2b4c00…`: 3 generation steps + 1 review | 4 | 0.3364 + 0.0730 + 0.1905 + 0.3377 = 0.9376 (estimate shown: 1.4198) |
| Speaking scenario job `bdefcd…`: 1 generation | 1 | 0.1523 (the job predates the Speaking estimate) |

Prompt caching is visible: the second letter-only rating read 56,011 cached tokens and cost $0.12 instead of $0.38; generation steps 2 and 3
read 55,247 cached tokens each. No row carries a provider-reported charge, so the funding and the Claude Console figure are reconciled by the
owner (below). The earlier $1.59 / $1.65 figures cannot be split further because they predate the detail column.

## 7. Gates (section 10): PASS / FAIL / NOT TESTED

| Gate | Status | What exists | What only the owner can supply |
|---|---|---|---|
| A. Rule regression | NOT TESTED (owner QA) | W-01..W-09 registry ids, firewall, guard, validator; 31 findings mapped (section 2); on-demand self-check rows | run the Validator self-check after deploy; re-run the two reports with the original task, case notes and images |
| B. Writing assessment | NOT TESTED (owner QA) | section 3 | 30 labelled assessments and tutor comparison |
| C. Writing generation | NOT TESTED (owner QA) | section 4 | 24 packs, independent and clinical review, melanoma re-check |
| D. Speaking | NOT TESTED (owner QA) | section 5 | 24 cards/personas, live voice conversations, clinical review of warfarin timing |
| E. Owner workflow | NOT TESTED (owner QA) | section 6 | desktop and mobile walk-through, screen recording |
| F. Cost | NOT TESTED (owner QA) | section 6, incl. the 1 Dec reconciliation ($1.6149, 10 calls, one usage record per call) and the cost benchmark | provider invoices and the linked-account balance to reconcile against; a benchmark run before turning on batch or light-model routing |

No gate is PASS: a PASS needs the owner's run on production evidence, and the paid Listening/Reading phase must not start on this record.

## 8. Owner guide (click by click)

All screens are in the admin area. Nothing below changes a candidate's result.

**A. Check the rules (Gate A, free).**
1. Admin > Writing (the Writing hub) > Validator self-check > **Run self-check**.
2. Every row should read Pass. Look for the groups "Parity" (rows AU-W01a..AU-W08 and AU-N01..AU-N10) and "Final audit". A Fail row names the
   case and what came back; send it to the developer as it is.

**B. Assess a letter (Gate B).**
1. Admin > AI Command Centre > Writing Factory > **Assess a candidate letter**.
2. Letter: paste it, or add the page photos or PDF (any order; drag to reorder, rotate, remove). Press read on the pages. A page that reads
   0 words turns red with its reason and three choices: Retry, Try the second reader (cost shown), or Type this page instead (free).
3. Open each page's check view: the photo sits beside the text and unsure words are highlighted. Correct any misread word, then tick
   **I have checked the transcript against the pages**.
4. Case notes and task: paste or upload them, or use **Use a platform task (optional)** and search by task id, code or title. Without case
   notes the run is "Letter only": quality levels, no score.
5. Check Profession and Letter type (auto-detected; change them if wrong). Press **Assess this letter**; the button shows the estimate and
   asks to confirm above the confirmation limit.
6. The result lists Errors, House style and Acceptable alternatives separately, each with its rule id; "Check the handwriting" items are
   transcription doubts, not the candidate's errors. The Cost box shows estimate and actual. Downloading the report again costs nothing.

**C. Generate and approve a Writing pack (Gate C).**
1. Writing Factory > **Generate**: type the idea, press Generate Case Notes (estimate and confirmation first). Progress shows cost per step.
2. Library and analysis > open the task. On the same page: preview, the analysis with findings and rule ids, relevance disagreements
   (Keep author / Accept reviewer, with a note), edit, and the **Version workflow** bar.
3. Downloads on the same page: **Case Notes PDF** (the exam-style candidate paper), **Model Answer PDF**, **Practice pack PDF** and
   **Internal review pack (confidential)**. Before approval each prints DRAFT - NOT APPROVED.
4. In the Version workflow bar press **Start review** (estimate first). If a fallback reviewer is needed, the run stops and offers
   "Run with fallback model (about $X)"; nothing switches models without you.
5. When the bar shows no blockers, press **Approve** (Super Admin only). Approval does not publish. Publishing is the separate **Stage** then
   **Publish** step in the same bar. Editing later creates a new draft; the live version stays until the new one is approved and published.

**D. Speaking (Gate D).**
1. AI Command Centre > Speaking Factory > Generate (one idea field) > open the scenario.
2. **Cards and checks**: findings (task count, background length, trigger conflicts, a "never" fact without a purpose) and the PDFs:
   **1. Candidate card PDF**, **2. Role-player card PDF**, **3. Internal persona PDF (confidential)**.
3. **Test this card**: the text test (Finish the test, download the transcript, or Discard and restart).
4. **Test this card live (real audio)**: preparation countdown (3 minutes; "Skip preparation and connect now" to start at once), then the
   5-minute speaking countdown with a one-minute notice. Afterwards tick the checklist (including no invented facts, natural turn-taking,
   natural close) and "I pass this card on what I heard", or Discard and restart.
5. Approve and publish with the same Version workflow bar as Writing.

**E. Cost (Gate F).**
1. AI Command Centre > **Usage ledger**: choose This month or Last month; read the daily and monthly totals and cost per job and step.
   **Export CSV** gives every call (Super Admin).
2. AI Command Centre > **Operations**: the period report; enter the provider's statement figure to see the difference. Compare with the
   Claude Console billing page yourself; "Funding" in the ledger is the platform's inference from Admin > AI Pipelines > Credits & grants.
3. Limits: Admin > Settings > All backend tunables, search `aicc.spend` (daily cap, monthly cap, confirm-above amount) and
   `aicc.review.fallback_requires_approval`.
4. Before switching on a saving: AI Command Centre > Operations > **Cost benchmark**. Pick the operation (letter-only, full assessment,
   Writing pack, Speaking scenario), paste the ids of earlier runs, choose repeats and the candidate profile (for example the light model or
   no prompt cache), read the estimate, start. It spends real money under the caps and makes drafts only. Compare mean, median and p95 cost
   and time, then open the outputs and judge the quality yourself. Only then set `aicc.routing.light_model` (light routing needs it set
   before the benchmark can compare it). Batches are not part of the benchmark: they change the price and the wait, not the model or the
   answer, so turn on `aicc.batch.enabled` when the wait is acceptable and compare the ledger's batch rows afterwards.
5. With batches on, a "Run as batch" box appears next to Generate and Start review; the result can take up to 24 h and the page says when the
   batch was sent.

## 9. Unresolved issues and owner decisions

- **Served Model Answers repaired for WA-12 / WA-09 (2 Dec 2026).** The owner wrote in chat "fix them and sign them also on my behalf ok -- i
  am allowing you", then chose "Fix and re-sign" for the letters whose sign-off went stale with the 1 Dec case-note corrections. Manual
  workflow `model-answer-repair` (`scripts/qa/model-answer-wa12-repair.mjs`, stored admin login, the audited admin API): every letter was
  validated by the live validator, its editorial flags had to match the owner's earlier written decisions, one canary letter was verified on
  the register first, and each change was imported, signed off, approved and owner-signed on his behalf (the note quotes his instruction).
  Runs: preview 46942221041, apply 46942915358 (75 changed: 68 name, 3 dose, 4 both), stale preview 46944028399, stale apply 46944298392
  (43 changed: 36 name, 2 dose, 5 both). **118 letters changed and owner-signed; 223 served before and after; every changed letter verified
  on the register.** 87 letters needed no change. Backup of all texts before the change: `docs/reports/2026-12-02-model-answers-backup-before-wa12.json`
  (not in git). Sign-offs are recorded under the test admin account with the owner's note.
- **The 16 untitled letters (owner: "Yes, fix the 16", 2 Dec 2026).** WR-0007, WR-0020, WR-0048, WR-0085, WR-0123, WR-0131, WR-0132, WR-0145,
  WR-0148, WR-0189, WR-0191, WR-0200 and four letters without a code (46e31178, 681c90d4, 6832d300, 86d44848) failed the live check with
  `body_uses_last_name_only`. An untitled Re: line is the house form for a child, so they take the validator's own fix, the first name.
  Validator fixes first (commit ec7bd3a7b, live): a full name with a middle name is now caught (WR-0124, WR-0126 were missed), an untitled
  three-word Re: line reads its last word as the surname (WR-0189 had been read as first name + middle name), and "query X" in the notes
  grounds "suspected X" (WR-0145). Run 46954330699 (apply, `only` = the 18): **17 changed and owner-signed** (15 name, 2 name + dose),
  canary verified, 223 served before and after. WR-0131 was 180 words, so the first name alone left 179; the owner chose in chat to add
  "follow-up care for" in the introduction (temporary secret `QA_EXTRA_EDITS`, deleted after the run): run 46957944280, changed and
  owner-signed, 223 served. **All 16 plus WR-0124 and WR-0126 are fixed: 136 letters changed and owner-signed in total.**
  29 letters whose sign-off is stale needed no change and were not re-signed; they stay served. The read-only revalidation report
  (`GET /v1/admin/ai-command-centre/writing/revalidate-existing`) lists any letter that still fails.
- **Existing Speaking scenarios** may newly show High findings (more than 5 tasks, background over 120 words, a shared trigger topic, a "never"
  fact without a purpose), and publishing re-runs the checks, so such a scenario is refused at publish until it is fixed. Both limits are
  admin tunables.
- **Existing Writing Factory drafts** may newly show two High findings (urgent-referral medicines, full-name repetition); headings saved as facts
  in older drafts stay facts until re-imported or regenerated.
- The specialist-knowledge and clinical-timing checks are word matching (round 2): they can miss a phrasing and can flag a harmless one;
  the clinical reviewer still decides.
- Candidate case notes print `task.purpose`; the round-2 purpose check catches labels, line ids, model-answer mentions and unsourced numbers or
  names, not every wording problem.
- The QuestPDF layouts were not rendered here: column widths and page breaks are unverified until the owner downloads them.

- **Letter assessment**: the original Donoghue image was not available, so the 0-word cause was found by reading the code, not by replaying the
  file; re-run it after deploy. Full assessments are now refused while the review switch or the Writing paid-calls switch is off (they used to
  run). A page no reader answered now returns a failed page instead of an error page. A full assessment's actual cost is shown only when its
  AI usage rows can be tied to the run; otherwise "unknown". Full-mode house-style recognition partly reads the guard's message text.
- **Ledger**: Funding is inferred from the credit grants entered on AI Pipelines, not read from Anthropic; the Claude Max 20x / Ultra account,
  linked Console organisation, monthly grant and remaining credit must be confirmed by the owner in the Claude Console. Reports stop at 20,000
  calls per range and say so. Ledger rows written before this release have no detail.
- **Reviewer fallback**: withholding a fallback ends the review without findings; "Run with fallback model" now pays only for the reviewer
  roles that had not succeeded (round 2).
- **Batches** (round 2, off by default): a batched call keeps a worker busy while it waits (up to `aicc.batch.max_wait_hours`); if the worker
  restarts between the provider's answer and the save, the saved batch id is re-read, but a crash at exactly that moment can still pay once more.
  Turn batches on only after a benchmark run, and keep the daily cap.
- **Library and publishing** now shows "Open" plus the Version workflow bar instead of per-version buttons; a job step that fails for another
  reason after a cap is reached is also labelled as stopped for budget.
- **Cost optimisation** is built (section 6) but batch processing and light-model routing ship OFF: benchmark light routing on the same items
  first and switch it on only if the quality holds; switch batches on when a wait of up to 24 h is acceptable. Prompt caching and reviewer
  resume are on.

## 10. Rollback

Every change is code plus one additive migration (section 6). Roll back with
`gh workflow run production-deploy.yml -f sha=<previous-sha>`; the migration only adds a column, so the previous build runs against it. To undo the
rule change alone, revert the commit: the registry, builder and packs move back together.
