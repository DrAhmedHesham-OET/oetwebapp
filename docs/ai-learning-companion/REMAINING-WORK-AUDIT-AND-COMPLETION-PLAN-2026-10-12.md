# Sami remaining work audit and completion plan

Prepared for the owner on 12 October 2026. This plan covers every outstanding feature in the supplied handoff, reconciles later code and owner decisions, and defines what must be delivered before the current OET programme can be called complete.

## 1. Evidence and completion boundary

The inspected checkout advanced from `6f6c0ae41` to `d103f791c95d6f3696ecdfe983d64ff2d22ad9dd` during the audit. The intervening companion commits added the F-123 tutor-brief endpoint and its user-ID extension. Other sessions also updated `VERIFICATION.md`; their work was left untouched. This audit does not adopt the unrelated goal in `SESSION_STATE.md`.

Git confirms `2c67f80ed` is an ancestor of `f02c772ff`. The latter changes the handoff and three traceability documents only. GitHub comparison also confirms that `f02c772ff` is an ancestor of the observed production releases; its documentation does not require an application deployment.

| Evidence | Observed result |
| --- | --- |
| First production observation, 12 October | API live, API ready and web health all HTTP 200; release `1e1921872959f263b0be77642b2816db60409f10`, blue slot |
| First release build / deployment | Build images [38238483560](https://github.com/jerryboganda/oetwebapp/actions/runs/38238483560) and Deploy production [38239024871](https://github.com/jerryboganda/oetwebapp/actions/runs/38239024871), both successful |
| Later production observation, 12:05:53 UTC / 17:05:53 Pakistan time | API live HTTP 200; release `bd69b951ae428a099028d082598867bef648eefe`, green slot |
| Later release build / deployment | Build images [38245012909](https://github.com/jerryboganda/oetwebapp/actions/runs/38245012909) and Deploy production [38245614034](https://github.com/jerryboganda/oetwebapp/actions/runs/38245614034), both successful |
| Final health observation during this audit | API live, API ready and web health all HTTP 200; release `50402d6a97d4054d87a17a2a4bd1fc9f879f600f`, blue slot; Build images [38246487859](https://github.com/jerryboganda/oetwebapp/actions/runs/38246487859) successful. This is header/health evidence, not a new physical serving-image audit or functional acceptance. |
| Registry, unchanged during inspection | 184 rows: 97 EXISTS, 54 PARTIAL, 22 MISSING, 11 DEFERRED_BY_SOURCE |
| Historical beta partition | 156 rows: 97 EXISTS, 54 PARTIAL, 5 MISSING; the other 17 MISSING rows are F-168–F-184 |
| Stored UAT files | 342 records in 19 JSON files; several named SHAs plus 222 rows labelled only `production (see VERIFICATION.md for current SHA)` |
| Consolidated UAT register | Combines newest records across runs; does not assign reviewer acceptance status. It is not proof of 80 accepted scenarios on one final build. |

The counts above describe the register, not verified functional completion. Several pending rows already have code; several describe requirements superseded by later owner policy. This audit checks source and integration boundaries. It does not claim authenticated production actions, physical-device behaviour, live configuration, or owner acceptance passed.

Static coverage inspection of this document found 59 distinct beta audit rows matching all 59 expected IDs, and every ID among the 87 non-EXISTS register rows appears in the plan. The document defines 13 work packages. This checks plan coverage, not product behaviour.

**Completion target:** the current, owner-approved OET learner experience, its supporting operations, and the final handover. Keep the 17 expansion features in a separate delivery track. Preserve the 11 recorded exclusions. Neither exclusion nor dormant code is an implementation success; record its approved disposition explicitly.

**100% completion requires all three conditions:** every active accepted requirement has its actual behaviour implemented; the delivered release has build, deployment and serving evidence; and required owner acceptance and external decisions are closed. A green build, a changed register, or a health response alone does not satisfy this definition.

> 🧠 **From Hindsight memory (Conventions and patterns)** — Earlier work emphasised shared services, scoped changes, and auditable release evidence. Those conventions guided the inspection; current `AGENTS.md` and current source govern this plan, including the later prohibition on automated QA and restored test code.

### Rules that govern every work package

- Work directly in the primary checkout with the selected Codex model. Do not delegate unless the owner requests it; do not disturb concurrent work or the frozen learner/auth redesign.
- Reuse authentication, package entitlements, assessment credits, payment fulfilment, notifications, learning history, provider coordination and storage. Create no parallel identity, wallet, catalogue or AI sidecar.
- Sami access follows the final package policy plus plan/user overrides. No Sami tier ladder, message cap, token quota, standalone subscription or chatbot credit paywall. Assessment credits remain separate.
- Candidates do not choose models. Audience defaults and explicitly configured fallbacks are admin-owned; candidate Claude routes remain disallowed. Staff Claude use must follow the latest recorded staff-only subscription decision, not the older blanket assistant restriction.
- Workshops, correction sessions, video/audio teaching bodies and transcripts remain excluded by `CompanionContentBoundary`. Entitlement never overrides that exclusion. Tutor Book remains an external product; expose permitted metadata/navigation only.
- Sami may coach a sentence or short paragraph. Full-letter grading/correction belongs to Writing; live Speaking role-play and mocks belong to Speaking. Do not reopen either product boundary to satisfy obsolete UAT wording.
- Compile through GitHub Actions and ship each coherent implementation slice through the existing ship wrapper. Preserve its leases, locks, supersession handling, serving proof and rollback path. Do not run local builds, tests, lint, typecheck, document generation or benchmarks.
- Follow the current no-automated-QA policy: do not add test projects, test files or QA workflows. Behavioural acceptance is owner manual QA. Existing authorised static guards remain mandatory. Do not run the old scripted UAT harness as an automated QA substitute.

## 2. Verified findings that change the old handoff

1. **F-120 is still partial, but several triggers already work.** `GamificationService` now queries forum posts, referrals and completed pronunciation attempts, with callers in Community, Social and Pronunciation. The evaluator supports eight criterion types. Ten seeded badges remain unevaluable: `ach-020`–`ach-024`, `ach-033`, `ach-035`, `ach-036`, `ach-054`, `ach-055`. Add only the remaining criteria and event integrations.
2. **Some evaluated achievements use the wrong evidence.** `ReferralsConverted` counts every referral row, while `/referrals/apply` creates a `pending` registration and immediately evaluates awards. A pending registration can therefore satisfy a conversion badge. `AttemptCount` also counts all attempt rows without a completion predicate. Fix qualification before expanding awards.
3. **Knowledge rollback has a source-level failure case.** Publish overwrites `ReleaseId` on all currently approved chunks. Rollback then reconstructs the previous release by querying chunks with its old ID. Publish A, publish B with the same chunks, and rollback B: A's membership has been overwritten, so shared sources can be treated as newly introduced and returned to PendingApproval. Retrieval also does not pin candidate sources to published release membership. These are static code findings; this sequence was not executed against production.
4. **F-108 already has an artefact; F-123 now has an API.** `CompanionHandoffService` stores the learner issue, scores, recurring errors and thread, and the tool returns the summary. The new staff-authorised brief endpoint checks the assigned expert. Neither finding proves the complete tutor UI, score trend, adherence, open-question or recommended-focus workflow.
5. **F-060/061/063 no longer need three new backend operations.** `/hints`, `/guided` and `/compare` exist and call distinct service methods. Remaining work is their intended client integration, bounded companion navigation/context and acceptance, with the full-letter boundary preserved.
6. **Several register gaps are historical descriptions.** Confirm-gated official scores, recall-tool registration, image forwarding, memory reset, knowledge releases, and basic quality dashboards already exist. Re-audit their residual behaviour instead of rebuilding them.
7. **The decision documents disagree.** `DECISION_LOG.md` ends at D-007; D-008 is recorded in `SAMI-RUN-STATE.md`. `PROGRAM-STATUS.md` still proposes protected-corpus ingestion and retired commercial tiers. The 11–12 October access/model decisions in `SAMI-CANDIDATE-RETEST-FIXES.md` supersede those older recommendations.

### Source anchors for the two new correctness findings

- `backend/src/OetLearner.Api/Services/GamificationService.cs`: prerequisite query in `CheckAndAwardAchievementsAsync`, including `AttemptCount` and `ReferralsConverted`; evaluator allow-list and switch near lines 558–614.
- `backend/src/OetLearner.Api/Services/SeedData.Catalogs.cs`: achievement definitions near lines 157–198. `Endpoints/SocialEndpoints.cs:79` creates a pending referral; line 92 evaluates it.
- `backend/src/OetLearner.Api/Services/Companion/CompanionKnowledgeGovernance.cs:171` rewrites chunk membership; rollback derives both memberships near lines 218–229. `CompanionRetriever.cs:305` selects globally approved/effective/non-superseded sources rather than an immutable published snapshot.

## 3. Disposition of every outstanding beta row

`Present` means code was found, not accepted production behaviour. `Partial` names the remaining engineering. `Policy` means the old requirement conflicts with current owner scope and must receive a documented disposition before changing the denominator. `Gate` identifies decisions or live/human evidence that this audit cannot manufacture. Work-package IDs are defined in section 4.

| Feature | Audit disposition and exact remaining work | Package |
| --- | --- | --- |
| F-001 Anonymous demo | Policy: current package-only Sami policy supplies no anonymous exception. Do not introduce the old three-message cap. Confirm whether a separately bounded public demonstration is still required; otherwise record the superseding access decision. | P01 / G01 |
| F-004 Exam/version | Partial: exam-family/type/mode/date exist; effective-dated exam-version resolution does not. Add version resolution shared with approved official facts and future exam packs. | P04 |
| F-007 Previous scores | Present: record/confirm tools accept learner-reported scores and official-result classification. Connect discoverable onboarding/import presentation and demonstrate persistence/trend; do not build a second score store. | P03 |
| F-008 Screenshot import | Partial: attachment input and confirm-gated extraction proposal exist; finish editable prefill/confirmation UI and durable proposal recovery. Real screenshot acceptance remains open. | P03 / P10 |
| F-010 Code-switch preference | Partial: locale and English-only exist, but explicit saved English/Arabic/mixed preference and temporary session override are not represented together. Extend current preference contracts. | P03 |
| F-014 Session transcripts | Policy: recorded teaching/transcript sources are deliberately refused by governance and retrieval. Record metadata/navigation scope instead of ingesting them. | P01 |
| F-018 Reading/Listening materials | Partial: document indexer reads MaterialFiles, not the ContentPaper/asset publication pipeline. Index only eligible approved, candidate-visible and permitted paper assets with provenance and entitlement. | P05 |
| F-019 Tutor Book | Policy: governance explicitly identifies an external, manually delivered product. Navigation/access awareness is the valid scope; do not ingest its protected body. | P01 |
| F-021 Recalls/practice banks | Present: `search_recall_set` is allow-listed, granted and registered; recall content has an indexer. Remaining gate is real entitled discovery/citation acceptance. | P01 / P13 |
| F-027 Content versioning | Partial: release entity, checksum, rollback pointer and evaluation-reference column exist. Bind real evaluation evidence and immutable source/chunk membership; repair rollback. | P02 |
| F-028 Teacher override | Partial: source approval/effectivity exist, but retire has no per-source reason and no complete effective-dated override audit. Extend governance rather than creating another rule service. | P02 |
| F-030 Initial diagnostic | Partial: placement/pathway and next-action substrates exist; companion-led intake, recorded evidence and plan handoff remain. Use approved diagnostic tasks, not invented weaknesses. | P04 |
| F-042 Learning memory | Partial: scoped structured memory, provenance, confirmation, export and delete exist. Confidence/support state, correction history and discoverable scoped editing remain. | P03 |
| F-044 Error DNA | Partial: taxonomy, occurrence count, review state and scheduling exist; Writing is the only assessment feeder. Add eligible Reading/Listening/Speaking evidence, occurrence-level provenance and supported impact. | P04 |
| F-051 Examiner mode | Partial: preference enum/UI offers Direct, Socratic and Coaching only. Add criteria-focused examiner teaching, without numerical grading or a live exam role substitute. | P06 |
| F-053 Dr Hesham mode | Partial: approved methodology is indexed and authority-separated. Add selectable methodology emphasis, tied to approved sources; never imitate unavailable protected workshops. | P06 |
| F-060 Writing guided | Present backend: dedicated operation exists. Finish client/companion entry and bounded guided behaviour; keep full-letter assessment in Writing. | P06 |
| F-061 Writing hints | Present backend: hints already exist. Demonstrate hints preserve learner authorship and do not silently rewrite; integrate with the same current Writing surface. | P06 |
| F-063 Writing compare | Present backend: dedicated comparison exists. Finish comparison entry/output and bounded selection context; do not present full-letter correction as free Sami chat. | P06 |
| F-066 Difficult patient | Policy: Sami live patient role-play is now expressly forbidden. Route eligible users to the dedicated Speaking service; any selectable difficulty matrix belongs there and needs approved scope. | P06 / G02 |
| F-068 Reading A/B/C coach | Partial: explanation and fingerprint primitives exist. Add part-specific context/coaching and evidenced distractor susceptibility after submission; preserve server exam-mode refusal. | P06 / P04 |
| F-069 Listening A/B/C coach | Partial: explanations/taxonomy exist; there is no Listening Error-DNA feeder. Feed observed spelling/prediction errors; attribute accent difficulty only where supported by audio evidence. | P04 / P06 |
| F-070 Confidence versus accuracy | Partial: optional Reading confidence field and fingerprint analysis exist; no learner answer control sends it. The practice/timed-exam placement decision remains open. | P04 / G03 |
| F-075 Test-day rehearsal | Partial: existing checklist is component state; exam-eve planner already includes logistics. Persist learner checklist progress and expose a grounded companion rehearsal path. | P04 |
| F-076 Final 24 hours | Gate: overlaps the existing exam-eve template. Resolve whether it is an entry point to that behaviour or a distinct owner-defined capability; do not invent another planner. | P04 / G04 |
| F-080 Mastery map | Partial: Error DNA has mastery score and next review; skill profiles exist. Add named evidence-based states, subskill presentation and review/decay policy. | P04 |
| F-082 Timing analytics | Partial: fingerprint exposes Reading pace; attempts already contain timings. Build consolidated comparable subtest timing, marking unavailable evidence explicitly. | P04 |
| F-088 Audio analysis | Partial / boundary: Sami receives ASR text and correctly disclaims pronunciation inference. Route acoustic analysis to the existing pronunciation/Speaking services; do not infer it from transcript text. | P10 / G02 |
| F-089 Handwriting | Gap: image transport exists, but no explicit transcription-before-correction contract or handwriting evaluation. Implement that instruction/output behaviour and preserve uncertainty. | P10 |
| F-090 Score report extraction | Present input path: full companion page forwards attachments and retry persistence was repaired. Finish same-report correction/confirmation and real-input acceptance. | P03 / P10 |
| F-095 Writing selection | Gap: surface envelope carries IDs, not a bounded selected passage/range. Add explicit selection context and server ownership/draft validation. | P06 |
| F-096 Speaking context | Gap: generic route/resource hints are not the authoritative session state. Resolve permitted session/attempt context server-side; block active-exam coaching and live-role-play substitution. | P06 |
| F-105 Set reminder | Gap: reminder infrastructure exists, but current companion grants contain no reminder action. Add a confirmed tool using existing notification scheduling/preferences. | P07 |
| F-107 Support request | Partial: support-routed handoff exists; it is not an integrated CustomerSupportCase lifecycle. Create/link a contextual support case once and expose tracking to the learner. | P07 |
| F-108 Tutor handoff | Partial, not missing: stored summary/tool exist. Add historical score trend, adherence, open questions and recommended focus; complete assigned-staff queue and learner consent/preview. | P07 |
| F-109 Report wrong answer | Gap: no companion answer-report tool or learner feedback capture was found at the inspected tool/message boundary. Add an authorised, contextual report and triage link. | P07 / P11 |
| F-111 Contextual upgrade | Partial: upgrade tool resolves generic AI packages and retains obsolete tier wording. Resolve the eligible course/package for the blocked need from live catalogue/access truth. | P08 |
| F-112 Resume after purchase | Gap: a tool returns thread_id and promises resumption; checkout success has no companion continuation. Add durable thread/action return context and wait for actual entitlement fulfilment. | P08 |
| F-116 Relevant content alert | Partial: campaigns support delivery; relevance to learner profession, package, plan and evidenced weaknesses remains. Add eligibility/relevance/deduplication using current systems. | P09 |
| F-117 Calendar integration | Partial: existing OAuth/free-busy integration is tutor-side. Learner shift/leave calendar awareness and planning consent remain; use minimal busy intervals rather than unrelated event content. | P09 / G05 |
| F-118 Progress summaries | Partial: weekly report content/tool and delivery infrastructure exist. Add scheduled consented in-app/push progress delivery; keep admin-disabled email disabled. | P09 |
| F-120 Milestones | Partial: ten seeded badges remain unsupported, and qualification queries can count unfinished attempts/pending referrals. Complete the existing evaluator, event hooks and atomic award/reward semantics. | P02 |
| F-122 Positive-moment prompts | Partial: referral routes exist; no evidenced success/frustration gating. Offer prompts only after qualifying completed positive events and consent, with dismissal/cooldown. | P09 |
| F-123 Tutor pre-session brief | Present API newly added in this checkout: staff policy plus assigned-expert check. Missing client consumption and complete trend/adherence/focus data; do not assume deployed/accepted. | P07 |
| F-124 Tutor notes | Gap: the memory provenance vocabulary permits tutor_note, but no tutor-note feeder was found. Feed authorised post-session notes with provenance and scoped correction. | P07 |
| F-125 Aggregate learner questions | Partial: content-gap/quality dashboards exist; their own responses describe missing topic classification/clustering. Add privacy-preserving profession/subtest/topic aggregation. | P11 |
| F-126 Quality dashboard | Partial: basic dashboard exists and explicitly marks missing feedback, answer-confidence and persistent conflicts. Add measured signals and links to reports/evidence; do not fabricate confidence numbers. | P11 |
| F-130 Approval/version/rollback | Present operations, incomplete guarantee: publish/rollback endpoints exist independently of deployment, but immutable membership and safe rollback are defective. Repair the existing path. | P02 |
| F-131 Extraction proposals | Gap: separate draft/indexer systems exist, not a unified approved companion proposal queue. Add bounded proposal review linked to source provenance and governance. | P05 |
| F-132 Revenue versus cost | Partial: provider telemetry and Writing/Speaking cost reports exist. Unified contribution reporting including payment fees, refunds and support cost remains; unknown costs must stay labelled incomplete. | P12 |
| F-136 Plus | Policy: retired Sami tier, and token quotas are now globally forbidden. Record supersession; do not restore a sellable tier or cap. Preserve legitimate legacy customer rights if present. | P01 |
| F-137 Pro | Policy: same retired Sami tier model. Any remaining quota-policy description is historical, not an engineering backlog. | P01 |
| F-138 Ultimate | Policy: same retired model; do not promise dormant premium/voice entitlements. | P01 |
| F-144 Standalone subscription | Policy: current owner decision forbids a separate Sami subscription. Retain separate assessment products; formally dispose of this old Sami requirement. | P01 |
| F-147 Annual billing | Policy / live config: no Sami recurring subscription is authorised. If retained for a separate assessment product, verify its live plan/renewal configuration in that product's scope; do not invent annual SKUs. | P01 / G06 |
| F-150 Regional display | Gate: existing money/currency/gateway primitives exist; regional PPP discounts and country eligibility remain TV-023. Implement only an approved live pricebook, never guessed bands. | P12 / G06 |
| F-153 Unsupported claims | Partial: output leak/canary screening and honest-empty prompts exist, not evidence-support screening. Validate consequential official/access/payment claims against supplied evidence and server action results. | P11 |
| F-158 Export/delete | Present major fix: reset now deletes structured memory and Error DNA. Finish the documented reset boundary and scoped correction/derived-data inventory, then acceptance; do not delete assessment history casually. | P03 |
| F-160 Accessibility | Gate plus remediation: current controls include labels and reduced-motion infrastructure; no complete companion WCAG 2.2 AA acceptance exists. Manual keyboard, reader, zoom, RTL and native-shell acceptance remains. | P13 |

## 4. Implementation order and exit criteria

Use dependency-ordered slices, each independently reviewable and shipped. Before editing each slice, recheck current HEAD and the named implementation boundaries so concurrent changes do not get rebuilt. Associate every slice with its feature IDs and exact remaining acceptance requirement.

### P01 Reconcile the accepted scope and evidence register

Record D-008 and the later access, commercial, provider and content decisions in the canonical decision log with their original authority/date. Update the programme status and old handoff recommendations. Preserve all 184 feature IDs and distinguish implementation status from acceptance status and superseded scope. The history of a withdrawal stays visible.

For each active feature, track source evidence, delivering commit, build/deploy/serving evidence, manual acceptance status and blocker/decision. Reclassify only what the evidence supports. Existing code without acceptance is `implemented; acceptance pending`, not automatically complete. Use the existing traceability generator and structural validator only in an authorised Actions context; do not invent a local generation exception.

**Exit:** every one of the 184 rows has a current approved scope disposition; every outstanding beta row in section 3 has a work package or a named decision; no active requirement disappears through a denominator change.

### P02 Repair achievements and knowledge recovery first

For F-120, extend the existing evaluator for `first_grade`, `all_subtests_grade`, `consecutive_improvement`, `review_sessions`, `conversation_sessions`, `grammar_lessons_completed`, `leaderboard_rank` and `mock_exams`. Use released eligible assessment results and canonical OET grading; exclude failed/in-progress attempts, pending referrals and unsupported/provisional grade claims. Consecutive improvement uses comparable completed results for the same subtest, not mixed exams or subtests. Evaluate opt-in leaderboard rank from the existing ranked query.

Wire the remaining completion/grade/review/mock/leaderboard sources through `TryAwardSafeAsync` after their authoritative state transition. Award the badge and its XP once atomically; database uniqueness and retries must prevent duplicate rewards under concurrent/replayed events. Gamification failure must not lose the primary learner action. Preserve the already-working vocabulary/community/pronunciation hooks.

For F-027/028/130, make published source/chunk versions and release membership immutable. Store release-to-version membership without rewriting older releases; publication binds checksum, evaluation evidence, actor, reason and rollback target atomically. Retrieval uses the active published membership plus current effectivity, entitlement and content-protection filters. Rollback atomically restores the previous approved snapshot and its effective source selection, preserving audit history and never reviving a separately withdrawn/protected source. Editing published content creates a new version. Add per-source approval/retirement/override reasons.

**Exit:** all seeded active criteria have a real evidence source; pending registration and unfinished-attempt counterexamples do not unlock completion/conversion badges; repeated awards grant XP once. Publish A → publish B → rollback restores A's exact eligible corpus without suppressing shared sources or crossing entitlement/content boundaries. Evaluation references resolve to actual records.

### P03 Finish the learner profile, score import and memory controls

Extend existing memory/preferences APIs and UI. Keep score/image extraction as a preview, editable before confirmation; keep official results separate from mocks. Persist pending consequential proposals in the existing backend data model so reload/reconnect or a process change does not silently lose the confirmation task. Do not allow a second tool call in the proposal turn to count as learner confirmation.

Add explicit English/Arabic/mixed preferences and temporary thread overrides that do not overwrite the permanent choice. Add memory confidence/support state derived from its provenance, correction history and scoped edits. Define the reset/export inventory, including journeys, availability, preferences, handoff summaries and cached derived context; communicate which are retained and provide separate deletion where appropriate. Preserve original graded attempts and payment/audit obligations.

**Exit:** manual and screenshot scores produce the same confirmed baseline; correcting one fact preserves unrelated history; export/reset/selective-delete match their visible descriptions and cannot touch another learner; a new device observes the same confirmed state.

### P04 Complete evidence-driven planning and analytics

Add the effective-dated exam-version resolver and approved version data without guessing official effective dates. Resolve the learner's future exam date against the correct version. Extend existing diagnostic/plan services for companion-led intake and reuse approved assessment tasks.

Feed Reading, Listening and eligible Speaking assessment evidence into the existing Error-DNA store. Retain individual source occurrences and supported impact; replaying the same result must not double-count. Add named mastery states and subskills using existing review outcomes/scheduling. Present cross-subtest timings with comparable units and explicit missing data. Persist the test-day checklist and use approved official logistics.

F-070 remains gated on the owner placement decision. Recommended default is optional confidence collection in practice/review, never mandatory or time-consuming in a timed attempt; do not present this recommendation as an approved timed-exam change. F-076 reuses exam-eve machinery only after the owner confirms equivalence or defines the distinct behaviour.

**Exit:** observed errors and completed reviews drive priorities/mastery; missing confidence/audio evidence produces an unknown, not a fabricated assessment; date/version changes replan correctly; confidence and final-day requirements have a recorded decision and corresponding accepted behaviour.

### P05 Close approved corpus coverage and extraction operations

Extend the existing document/index writer to eligible ContentPaper → ContentPaperAsset → MediaAsset material. Respect CandidateVisible, publication/retirement, profession/package restrictions, source version, page provenance and the active-exam boundary. Preserve `IFileStorage`; do not index protected teaching sources, answer keys that an active attempt may not reveal, acceptance prompts or the external Tutor Book.

Unify extraction proposals with the existing drafts/approval pipeline: proposed text, source/version/page, proposed classification, approver, rejection reason and governance outcome. No proposal is learner-retrievable before approval. Record actual inventory and failures rather than claiming complete coverage from indexer existence.

**Exit:** the permitted Reading/Listening inventory has reconciled indexed/failed/excluded counts and correct citations; edits/retirement appear in the next approved release; forbidden bodies remain absent even for an entitled learner.

### P06 Complete bounded tutoring modes and page context

Extend the existing preference contract for criteria-focused examiner teaching and approved-methodology emphasis. Reuse the new Writing guided/hint/compare APIs and current UI. Add permitted companion entry/navigation; keep sentence/paragraph support bounded and send full-letter work to Writing.

Extend the surface envelope for selection context and authoritative Speaking context. The server verifies authenticated ownership, resource/draft version, bounds and attempt state; a client-supplied ID/range cannot widen access or disable exam mode. Add per-part Reading/Listening coaching with observed error/fingerprint evidence. Dedicated Speaking difficulty controls stay in Speaking if approved, never in Sami live role-play.

**Exit:** the requested mode changes behaviour without rewriting beyond its allowed scope; stale or unauthorised selections are refused; an active graded/exam attempt cannot obtain coaching; unavailable protected sources and live-role-play requests follow the current owner boundary.

### P07 Complete actual actions and the tutor/support lifecycle

Extend `CompanionHandoffService` and the new brief endpoint rather than duplicating them. Use a shared evidence projection for score trend, adherence, observed errors, open questions and recommended focus. Add assigned-staff queue/detail/claim/resolution and pre-session consumption in the existing tutor surfaces. A summary is shown to the learner before externally handing off; no unrelated chat or learner record is exposed. Link support handoffs to the existing support-case workflow.

Add confirmed reminder and report-answer tools. Every new tool is registered in the learner safe list, companion grant seeder and DI; server authorisation/entitlements and existing kill switches are mandatory. Persist action references so retries cannot create duplicate reminders/cases/reports. Feed authorised tutor post-session notes into learning memory with tutor/session provenance and a correction path.

**Exit:** an action creates a real durable record with a tracking link and visible result; the model cannot claim an unexecuted action succeeded; only the assigned tutor/admin sees the brief; feedback/retries/notes remain scoped and idempotent.

### P08 Make eligible upgrade and checkout return real

Replace generic AI-tier upgrade wording with live eligible course/package choices for the blocked need. Use the current catalogue and final Sami package policy, including user/plan overrides. Do not offer a separate Sami subscription or treat payment as immediate course approval when fulfilment is manual.

Store a server-owned continuation reference for authenticated user, thread and pending action, and carry only that reference through checkout. On return, poll the existing authoritative fulfilment/access state. Restore the same thread; show waiting, failure or cancellation honestly. Revalidate access and ask again before replaying a consequential/chargeable action. A URL flag or successful payment alone never grants access.

**Exit:** an eligible fulfilled purchase resumes the same chat with updated access; pending manual approval remains pending; cancelled, failed, duplicate or cross-user returns cannot execute or grant anything.

### P09 Add consented relevance and progress delivery

Reuse current campaign/scheduling/preference infrastructure for relevance-matched content alerts, weekly summaries and positive-moment prompts. Relevance uses profession, package access, plan and observed learner needs. Enforce consent, quiet hours, cooldown, deduplication and dismissals. Keep admin-disabled email off.

If learner calendar integration is retained, extend the existing OAuth service with learner consent and minimal free/busy intervals, timezone-aware shifts/leave, revocation and availability refresh. Never ingest unrelated calendar descriptions into learning memory. Confirm the supported provider/scope before shipping OAuth changes.

**Exit:** eligible learners receive the correct summary/alert once on enabled channels; inactive/revoked consent and disabled email receive nothing; frustration/failure does not produce referral/review solicitation; calendar changes alter availability without exposing private event content.

### P10 Finish multimodal behaviour within the current product boundaries

Reuse working upload/retry/document and ASR paths. Handwriting output must first transcribe what is legible, mark uncertain spans, then offer language correction separately; consequential extracted facts still require confirmation. Preserve upload privacy/minimisation and retention controls.

For acoustic requests, offer the existing pronunciation/Speaking path with an actual recording and permission; do not derive accent, stress, pace or pronunciation from an ASR transcript. Replace the obsolete Sami live-role-play UAT expectation with a truthful redirect plus separate dedicated-service acceptance where in scope.

**Exit:** genuine screenshots, handwriting, blurred input and voice recordings are processed or refused for a precise evidenced reason; uncertainty is explicit; reconnect/retry retains the correct attachment; no claim of audio analysis without acoustic input.

### P11 Complete quality signals and consequential-claim grounding

Extend the existing quality/content-gap dashboards. Persist per-turn profession/subtest/topic, source IDs/versions, supported/unsupported/unknown claim outcome, actual source conflict and authorised action result. Add learner thumbs/report feedback with a triage lifecycle. A source-authority mix is not itself proof that two claims contradict; correct that distinction before reporting conflict totals.

Validate consequential official, entitlement, payment and action assertions against retrieved evidence and server results. Invalid/nonexistent citations or unsupported claims must trigger qualified uncertainty, withheld claims or the existing report/handoff path; the existing leak detector remains responsible for canaries/secrets/verbatim leakage. Do not require factual citations for greetings or manufacture model confidence values. Minimise/redact stored question text and aggregate rather than expose learner PII.

**Exit:** a knowingly unsupported official/access/payment claim cannot be presented as verified; reports/conflicts are counted from real stored evidence and link to authorised review; empty samples are unknown, not zero-quality incidents.

### P12 Finish the commercial and operating handover

Extend existing billing/usage reporting to display revenue, payment fees, refunds/chargebacks, actual provider cost, subscriptions and support cost with explicit allocation/basis. Missing rates/costs make the result partial. Apply regional prices only from approved live configuration; do not invent discounts, taxes or legal advice.

Refresh the provider/cost/privacy/environment runbooks against the final audience defaults, fallback controls, no-quota rule and current deployment topology. Verify owner repository access, source inventory, role matrix, retention controls, secret custody/rotation ownership, backup evidence, incident/kill-switch ownership and support obligations. Any restore rehearsal uses an owner-approved isolated target and the authorised execution path, never destructive production restoration to obtain evidence.

**Exit:** reporting totals reconcile with existing ledgers and honestly disclose missing inputs; the owner has the actual access and operational artefacts required by specification section 15; external commercial/privacy decisions remain visibly gated until resolved.

### P13 Final acceptance on one delivered build

Reconcile the 80 scenario definitions with the latest approved scope: withdrawn tiers/workshop ingestion/Sami live-role-play become tests of the approved refusal/navigation behaviour, not silent deletions or fake capability passes. Record the authorised change against the original scenario. Preserve historical results separately.

After the implementation slices ship, record one final beta commit and its serving release ancestry. Owner manual acceptance covers the full current scenario set, including keyboard/screen reader/focus/zoom, Arabic/RTL/mixed text, Android/iOS or their approved equivalents, cross-device memory, reconnect/streaming/attachment retry, authorised actions, entitlement isolation, checkout return, export/reset, audio/handwriting uncertainty and product boundaries. Physical captures remain human-run; synthetic assets are preparation, not physical evidence. Do not ask for or invent QA results.

Every scenario has exact build, account/entitlement class, input asset, actual response, actual action outcome, reviewer status, defect and retest result where applicable. No status is inferred from absence of a runner error. Retest fixed scenarios on the final build; do not combine several release SHAs into one acceptance claim. Apply the current rollout, health, serving-image and rollback proof without adding QA workflows.

**Exit:** all active acceptance scenarios have acceptable recorded outcomes on that build; no critical unresolved defect, missing required behaviour, unexplained partial or open external gate remains; all section-15 handover items and support ownership are recorded. Only then report current OET scope as 100% complete.

## 5. Decisions and external acceptance gates

These gates are part of completion, not excuses to mark unfinished features done. Continue independent engineering while they remain open; do not claim they are resolved by this plan.

| Gate | Decision/evidence required | Safe implementation boundary |
| --- | --- | --- |
| G01 Anonymous scope | Does the package-only policy supersede F-001, or is a separate public demo still required? | No anonymous Sami grant or message cap without a recorded exception. |
| G02 Speaking/acoustic scope | Current Sami prohibition is authoritative; confirm any dedicated-service difficulty/acoustic acceptance included in this programme. | Navigation and real dedicated-service context; no Sami live role-play or transcript-derived pronunciation. |
| G03 Confidence placement | Owner chooses practice/review-only versus optional timed-exam control. | Prepare the existing field/client integration; leave timed-exam UX unchanged until selected. |
| G04 Final-day distinction | Owner confirms exam-eve equivalence or specifies additional final-24-hours behaviour. | Reuse the planner; do not invent distinct requirements. |
| G05 Learner calendar | Approved provider, OAuth scope and learner consent/availability rules. | Explicit learner-owned busy intervals, existing shift/leave controls remain usable. |
| G06 Commercial decisions | Approved regional eligibility/prices; retained assessment annual plans if any; refund/support cost allocation. | Use live configuration; no retired Sami products, guessed PPP bands or fictional financial totals. |
| G07 Human acceptance | Actual physical inputs, two-device continuity, accessibility and final manual UAT review. | Record not tested — owner QA until genuine acceptance exists; no scripted/synthetic replacement for physical proof. |
| G08 Operational/third-party handover | Owner admin access, backup/restore evidence, approved legal/privacy/provider terms, named escalation/support ownership. | Prepare and hand over existing controls/runbooks; no fabricated sign-off or destructive production proof. |

### The 11 recorded exclusions

F-015 Writing workshops; F-016 Speaking workshops; F-017 correction sessions; F-022 video timestamp indexing; F-057 micro-lessons; F-084 anonymous cohort benchmarking; F-099 exact video timestamp; F-106 workshop body in chat; F-121 adaptive gamification; F-135 free message cap; F-165 dedicated macOS app.

Preserve the reasons recorded in the current registry. Navigation/entitlement awareness for protected resources is still allowed. F-057/F-084/F-121 remain explicitly deferred; F-135 conflicts with the final access model; the approved web/PWA equivalent remains the desktop acceptance path where applicable. None is silently counted as a built feature.

### The 17 expansion requirements

The old D-006 places these in the wider programme, while the handover excludes them from controlled-beta blockers. Several rows also retain a later single-deployment/no-institution decision. This is a separate scope reconciliation before expansion execution; current OET completion cannot be represented as completion of these features.

| Expansion slice | Feature IDs | Required delivery / decision |
| --- | --- | --- |
| Exam-version foundation | F-172 | Extend P04's effective-dated version model to exam-family packs, rules, scoring adapters and approved release manifests. |
| Approved exam packs | F-168 IELTS, F-169 PTE, F-170 TOEFL, F-171 future packs | Approved licensed content, profession/skill mappings, official facts, dedicated scoring rules and pack-level acceptance; no placeholder pack marketed as supported. |
| Cross-exam transfer | F-173 | Evidence-backed skill mappings and user-visible transition planning; do not equate scores between exams without approved validation. |
| Institution/brand foundation | F-174 tenancy, F-175 white-label, F-176 institution upload, F-177 institution roles | Owner must explicitly reconcile the current single-deployment/no-institution boundary. If reinstated, implement tenant-scoped identity/authorisation/content/memory, branding and approved upload workflows before institutional access. |
| Institution operations | F-178 seat/usage budgets, F-179 analytics, F-183 custom retention, F-184 enterprise audit/support | After tenant foundation: approved seat/budget semantics, scoped analytics, retention policy and audit/support obligations. F-178 must not silently restore forbidden learner AI token quotas. |
| Identity/integration | F-180 SSO, F-181 API/webhooks, F-182 LMS | Named supported identity/LMS/provider contracts, scoped credentials, authenticated idempotent APIs/webhooks, revocation and integration acceptance. Provider choices are not supplied by this handoff. |

Expansion is not decision-complete from the available task materials: supported packs, licences, institutional scope, providers and enterprise obligations require product inputs. The OET beta plan is executable in the order above, with its identified gates; there is no honest unconditional promise that all 184 original requirements can be implemented under today's exclusions.

## 6. Other pending rows in the shared task ledger

The shared queue contains four blocked rows and one pending row, all outside the supplied companion feature backlog. Their evidence must be reconciled by their owning workstream; they are not adopted as a new goal here.

| Queue row | Current evidence / next disposition |
| --- | --- |
| PKG-07 website CTA | The ledger says Website PR #4 awaits merge; GitHub now reports [PR #4](https://github.com/jerryboganda/oetwebsite/pull/4) MERGED on 6 October. Merge blocker is stale. Website serving/deployment evidence still requires its own check before closing the row. |
| WAI-05 Medicine sweep | Still owner manual acceptance; no new result verified in this audit. |
| WAI-06 remaining professions | Pending after WAI-05; do not enlarge authorised content repair or claim QA passed. |
| WAI-09 phone sample clarity | The old queue demands an original/retype; PROGRESS records vector replacements and historical phone evidence as completed. Reconcile against the delivered artefacts and current owner acceptance, preserving any remaining device acceptance. |
| WAI-10 reviewer/release/charge acceptance | PROGRESS records historical live closure and run IDs; TASKS remains blocked. Verify that evidence and any later regressions in its owning workstream before changing status. |

## 7. Execution checklist and final reporting

1. Start P01; repair the two P02 correctness findings before expanding their dependants.
2. Complete P03/P04, then P05/P06, then P07/P08. Recheck the concurrently added F-123 endpoint before touching it.
3. Complete P09/P10/P11/P12 after their evidence and action dependencies; keep unresolved decisions explicit.
4. For every slice, stage explicit paths, commit, run the authorised ship wrapper, resolve compilation failures within the existing bounded repair policy, and record exact release ancestry/serving proof. Never force a live lock or clobber another visibility lease.
5. Update feature evidence and residual acceptance after each slice; regenerate traceability in the authorised compute environment. A docs-only slice legitimately needs no application deploy.
6. Close P13 and the applicable external gates. Report delivered features, accepted features, unresolved decisions and exclusions separately. Do not publish a single feature-count percentage as an effort or acceptance claim.

This audit created a planning document only. No application implementation, register disposition, production configuration or manual acceptance was changed or declared successful by creating it.
