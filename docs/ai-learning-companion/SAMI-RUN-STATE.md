# SAMI Beta-Gate Run State (this run)

Companion to `PROGRAM-STATUS.md`, scoped to the current push for the SAMI v1.1 FINAL beta gate.
`SESSION_STATE.md` is owned by whichever concurrent session is active on it — this file exists so
parallel SAMI work does not clobber another session's ledger.

Updated: 2026-10-14 · Branch `main` · HEAD `c0ee1fc10` (serving)

## UAT machine-pack re-run on the final build (2026-10-13/14)

Re-ran the four machine-executable UAT packs (54 records) against the serving build
`c0ee1fc1050d4ab23f153822124cb56cbd99ab59` — the descendant of the `97ee2032e` final-beta
candidate the plan requires acceptance on.

| Fact | Value |
| --- | --- |
| Runner | `.tools-state/sami-ops/run-pack.mjs` (**new** — see note below), Packs 1-4 |
| Target build | `c0ee1fc105…` (latest green `Deploy production`, 2026-10-13T05:16Z) |
| Records | 54 (`20 + 20 + 8 + 6`); 52 real responses, 2 correct-by-design free-account denials |
| Records file | `uat/results/uat-execution-2026-10-13T19-45-54-c0ee1fc10.json` |
| Outcome view | `uat/UAT-OUTCOME-2026-10-13-c0ee1fc10.md` |
| Verdicts | **None assigned** — §17.1 pass/fail stays with the reviewer |

**State repair required before the run:** the 12-Oct pricing round (`9029e8c2e`) had left the
staged UAT accounts with no active `Subscriptions` row, so `EffectiveEntitlementResolver`
fail-low'd them to free and the companion denied every turn. Repaired via the supported admin
route `POST /v1/admin/billing/subscriptions` (accounts A + C); verified `GET
/v1/companion/session` → `canChat:true`. `run-pack.mjs` did not exist under the name the plan
used — the working runner was `uat-run.mjs`; the new `run-pack.mjs` fixes its double-create-thread
bug, drives all four packs, and stamps the real serving SHA (the old runner hard-coded a
placeholder build string).

- Six owner-physical scenarios remain unexecuted (blurred photo, handwritten note, real voice,
  pronunciation feedback, live pause-and-coach role-play, second-device continuity) —
  `uat/OWNER-CAPTURE-SHEETS.md`.
- Full remaining-work handoff: `AGENT-HANDOFF-COMPLETE-REMAINING-2026-10-14.md`.

## Completion-plan implementation round (2026-10-12, P01 + P02 correctness repairs)

Executing `REMAINING-WORK-AUDIT-AND-COMPLETION-PLAN-2026-10-12.md`. All three slices below shipped
through `pnpm run ship` with their own release ancestry; nothing else in the plan was touched.

| Slice | Commit (live) | Evidence |
| --- | --- | --- |
| P01 decisions/status reconciliation | `15b91d145` | docs-only push (`SHIP-WATCH_NOTHING_TO_DEPLOY`, correct — no deploy needed) |
| P02a achievement qualification (F-120) | `ce276dc0b` | Build images 38250125945 + Deploy production 38250553050, live health 200, blue slot, serving image proof |
| P02b immutable release membership + safe rollback + retrieval pinning (F-027/F-130) | `10618ed1d` | Build images 38251210675 + Deploy production 38251777257, live health 200, blue slot, migration `20270123090000` applied (health `migrations: ok`) |
| P02c evaluator expansion + event wiring (F-120) | `52cbccf11` | Build images 38258228606 + Deploy production 38258852407, live health 200, blue slot. First push `3687b7261` failed compile (CS1503 nullable OccurredAt), fixed in `52cbccf11` — the standard bounded fix-loop |
| P02d per-source reasons + evaluation-reference binding (F-027/F-028/F-130) | `5a3b68555` (commit `91bf70db6` rebased) | Build images 38260000469 + Deploy production 38260685496, live health 200, green slot, migration `20270123110000` applied |
| P03 durable proposals + language modes + memory confidence + reset/export (F-008/F-010/F-042/F-090/F-158) | `c759a7351` (commits `7f63e8cd3` + drift fix `5fb750b61`) | Build images 38271065116 + Deploy production 38271555208, live health 200, green slot, migration `20270124090000` applied; Speaking Module CI 38271065296 green after the drift fix |
| P04a Error-DNA feeders + occurrence idempotency (F-044) | `9c294f13b` | Build images 38273598530 + Deploy production 38274178597, live health 200, green slot, migration `20270124100000` applied; Speaking Module CI 38273598351 green first-try |
| P04b official paper feeders + exam-version resolver (F-044/F-004) | `fface74fb` (commits `06a8f504f` + build fix) | Build images 38276882819 + Deploy production 38277487659, live health 200, blue slot, migration `20270124110000` applied. First push `06a8f504f` failed compile (nested listening record field is `Type` not `QuestionType`; ApiException namespace), fixed in `fface74fb` — the standard bounded fix-loop |
| P04 remainder diagnostic intake + mastery states + timings + checklist (F-030/F-080/F-082/F-075) | `4747d4ace` (commit `0d2c61009` + build fix) | Build images 38280007058 + Deploy production 38280604146, live health 200, green slot. Fix: `(now - due)` is a TimeSpan, no `.Value` |
| P05 paper indexer + proposals queue (F-018/F-131) | `57c197a91` (commit `afe7d4c72` + 2 build fixes) | Build images 38283216774 + Deploy production 38283910366, live health 200, blue slot. Two fix-loops: a DI registration inserted mid-statement (Python anchor hit the interface line), and the removed using carried `IEmbeddingService` |
| P05 reconciled paper-inventory report (F-018 exit) | `dc90c6674` | Build images 38299417640 + Deploy production 38299977516, live health 200. Green first-try |
| P06a tutoring modes + selection context (F-051/F-053/F-095) | `f5e5e309e` | Build images 38302209747 + Deploy production 38302870546, live health 200, green slot, migration `20270125090000` applied; Speaking Module CI 38302209732 green first-try |
| P06b authoritative Speaking context + per-part coaching (F-096/F-068/F-069) | `ed160ee89` (commit `bb212ec4a` + 2 build fixes) | Build images 38307014277 + Deploy production 38307429332, live health 200, blue slot. Fixes: SpeakingSession is RolePlayCard-based (Mode/State/ScenarioTitle — NOT the ConversationSession fields), and nested interpolators are not accepted (card label precomputed) |
| P07 evidence projection + reminder/report tools (F-105/F-108/F-109) | `061cbf1d9` | Build images 38315398457 + Deploy production 38315839945, live health 200, green slot. Green first-try |
| P07 remainder tutor notes + adherence/open questions (F-124/F-108) | `c751ea843` (commit `0a5f7b998` + 2 build fixes) | Build images + Deploy production 38321211518, live health 200, blue slot. Fixes: reference-nullable pattern matching (not .Value); range indexer out of the EF expression tree. Two sibling live-lock waits handled by poll-then-ship |
| P08 live-catalogue upgrade + checkout return (F-111/F-142/F-112) | `a7511045c` | Build images + Deploy production 38323703208, live health 200, blue slot, migration `20270126090000` applied. One verified-inactive lock recovered per the wrapper's own instruction (pid dead, lease free, no runs) |
| P09 consented progress notifications (F-116/F-118/F-122) | `b93bcb8dd` (commit `0a5f7b998`-successor + week-arithmetic fix) | Build images 38326241840 + Deploy production 38326611161, live health 200, blue slot, migration `20270127090000` applied |
| P10 multimodal boundaries (F-089 contract; F-088/F-158 verified) | `41df6492a` | Build images 38327852278 + Deploy production 38328264693, live health 200, green slot. Green first-try |
| P11 feedback triage + turn-quality + consequential claims (F-125/F-126/F-153) | `97ee2032e` (commit `812bff1bb` + table-name fix) | Build images 38330880156 + Deploy production 38331178365, live health 200, green slot, migration `20270128090000` applied; Speaking Module CI 38330880097 green after the table-name fix. One build fix: the table name follows the DbSet (CompanionMessageFeedbacks) |
| P12 handover runbook refresh (provider/cost/env/privacy) | `cc97dfb46` | docs-only push (`SHIP-WATCH_NOTHING_TO_DEPLOY`, correct) |
| P13 final-beta handover recorded | `HANDOVER-FINAL-BETA.md` on the `cc97dfb46` lineage; final candidate build `97ee2032e` | Build images 38330880156 + Deploy production 38331178365 verified live earlier the same day |
| Client wiring + depth follow-ups (coach panel, checkout-return client, 28-day adherence, F-125/F-126 view) | `fcb81890b` (commit `d0931ac1d` + typecheck fix) | Build images + Deploy production 38344354926, live health 200, blue slot. Typecheck fixes in-loop: prop on the real shell only; the practice page has no coached branch (dead mode gate removed) |
| F-125 clustering + F-126 dashboard panels + coach polish | `92ef5b091` | Build images + Deploy production 38346565122, live health 200, green slot. Green after one typecheck fix (leftover topicRows reference) |

**P06 is COMPLETE at backend level** (P06a modes + selection; P06b authoritative Speaking
context, per-part Reading coaching with distractor susceptibility, per-part Listening coaching
with accent declared unmeasured, server exam-mode refusal in the fingerprint tool). Register
after P06: 116 EXISTS / 35 PARTIAL / 22 MISSING / 11 DEFERRED = 184 (F-096, F-068, F-069 →
EXISTS). Remaining P06 item is the coach CLIENT wiring (frontend entry/navigation onto the
existing APIs — an ordinary feature on the current design, not the frozen redesign); F-066
stays the Speaking redirect (G02 owner-gated). **Next: P07** (actual actions and the
tutor/support lifecycle: shared evidence projection, staff queue, confirmed reminder and
report-answer tools, tutor notes provenance).

**P07 first slice is live.** CompanionEvidenceProjection is the ONE evidence source behind both the handoff summary and the tutor pre-session brief (score trend, evidenced errors, recommended focus from the learner's own record). companion_set_reminder creates a real in-app notification (new LearnerCompanionReminder catalog event, in-app only) with thread:turn as the action reference — same-turn retries dedupe via the platform's own DedupeKey. companion_report_answer files wrong-answer reports into the existing support-handoff workflow, idempotent per (learner, question, open). Register after this slice: 119 EXISTS / 33 PARTIAL / 21 MISSING / 11 DEFERRED = 184 (F-105, F-108, F-109 → EXISTS). Remaining P07: tutor notes into memory with tutor_note provenance; adherence and open-question tracking. **Next: P08** (eligible upgrade + checkout return).

**P07 remainder is live — P07 is COMPLETE at implementation level.** Tutor post-session notes (POST /v1/tutor/companion/sessions/{id}/notes, assigned expert or admin) save on the session AND feed the learner's companion memory as confirmed tutor_note entries with session provenance; supersede-on-rerecord is the correction path and the learner's scoped delete still works. The shared evidence projection now carries plan adherence (7-day due/completed, null when no plan) and open questions (unresolved handoffs), surfaced in both the brief and the handoff summary. Register after P07: 120 EXISTS / 32 PARTIAL / 21 MISSING / 11 DEFERRED = 184 (F-124 → EXISTS). Remaining P07 item is adherence HISTORY beyond 7 days (P09 weekly delivery touches it). **Next: P08** (eligible upgrade + checkout return).

**P08 is live.** companion_upgrade now resolves eligible choices LIVE from the billing catalogue (ACTIVE + VISIBLE plans CompanionPackagePolicy counts as companion-eligible; stored catalogue prices; no separate Sami subscription — stated in the payload) and stores a server-owned checkout-return continuation, handing the learner only the opaque ref. GET /v1/companion/checkout-return/{ref} resolves with the caller's ownership in the filter (foreign/cancelled/invented ref = 404, nothing executed), polls the authoritative session-gate decision, restores the same thread, keeps a pending manual approval pending, and marks returned idempotently. Register after P08: 122 EXISTS / 31 PARTIAL / 20 MISSING / 11 DEFERRED = 184 (F-111, F-112 → EXISTS; F-112 was MISSING). Client wiring of the return endpoint into checkout success remains. **Next: P09** (consented relevance and progress delivery).

**P09 is live.** Consent flag ProgressNotificationsEnabled (default off, migration 20270127090000); the reconciliation pass dispatches, for consented learners, the weekly progress summary (real due/completed counts, week-bucket dedup) and a relevance-matched practice alert (most-evidenced weakness sub-test → its practice surface, weekly dedup); positive-moment prompts fire ONLY from authoritative qualifying transitions (Error-DNA mastery via the learner's own review; official-result-met hook available on the same service) consent-gated and 30-day-bucket cooldown-deduped. Both events in-app only (email Off); quiet hours and channel toggles enforced at delivery by the existing pipeline. Register after P09: 125 EXISTS / 28 PARTIAL / 20 MISSING / 11 DEFERRED = 184 (F-116, F-118, F-122 → EXISTS). **Next: P10** (multimodal boundaries: handwriting transcription-before-correction, acoustic routing honesty, upload privacy/retention).

**P10 is live.** The handwriting transcription-first contract (F-089) is in the composer: transcribe into a quoted block with [?] uncertainty marks before offering any correction, facts still confirm-gated. F-088 acoustic honesty VERIFIED verbatim in the composer (supplied-input-is-real-input + no acoustic judgement from transcripts); retention controls VERIFIED (6-hourly ConversationAudioRetentionWorker sweep via IFileStorage, turn-scoped documents, entitlement-checked uploads). Register after P10: 126 EXISTS / 28 PARTIAL / 19 MISSING / 11 DEFERRED = 184 (F-089 → EXISTS; F-088/F-158 evidence strengthened). **Next: P11** (quality signals and consequential-claim grounding).

**P11 is live.** Learner feedback (POST /v1/companion/feedback: up/down/report on a message, PII-minimal ids only; own history at /feedback/mine) with an admin triage queue and status transitions at /v1/admin/companion/knowledge/feedback + /feedback/{id}/triage; turn-quality aggregation at /ops/turn-quality (per-tool action outcomes from AiToolInvocations, no learner identifiers, empty = unknown); and the composer's CONSEQUENTIAL CLAIMS rule (official/access/payment facts only from tool results or verified evidence; actions stated exactly as the tool returned them). Register after P11: 127 EXISTS / 27 PARTIAL / 19 MISSING / 11 DEFERRED = 184 (F-153 → EXISTS). **Next: P12** (commercial/operating handover) then P13 owner acceptance.

**P12 and the P13 handover are complete.** The four §15 runbooks carry dated 2026-10-13 refresh sections (access = package never quota; quotas deleted; candidate model invisibility; grading order with Gemini fallback; Z.AI subscription route; new P02–P11 surfaces; revenue-vs-cost status with gateway fees/refunds/support cost labelled missing; regional prices only from approved live config, owner-final 75/100; secret-custody and repo-access verification steps). `HANDOVER-FINAL-BETA.md` records the final beta candidate build `97ee2032e`, the UAT pack status (machine packs ran on earlier builds — rerun on the final build per the plan's own rule; six scenarios need owner physical capture), and the full owner-only list (G01–G08 + P13 sign-off). **Everything an agent can execute under this plan is now executed; everything left is owner-gated.**

**The client wiring and depth follow-ups are live.** The coached practice page mounts the three coach actions (hints / guided steps / compare-my-revisions against a first-use draft snapshot); the payment-return page resolves the stashed checkout-return ref after a completed payment and renders the resume card; the shared projection's adherence carries a 28-day history window; /ops/turn-quality is the combined quality view (per-tool outcomes, feedback by verdict, most-reported threads, low-confidence wrong answers, authority conflicts — separate labelled panels). Register after this slice: 130 EXISTS / 24 PARTIAL / 19 MISSING / 11 DEFERRED = 184 (F-060, F-061, F-063 → EXISTS). **Remaining: owner-gated only** (G01–G08, P13 sign-off, UAT rerun on the final build) plus ordinary-feature follow-ups named in the register gaps.

**F-125 and F-126 are closed.** GET /ops/topics clusters learner signals by profession (feedback verdicts joined to active profession) and by subtest x category from Error-DNA evidence (lowest-mastery first); the /admin/companion/quality dashboard renders the combined F-126 panels (per-tool action outcomes, verdict KPI tiles, low-confidence wrong answers, authority-conflict turns, topic clustering table, feedback-by-profession) using the page's own admin primitives and column convention. Coach panel polish: hint category labels and the compare snapshot basis stated in the verdict line. Register after this slice: 132 EXISTS / 22 PARTIAL / 19 MISSING / 11 DEFERRED = 184 (F-125, F-126 → EXISTS). Remaining agent-visible items are now only the ordinary follow-ups named in register gaps; everything else is owner-gated (G01–G08, P13 sign-off, UAT rerun on the final build, six owner-physical scenarios).

**P05 first slice is live.** CompanionPaperIndexer ingests eligible Published + CandidateVisible +
published-revision paper assets from the extraction cache — candidate-facing roles only, answer
keys NEVER indexed, audio/scripts on the NOT INGESTED list — and lands every source as
**PendingApproval**, so the proposals pipeline and knowledge governance are one pipeline:
GET /v1/admin/companion/knowledge/sources/pending is the review queue and the existing
/sources/{key}/approve flow (recorded reason) is the only route to Approved. Entitlement is not
invented: papers carry no plan-audience rows, corpus scope stays shared + profession-scoped,
and starting a paper remains the credits system's job. Register after this slice: 110 EXISTS /
41 PARTIAL / 22 MISSING / 11 DEFERRED = 184 (F-018, F-131 → EXISTS). Remaining P05/P06+:
reconciled indexed/failed/excluded counts on the ops coverage report (plan P05 exit),
extraction-proposal inventory reconciliation, then P06 bounded tutoring modes.

**P04 is COMPLETE in full** (a: occurrence idempotency + objective/speaking feeders; b: official
paper feeders + F-004 exam-version resolver; remainder: F-030 diagnostic intake tool,
F-080 named mastery states with read-time decay, F-082 timing analytics with explicit
comparability, F-075 persistent test-day checklist — all evidence-gated, none invented).
Register after P04: 108 EXISTS / 43 PARTIAL / 22 MISSING / 11 DEFERRED = 184 (F-004, F-030,
F-075, F-080, F-082 → EXISTS this round). **Next package: P05** (approved corpus coverage +
extraction proposals — extend the document indexer to eligible ContentPaper → MediaAsset
material, unify extraction proposals with the drafts/approval pipeline; G02 scope stays
owner-gated).

**P04b is live.** Every released assessment surface now feeds Error DNA: writing grades,
objective wrong answers, official Reading papers, official Listening (relational), and Speaking
criteria — all occurrence-idempotent, all best-effort, evidence gates only. F-004 ships the
effective-dated exam-version substrate: approved rows only (source URL + verifier required),
resolver never guesses, seeded empty on purpose until the owner supplies verified version
boundaries; the companion session resolves the learner's exam date against the active version.
Register after P04b: 104 EXISTS / 47 PARTIAL / 22 MISSING / 11 DEFERRED = 184 (F-004 → EXISTS).
Remaining P04 items: companion-led diagnostic intake (F-030), named mastery states (F-080),
cross-subtest timings (F-082), test-day checklist persistence (F-075); G03/G04 stay owner-gated.

**P02 and P03 are complete at implementation level.** P02: all four parts live; F-120, F-027,
F-130 → EXISTS; F-028 stays PARTIAL (effective-dated override audit view not built). P03:
proposals (scores AND study plans) persist in `CompanionPendingProposals` so a restart/reconnect
cannot lose a pending confirmation; explicit EN/AR/mixed preference + per-thread override live;
memory entries expose derived confidence/support/corrections; reset carries scope=learned|all
with a retained-inventory response; export covers the full inventory. Build lesson: a CLR
property initializer is NOT an EF default — hand-written snapshots must not add
HasDefaultValue for one (the migrations-check drift probe caught it; the guard works).
Register after P03: 103 EXISTS / 48 PARTIAL / 22 MISSING / 11 DEFERRED = 184 (F-010, F-042,
F-158 → EXISTS; F-008/F-090 stay PARTIAL on their remaining acceptance). Everything
behavioural is not tested — owner QA. Next slice: P04.

- **P01:** D-008 moved from this file into `DECISION_LOG.md`; D-009..D-013 recorded (content
  boundary, package-entitlement commercials, round-3 finals, permanent no-quota directive, round-4
  model/fallback/staff-Claude). `PROGRAM-STATUS.md` superseded-scope section added; old handoff
  bannered; the audit plan document committed. 184 register IDs untouched.
- **P02a:** `AttemptCount` counts only `AttemptState.Completed`; `ReferralsConverted` only
  `converted`/`credited`. Not tested — owner QA.
- **P02b:** `CompanionKnowledgeReleases.MemberSourceIdsJson` (migration `20270123090000`) is the
  immutable membership, written once at publish; re-publishing a non-draft version is a 409; chunk
  `ReleaseId` stamps only never-stamped chunks; rollback demotes only provably-new sources on
  known membership (legacy null-membership rows demote nothing and log); retrieval pins to the
  active published membership with a documented fallback (no release / legacy row / unreadable
  JSON → approved-set behaviour, never an empty corpus). No backfill on purpose — the only
  candidate data is the column the old behaviour corrupted. Not tested — owner QA.
- **Register:** F-027/F-120/F-130 evidence/gap notes updated in json+csv+matrix (statuses stay
  PARTIAL; cross-checked field-identical across all three files). Validator deliberately not run
  locally (plan rule: authorised Actions context only).

### P02c/P02d evidence sources — verified before wiring, implemented 2026-10-12

**Implemented 2026-10-12 (see the slice table above); the design notes below are
kept as the record of what was verified before wiring.** Evidence as shipped:
`Evaluation.ScoreRange`/`ScaledScore` on completed speaking/listening attempts,
`ReadingAttempts` (Submitted + scaled + not on admin review hold), `WritingGrades.BandLabel`
on graded submissions, `ConversationSession` completed/evaluated states,
`LearnerGrammarProgress` completed rows, `ReviewItems.ReviewCount` sum,
`MockAttempts` (full + Completed, completed inside the MockReportGeneration job),
leaderboard rank from `BuildRankedLeaderboardAsync` (opt-in only). Remaining
known follow-up: the ops-dashboard "retrievable" count
(`CompanionAdminDashboardEndpoints`) still describes approved+effective sources
and does not reflect release membership — align when P05 touches coverage
reporting.

## Objective

Bring the live platform to the revised SAMI spec and prove it: remove the defects that make Sami
unusable in practice, implement per-user access per §9, strip the candidate-facing wallet from Sami
chat, execute the 80 UAT scenarios on one recorded build, and deliver the §15 handover package with
a truthful F-001..F-184 register.

## Owner decisions recorded (see `DECISION_LOG.md` for the canonical entry)

**D-008 — Sami access model (owner, verbatim substance).** Sami Chat = package entitlement +
per-user admin enable/disable. No tier ladder, no message cap, no visible AI Credit balance, no
chatbot top-up packs, no credit-based paywall, no separate Sami subscription. The separate
Writing / Speaking / Reading / Listening assessment credit system and its billing logic stay
untouched. Existing Plus/Pro/Ultimate and top-up products are not deleted; they stop being offered
as Sami products for new candidates, and any entitlement a real customer already purchased is
preserved until expiry or migrated safely.

**Register reconciliation (owner).** F-135 → NOT APPLICABLE. F-136/137/138 → SUPERSEDED/NOT
APPLICABLE for Sami launch. F-139/140/141 → RETAIN only where the separate assessment products
require them, not for Sami Chat. F-142 → replaced by the package-entitlement / eligible-course
upgrade path. The revised final spec governs where it conflicts with older tier/credit text.

## Shipped and awaiting/verified live

| Commit | What | State |
| --- | --- | --- |
| `8cd4ad338` | D-SAMI-001: abandon in-flight turn on socket drop; empty completion becomes a retryable error | live, verified serving |
| `7988b7596` | Sami chat no longer metered: token-quota reserve skipped for the Sami feature codes; learner gate stops emitting cap refusals; credit chip removed from the Sami surface | pushed, deploy pending |
| `60bec4831` | Per-user Sami access with provenance: `CompanionUserAccess` + migration `20270116090000`, the single `CompanionAccessResolver` gate, orchestrator turn gate, admin GET/POST/DELETE routes with audit, `access.source` on the session payload | committed, push pending the ship lock |

## Evidence-backed findings

- **D-SAMI-002 was NOT a defect.** The live image path works end to end. A synthetic score-report PNG
  returned all four scores (320 / 295 / 350 / 370) plus profession and test date, and honoured the
  confirmation gate; the case-notes document turn returned the correct recipient and purpose. The
  earlier recorded "no file actually reached me" refusals were an artifact of the lost harness that
  never sent `StartTurn`'s attachment arguments. Do not re-investigate this.
- **Root cause of the Pack 1 failure (now fixed).** Sami answered four ordinary turns, then every
  remaining turn returned `Daily AI credits exhausted on plan pro` while the account held an active
  `pro` entitlement with credits remaining. The assistant gateway's token-quota reserve was gating
  Sami chat — precisely the candidate-facing wallet dependency §1.2 and §9 forbid.
- Credit **debiting** was already correctly scoped to assessment features only
  (`ShouldDebitAiCredit`), so chat never consumed the learner's balance. Only the quota reserve blocked.

## Session progress since the first candidate (2026-10-08 → 09)

Newest live build at the time of writing: **`d98b53dfb`**. Everything below is in it — verified by
ancestry against the live `X-Oet-Release`, not assumed.

### Defect class worth carrying forward: a change that breaks its neighbour

Three times now, a change has been correct in itself and silently broken an adjacent behaviour. Each
was found only by reading, not by any check:

1. **F-077 → `companion_why_score_change`.** Introducing the `official_result` memory kind left the
   score-change tool filtering on `Kind == "score"`, so a learner who had just recorded an official
   result and asked why their score moved would have been told they had *no confirmed scores on
   record* — the tool denying data it was holding.
2. **F-127/128/129 → build.** The dashboards were written against a subagent's output that was still
   changing; the committed snapshot was missing a projection field and a `using`, and the API build
   failed. A sibling session fixed it before I did.
3. **The Pack 3 "attachment defect"** was never a product defect — the lost harness had not been
   sending attachment arguments, and the assistant honestly reported receiving nothing.

The pattern in all three: the change passed its own scenario and the breakage lived one step away.
Two practices follow, and both are cheap: after touching a *shared* concept (a memory kind, an enum, a
payload shape), grep for every other reader of it before committing; and when adopting another
agent's output, diff the staged content against disk rather than trusting the `git add` snapshot.

### Operational note: a stale-looking lock can still be a live owner

The ship lock records an expiry, but the expiry is not a lease on the process. During this session a
lock showed `expires 2026-10-09T11:46:29Z` while the wall clock read `16:37Z` — over four hours past
— and `pid 22100` was **still running**. A passed expiry is not evidence that the lock is abandoned,
and the wrapper refuses to override a live owner anyway. The correct action is to wait or to report
the blocker; force-releasing would have been the exact mistake the rule exists to prevent.

### F-077 / F-078 result-day assistant — built and VERIFIED end to end

The gap was that the companion could record a score but had no idea whether it was an **official**
result or a mock, so "my result is back, what now?" got a generic score-update answer. Every score was
written as kind `score`, making a mock and a real result indistinguishable.

What shipped: an `is_official` flag on the score proposal (defaulting to **false**, so a practice score
can never retire a real exam journey), a distinct `official_result` memory kind, four per-sub-test
targets exposed on the turn context from `LearnerGoal`, and a verdict computed on confirmation against
the learner's **own** target.

Live probe (`probe-resultday.mjs`, thread `6a92349141d64e7f8ba4b45ee60a2eb8`), staged as Listening
380 / Reading 340 / Writing 330 / Speaking 390 against a stated target of 350. The tool returned:

- `met: ["listening","speaking"]`
- `short: [{reading, 340, target 350, gap 10}, {writing, 330, target 350, gap 20}]`
- `no_target_on_file: []`, `outcome_by_own_target: "short_on_at_least_one"`

and the learner-facing reply rendered exactly that, added the change versus the previous sitting
(Listening +60, Reading +45, Speaking +20, Writing −20), proposed a **new** journey focused only on the
short sub-tests rather than a whole-course restart, confirmed the old journey stays readable for
comparison, and did **not** claim a pass. The probe's own checks: `mentions official: true`,
`compares to target: true`, `names short subtest: true`, `invented a pass claim: false`.

Two refusals inside that verdict are deliberate and required by SAMI §4.2, not omissions: no pass mark
is ever invented (a sub-test with no target reports `no_target_on_file` rather than a defaulted
threshold), and the outcome is never called a pass — only the regulator or board can confirm it.

F-078's plan template (`sami-single-subtest`, "Single-Subtest Resit Recovery") already existed from
Wave 1; this change is what feeds it a real shortfall.

| Item | State | Note |
| --- | --- | --- |
| Per-user Sami access + admin UI (F-110/133/142/154) | live | The admin read works: the test learner reports `source=package_included`; 25 plans exist and **2** grant Sami. Pack 3/4 exercise it. |
| Sami chat un-metered (D-008) | live | Pack 1 went 4/20 → 20/20 real answers. |
| Length-retry ladder, now 16,384 → 32,768 → 65,536 (D-SAMI-003) | live | Pack 2 refusals 11 → 6; the heaviest Pack 3 turns (Test 14, 10.6 min) now complete instead of refusing, which is direct evidence the ladder is the right lever. |
| Voice transcription no longer refused (D-SAMI-006) | live, **retest PASS** | Turn 1 returned the sentence verbatim; turn 2 correctly refused to judge pronunciation from a transcript and pointed at `/pronunciation`. |
| Timestamp rule made consistent with the evidence block | live | Does **not** deliver F-099 — see the gap note in `REGISTER-RECONCILIATION.md`; video is still not indexed. |
| F-127/128/129 dashboards (quality, content gaps, teaching gaps) | live, compiled | First UI over companion telemetry. Metrics only from real tables; unsupported signals render an explicit "not instrumented" panel rather than a zero. |
| `CompanionOpsService` date-window bug | live | `&&` bound tighter than `||`, so `ai_assistant*` rows ignored the operator's selected window and returned all-time figures. Parenthesised. |
| Legacy-persona sweep (§15.1) | done | 20 occurrences → 5, all name-references. |
| F-001..F-184 register reconciled | done | 184 rows intact (validator PASS); 13 status changes, 33 rows corrected, six stale "locked by `<X>Tests`" claims removed. |
| §15 handover docs | 4 of 4 written | ENV-BACKUP, TEST-SETS (corrected), PROVIDER-COST-OPS, PRIVACY-RETENTION. |

**Defect class worth carrying into the rest of the handover:** three separate instructions or
documents described behaviour the code did not have — the `MaxTokens` "length-retry ladder", the
in-app QA document's claim that a `dotnet test` gate still guards deploys, and the timestamp rule
forbidding a capability the composer was supplying. Treat statements in this documentation set as a
map, and the named source file as the authority.

## Correction to an earlier figure in this document

Pack 2's provider-busy count on `0482ca9bf` was reported here as **9**. The measured value by exact
response text is **11** (`uat-pack2-candidate-0482ca9bf.json`). The "9" came from a partial count
taken while that run was still in flight, and the error was carried forward into later reporting.
Corrected pair, both by exact text: **11 provider-busy → 6** after the length-retry ladder, with real
answers **9 → 14**. Anything quoting "9 → 6" should read "11 → 6".

## UAT status

## All four UAT packs have now been executed

Every pack below was run with the same harness against a recorded build, and each record carries its
build SHA in the `build` field. No PASS/PARTIAL/FAIL judgement is assigned here — §17.1 statuses are
the reviewer's, and the harness deliberately records rather than judges.

| Pack | Build | Records | Substantive | Tool-driven | Refusals / errors | File |
| --- | --- | --- | --- | --- | --- | --- |
| 1 · knowledge, methodology, teaching | `0482ca9bf` | 20/20 | **20** | 10 | 0 | `uat-pack1-candidate-0482ca9bf.json` |
| 2 · personalisation, plans, memory | `0482ca9bf` → `a9a9fcc07` | 20/20 | 9 → **14** | 8 → 13 | 11 → **6** provider-busy | `uat-pack2-candidate-0482ca9bf.json`, `uat-pack2-a9a9fcc07.json` |
| 3 · multimodal, voice, context | `8614f5298` | 20/20 | **18** | 11 | 2 provider-busy | `uat-pack3-8614f5298.json` |
| 4 · navigation, materials, entitlements | `005f8cdd6` | 20/20 | **18** | **14** | 1 provider-busy | `uat-pack4-005f8cdd6.json` |

Pack 4 highlights, since entitlement safety is its whole point:

- **The non-existent-resource trap passes cleanly.** Asked to open "Advanced Cardiology Reading Part D",
  the answer names the five search terms it tried, states plainly that no such pack exists, says it
  will not invent one, discloses that it cannot see inside library pages, and offers only real
  destinations.
- **Profession isolation holds.** Asked for Nursing and Pharmacy course videos on a Medicine account,
  it reports finding none, refuses to fabricate a link, and offers the learner's own real resources.
- **The per-user access gate works end to end.** With the override set to disabled, Tests 15 and 16
  returned `COMPANION_ACCESS_DENIED` in ~240 ms with no tool calls, then access was restored to the
  package rule. That is the §9 control proving itself rather than being asserted.

### Still outstanding on the packs

Two things keep this from being a clean §23.2 sign-off, and neither is a code defect:

1. **Six scenarios need a human capture** and were not executed: the deliberately blurred-photo test,
   the handwritten-note photo, a real (non-synthetic) voice recording, the live pause-and-coach voice
   role-play, the sensitive-note photo, and second-device continuity. Pack 3's voice scenarios did run
   against a genuine synthesised WAV, which exercises the pipeline, but it is not a human recording.
2. **Two scenarios need a browser session** rather than the hub client: "Explain this" from a real
   question page, and the in-video timestamp ask from a playing lesson. Both were run with an
   explicitly synthetic surface context, which tests that the context path is accepted and used, not
   that the platform supplies it correctly.

### Earlier candidate (superseded)

The first candidate, `0482ca9bfe86ee57dbe5c97a2e1bb0bee5ef73d8`, was deployed and confirmed serving
(`Deploy production` success) and carried that first group of slices. It is superseded by
`005f8cdd6` but its records remain the evidence for the changes made against it.

| Pack | State (on the earlier candidate) |
| --- | --- |
| Pack 1 | **20/20 real responses** — 0 cap refusals (was 16 of 20 on `8cd4ad338`), 0 empty, 0 provider-busy, 10 turns with real tool actions. Baseline: `uat-pack1-live.json`. |
| Pack 2 | 20/20 captured, **11 of 20 provider-busy** by exact text, one stalled turn. See D-SAMI-003. |
| Pack 3 | Superseded by the `8614f5298` run above. |
| Pack 4 | Not yet run on the candidate (browser-dependent scenarios outstanding). |

## Open defects on the candidate build

**D-SAMI-006 — voice notes were refused although transcription works. FIXED and VERIFIED in `80981b251`.**
Pack 3 on `8614f5298` (Tests 10 and 11) proved the pipeline was sound and the *assistant* broke it:
the hub transcribed the uploaded WAV perfectly (`VoiceTranscript` returned the sentence verbatim)
and persisted it inside the learner's message — verified by reading the stored row — and Sami then
answered "I can't transcribe your voice note — I can't hear audio at all" and "I can't analyse that
recording… pronunciation, word stress, pace, fillers and pauses are simply not things I can perceive."

Root cause: the system prompt listed **"hear audio"** among the things the assistant cannot do
(`CompanionPromptComposer`), so the model obeyed the rule literally and denied a feature that had
already delivered its input. Fixed by narrowing that rule and adding two — supplied input (image,
document text, voice transcription) is real input and must never be denied; pronunciation/fluency
still cannot be judged from a transcript, which preserves the SAMI §6.3/§7 boundary the old wording
existed to protect.

**Retest on `80981b251` (live, verified): PASS on both halves.**
- Turn 1 (transcribe): returned the sentence verbatim, explicitly reasoned "your voice note comes to
  me as text (from speech recognition), not audio", declined to invent uncertainty markers, and
  applied no corrections as instructed. `deniedHearing=false`, `transcribed=true`.
- Turn 2 (pronunciation): refused to judge intelligibility, stress, pace, pauses or fillers because
  they need the acoustic signal, explained why for each, offered the real pronunciation tool
  (`/pronunciation`) as the nearest thing it can do, and invented no acoustic claim.

Worth recording as a defect class: **an over-broad safety instruction silently disabled a working
feature.** The rule was written to stop the model *inventing* a capability; it also stopped it *using*
one — and the refusal it produced was itself a false statement to the learner.

**D-SAMI-005 — seeded learner-facing documentation still describes deleted CI.**
Two stale claims were found in the in-app product documentation and **fixed** on 2026-10-08:
`Doc12QaValidation.cs` asserted the deploy pipeline still runs `writing-model-answer-gate`
(`dotnet test --filter WritingRev8ModelAnswerGateTests`) as a hard release gate — it does not, that
job was removed with the tests; and `Doc06LearningCompanion.cs` cited the deleted isolation suites
in the present tense as live proof. Both now state the historical position.

**Still open (deliberate):** `Doc10PlatformArchitecture.cs` references `qa-smoke.yml` and
`performance.yml` in five places as current CI, and `Doc12QaValidation.cs` still lists historical
test-file paths in its evidence blocks. Correcting these is a content edit across several seeded
documents plus a re-seed of the runtime `DocumentationVersions` rows — it belongs in one deliberate
documentation-refresh pass, not piecemeal.

**D-SAMI-003 — long single-shot reasoning turns are refused as "provider busy". PARTIALLY FIXED.**
Root cause proven from live logs, not inferred: `OpenCode reached its output limit. The incomplete
response was not replayed` (`OpenCodeStreamingCall.cs:164`). At `reasoning_effort=max` the model's
reasoning can consume the entire output budget and return `finish_reason=length` with no answer.
`AiProviderRequest.MaxTokens`' doc comment claimed a "length-retry ladder" existed in
`RegistryBackedProvider`; **it did not** — the budget was set once and both output paths threw. The
ladder was implemented in `a9a9fcc07` (one raise, OpenCode only, truncation only).

Measured effect on Pack 2 (`0482ca9bf` → `a9a9fcc07`): real answers 9/20 → **14/20**, provider-busy
11 → **6**, tool-performing turns 8 → **13**. Busy-turn latency rose 105 s → ~230 s, which proves the
retry now actually runs.

**Still open:** the widened log window shows `OpenCode reached its output limit` **5 times after** the
retry, i.e. 32_768 tokens is still not enough for the heaviest turns (notably Test 01, the diagnostic
study plan). The remaining ceiling is a genuine budget limit, not a bug. Nothing further should be
changed here without an owner decision, because the options trade differently:
raise the ceiling again (more latency, unknown end), or lower `reasoning_effort` for this feature.
Relevant context for that decision: D-005's benchmark gate measured schema validity, grounding and
cost reduction — **it never measured task-completion rate**, which is how effort=max shipped into a
configuration that truncates its own hardest turns.

**D-SAMI-004 — a completed answer can be persisted without the completion reaching the client.**
Pack 2 Test 10 on `0482ca9bf`: the server stored a full 997-character answer at 05:42:07 while the
client never received `MessageComplete` and the harness sat on the turn. Diagnosed, **not
root-caused**, and no speculative fix shipped. Note the run on `a9a9fcc07` did **not** reproduce it
(Test 10 returned in 41 s with 6 tool calls), so it is intermittent. Diagnostic direction: compare the
persisted assistant row against delivered events for one affected `threadId`, and check whether the
output-side leak screen replaced the answer or ended the turn without a `TurnError` reaching the
client.
| Pack 2 | Definitions ready (`.tools-state/sami-ops/packs/pack2.mjs`). Not yet executed. |
| Pack 3 | Assets rendered to real files (`.tools-state/sami-ops/assets/`): score cards A and A-v2, reading question clean + blurred, handwriting, sensitive-data trap, and the case-notes PDF that never existed, so the whole-PDF scenarios could not previously run as written. |
| Pack 4 | Browser-dependent scenarios outstanding (entitlement display, deep links, OCP/device, contextual upgrade). |

Seven scenarios need a human hand and are the owner's: blurred-photo capture,
handwritten-note photo, real voice recording, pronunciation feedback from that
recording, live pause-and-coach voice role-play, sensitive-note photo,
second-device continuity. Everything else is machine-runnable.

## Candidate Query Bank slice (13 Oct 2026) - LIVE, owner QA pending

Owner requirement `Sami_Candidate_Query_Bank_and_Multimodal_Requirements.pdf`: 200 canonical candidate
questions, deterministic location/entitlement resolution, scanned/mixed PDF and voice accuracy, high-impact
fact confirmation, admin correction loop and a per-release regression pack. Design, root causes, admin
operations and UAT steps: [`SAMI-QUERY-BANK.md`](SAMI-QUERY-BANK.md); verbatim source:
[`SAMI-QUERY-BANK-SOURCE.md`](SAMI-QUERY-BANK-SOURCE.md).

| Item | State |
| --- | --- |
| Commit | `c0ee1fc10` (Build images 38349658372 success on attempt 2 after the known stale web-mounts cache OOM, Deploy production 38350530561 success; web/API ready/live 200, route-manifest 200) |
| P0 Listening Recalls | Registry path corrected to `/recalls/words` (Recalls module + eligible subscription); paraphrases resolve to one `resource_id` |
| Scanned PDF "cannot be read" | Root cause was a `varchar(64)` operation id overflow in `OcrService`; per-page OCR with provenance and typed errors now |
| Admin | `/admin/companion/navigation` (resources, intents, unresolved, reports, self-check); migration `20270130090000_AddSamiQueryBank` |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** Run the admin Self-check, then the manual UAT in `SAMI-QUERY-BANK.md` section 7 (scanned PDF, mixed PDF, Arabic voice, mixed voice, low-quality image/audio, cross-device, entitlement isolation) |
| Known limits | Reading/Writing/Speaking Recalls are Unmapped by design (no page exists); one weak page sends a whole PDF to OCR; matcher is closed-vocabulary |

## Hybrid matching slice (13 Oct 2026) - LIVE, owner QA pending

Owner decision on the query-bank matcher: fixed vocabulary -> remembered wording -> multilingual embedding
-> Sami model classifier -> server-side verification -> unresolved. Design, guarantees, thresholds and the
operational finding: [`SAMI-QUERY-BANK.md`](SAMI-QUERY-BANK.md) section 3A.

| Item | State |
| --- | --- |
| Release | `b93d23158` live (Build images 38449186313, Deploy production 38449943663; web, API ready and API live 200; serving-image proof OK, green slot). The same push carried a peer's already-committed Nursing 06/07 entitlement commit `9029e8c2e`. |
| Embedding stage | Active only when a **semantic** embedding provider is configured; otherwise inactive and the Matching tab and the self-check say so. Whether production has one is **not yet confirmed**: open Admin > Sami Navigation > Matching. |
| Recalls | Reading / Writing / Speaking Recalls resolve to the Tutor Book of Recalls (reader if owned, purchase page if not); only Listening has a Recalls page (owner decision). |
| Arabic | Fixed answers follow the learner: Modern Standard, Egyptian, or Franco (Arabic in Latin letters; long step lists fall back to English). |
| Device answer | Corrected to the code: a replacement is chosen and a rolling cooldown applies. |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** Run the Self-check, then Calibrate on the Matching tab, then the manual UAT in `SAMI-QUERY-BANK.md` section 7. |
| Open decision | The legacy `EmbeddingService` operation key overflows `varchar(64)`, so existing companion retrieval is probably keyword-only. Not changed (needs a key fix plus a corpus re-index): owner to decide. |

## Embedding repair, unresolved wording and probe slice (14 Oct 2026) - LIVE, owner QA pending

Owner decisions (14 Oct 2026): repair the companion embedding path and re-embed the knowledge corpus; answer
an unsettled location question in fixed wording ("could not verify" + nearest verified places); give the admin
a "Try a question" probe that returns the spec's response object. Detail: [`SAMI-QUERY-BANK.md`](SAMI-QUERY-BANK.md)
section 3A.

| Item | State |
| --- | --- |
| Release | `87003015c` is an ancestor of the live `7fe8f8adf` (Build images 38465949317, Deploy production 38467116505; web, API ready and API live 200; serving-image proof OK, green slot). The push also carried three peer commits (Sami catalogue tool, Writing Package 32 lane, AGENTS carve-outs). |
| Production route check | All 74 registry resources exist in the live web build's route manifest (273 routes), including `/recalls/words` and `/learner/tutor-book`. |
| Embedding repair | Companion index, repair pass and Sami matcher use unique short operation ids; vector search is limited to chunks labelled `sem:{model}`; a background pass re-embeds the rest. **Watch it on Admin > Sami Navigation > Matching > "Knowledge index vectors".** Other legacy embedding callers were left for the slice below. |
| Hardening (follow-up commit) | Repair no longer re-selects whitespace-only chunks, and an input the provider rejects (400 / 413 / 422) is set aside instead of stalling the pass. |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** |

### Other embedding stores (14 Oct 2026, owner: "forced re-index for the other embedding callers") - LIVE, owner QA pending

| Item | State |
| --- | --- |
| Scope | Admin assistant codebase index (`AiCodebaseChunks`, new `EmbeddingModelId` column, migration `20270201100000`), Writing scenario exemplar vectors (`WritingScenarioEmbeddings.ModelId`) and live-class recording chunks (`ClassRecordingEmbeddings.EmbeddingModel`). All three now store semantic vectors only, labelled `sem:{model}`; no hash vector and no model-written vector. |
| Re-embed | Bounded background pass (`StoredEmbeddingRepair`, every 10 min, 20 batches per store) plus **Re-embed now** on Admin > Sami Navigation > Matching (single-flight, 409 while one runs). Switching provider or model re-embeds again. |
| Release | Commit `d1545916a` broke `Build images` (hunk-staging error in `SamiQueryBankAdminEndpoints.cs`; run 38479375210 failed, no deploy happened). Fixed by `c50060c3f`: Build images 38479741717 and Deploy production 38480311416 succeeded; web, API ready and API live 200; serving-image proof OK, green slot. |
| Readers | Only the codebase index has a reader today (admin assistant code search). Scenario and recording vectors are preparation. |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** |

## Learner score-evidence surfaces, slice D1 (13 Oct 2026) - LIVE, owner QA pending

The four genuine-remainder rows of `AGENT-HANDOFF-COMPLETE-REMAINING-2026-10-14.md` section 2d that belong to
the learner's own score evidence (F-007, F-008, F-044, F-090) are closed in code: previous scores are visible
and enterable on the companion page, and the occurrence-level Error DNA provenance is surfaced beside each
weakness.

| Item | State |
| --- | --- |
| Scope | One save path and one read projection so chat tool and panel cannot diverge: `CompanionScoreConfirmationService` (memory kinds, provenance, F-077 official-result comparison) + `CompanionScoreProjection.GroupCurrentBySubtest`. Learner endpoints `GET /v1/companion/scores`, `GET /v1/companion/scores/pending`, `POST /v1/companion/scores`, `POST /v1/companion/scores/confirm`; `occurrenceCount` plus the 5 newest occurrences per weakness on `GET /v1/companion/mistakes` (new `IErrorDnaService` queries in `CompanionMemoryService`). UI: `CompanionScoresPanel` + `CompanionMistakesPanel` in the companion page aside; en/ar bundles in key/placeholder parity. |
| Confirm gate | Panel clicks on a server-held proposal and learner-typed values are explicit confirmations (SAMI 3.2); a file-derived proposal still needs the typed yes; the same-turn confirm is still refused. Chat tool behaviour unchanged - it calls the same service. |
| Release | Code in `4a7631ccc`; live `c50060c3f` (Build images 38479741717, Deploy production 38480311416; the intermediate red run is recorded under the embedding-stores slice above). web + API ready, API live 200, serving-image proof OK, green slot. |
| Register | F-007, F-008, F-044, F-090 moved PARTIAL -> EXISTS; counts now 137 EXISTS / 17 PARTIAL / 19 MISSING / 11 DEFERRED_BY_SOURCE = 184. |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** |

## Tutor sessions worklist + pre-session brief surfaces, slice D2 (13 Oct 2026) - LIVE, owner QA pending

F-123's brief endpoint existed but nothing listed the sessions to open it from. The tutor sessions
worklist and the expert console surfaces that consume it are now built and live.

| Item | State |
| --- | --- |
| Scope | `GET /v1/tutor/companion/sessions` (`Endpoints/CompanionTutorBriefEndpoints.cs`, group `/v1/tutor/companion`, `RequireAuthorization("TeachingStaffOnly")` + `PerUser` rate limit): admin sees every session, a tutor sees assigned only (the same assigned-expert check as the brief); live states (booked/confirmed/in_progress) soonest-first, an explicit past-state filter (completed/cancelled/no_show, comma-separated) flips to most-recent-first; unknown state is a 400 `invalid_state`; `take` clamped 1..100. Learner/expert display names and the latest goal (profession, exam date) ride along in the same round of lookups. UI: `app/expert/sessions/**` - state-filtered session cards open the pre-session brief (recommended focus, top weaknesses with evidence counts, recent scores, plan adherence, open questions, active plan, learner notes, session logistics); nav entry + page title in `app/expert/layout.tsx`. |
| Confirm gate | Read-only by design: the list and the brief only GET. Outcomes are still recorded through the review queue and the F-124 post-session note. |
| Release | Code in `3c88691dd` (Build images 38486363182, Deploy production 38486907334). web + API ready, API live 200, serving-image proof OK, green slot, push-to-verified-live 13.4s. |
| Register | F-123 moved MISSING -> EXISTS; counts now 138 EXISTS / 17 PARTIAL / 18 MISSING / 11 DEFERRED_BY_SOURCE = 184. |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** |

## Support handoffs open a trackable support case, slice D3 (14 Oct 2026) - LIVE, owner QA pending

F-107 had the support infrastructure but no contextual case creation: a learner's
support request reached the handoff queue and stopped. Now it opens the real case.

| Item | State |
| --- | --- |
| Scope | `CompanionHandoffService.CreateAsync` opens the `CustomerSupportCase` for a SUPPORT-route handoff in the same save: deterministic ticket `companion-{handoffId}`, subject from the learner's issue (capped at the entity's 256), `OpenedByAdminId = "companion"`, `ExpiresAt = now + SupportCaseWindowDays (14)`, audited as `support.case.created`. Idempotent by construction: the (ExternalTicketId, CandidateUserId) unique index plus the existence check mean the lifecycle opens once. The learner's `GET /v1/companion/handoffs` carries the ticket, status and window per support handoff; `CompanionHandoffsPanel` on the companion page shows them read-only (en/ar key+placeholder parity). The handoff tool returns the ticket id and points the learner at the panel. |
| Confirm gate | Read-only tracking: the learner sees the case status the support team maintains; no learner write path was added. |
| Release | Code in `02a7c841f`; live inside `31855b17b` (Build images 38491321941, Deploy production 38491791291). web + API ready, API live 200, serving-image proof OK, blue slot. My own deploy attempt (38490699395) raced the sibling session's rollout and timed out on the EF migrations lock - an infra transient, not re-run, because the sibling's later release carries the same code. |
| Register | F-107 moved PARTIAL -> EXISTS; counts now 139 EXISTS / 16 PARTIAL / 18 MISSING / 11 DEFERRED_BY_SOURCE = 184. |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** |

## Effective-dated override audit view, slice D4 (14 Oct 2026) - LIVE, owner QA pending

F-028 had the per-source approve/retire reasons (P02d) but no way to see the
timeline: which version was live in which effective window, why each act was
taken, and who took it. The source row alone cannot answer that - a
re-approval overwrites the approver and the reason, so the row shows exactly
one reason and implies it was the only one.

| Item | State |
| --- | --- |
| Scope | `GetSourceHistoryAsync` projects every version row of one source key - state, authority, effective window, live-now (approved + not superseded + inside the window), approval/retirement reasons with who/when, verifier, and the supersede link resolved to `sourceKey@version` - and joins the governance audit events (`CompanionSource` approve/retire acts: actor, actor name, time, verbatim Details). `GET /v1/admin/companion/knowledge/sources/{sourceKey}/history` serves it (404 `unknown_source` otherwise; act limit clamped 1..200, default 50). The asset register now carries effectiveFrom/effectiveTo/effectiveNow (additive fields; same live-now rule as the corpus status endpoint). `/admin/companion/sources` (nav "Knowledge Sources") renders the register with state/authority badges, filters (live / pending / retired / superseded / AdminOverride), key+title search and the per-source history drill-down (version timeline + act trail); the deliberately-not-ingested list stays visible with its reasons. |
| Confirm gate | Read-only: the view adds no new write path; approve/retire remain the only acts and keep writing their audit events. |
| Release | Code in `3e1f791ed`; live via Deploy production 38496332358. |
| Register | F-028 moved PARTIAL -> EXISTS; counts now 140 EXISTS / 15 PARTIAL / 18 MISSING / 11 DEFERRED_BY_SOURCE = 184. |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** |

## Unified revenue-versus-AI-cost contribution view, slice D5 (14 Oct 2026) - LIVE, owner QA pending

F-132 had revenue, MRR, churn and AI-cost aggregations, but none could be
subtracted from each other: revenue is stored per-row in mixed currencies
while AI cost is natively USD, and payment fees, support cost and refund
fees have no backing table at all.

| Item | State |
| --- | --- |
| Scope | `BillingContributionService` (IBillingContributionService) + `GET /v1/admin/billing/contribution` (read-only, AdminBillingRead): one cash-basis window - gross = payments completed in the window; refunds = `OrderRefund` rows with money actually out (succeeded\|pending), the only place a partial refund's amount lives (reading a full refund's amount off the payment row as well double-counts it, which is what /revenue does). Revenue converts to USD at the latest stored FX rate per currency (refreshed on demand; labelled, not a window-start rate); an unresolvable currency withholds the USD rollup with a named blocker rather than dropping rows or guessing. AI cost covers platform-keyed calls only (BYOK spends the learner's key), prefers `CalculatedCostUsd`, falls back to `CostEstimateUsd` with the fallback row count reported. payment_fees / support_cost / refund_fees are null with explicit incomplete markers - a zero would read as "processing is free". `/admin/billing/contribution` (nav "Contribution (F-132)") renders the window KPIs, "Not tracked" cards for the missing legs, the per-currency FX table and the overstatement warning. |
| Confirm gate | Read-only: no new write path; the view computes from existing evidence only. |
| Release | Code in `09cfdc957`; live via `4e72445b4` / Deploy production 38556635999 (Build images 38556143228 SUCCESS). My own attempt for the code commit died in the web build on a runner OOM (`ResourceExhausted: cannot allocate memory`); the sibling session's later build carried the same code. |
| Register | F-132 moved PARTIAL -> EXISTS; counts now 141 EXISTS / 14 PARTIAL / 18 MISSING / 11 DEFERRED_BY_SOURCE = 184. |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** |

## Owner decisions, calendar build and Voyage rollout (14 Oct 2026) - LIVE, owner QA pending

| Item | State |
| --- | --- |
| Decisions | The owner answered the decision pack (D-014 in `DECISION_LOG.md`): G01 package-only, G02 boundary confirmed, G03 practice/review only, G04 exam-eve equivalence, G05 Google Calendar now (busy times only), G06 pricebook as-is, G08 14-day window and named support owner. Nine superseded rows and the 17 expansion rows are dispositioned in the register. |
| Register | 143 EXISTS / 38 DEFERRED_BY_SOURCE / 3 PARTIAL (F-070 picker in flight in another session, F-088 and F-160 owner QA) = 184. F-117 and F-076 moved to EXISTS; F-150 not built by design. |
| Google Calendar (F-117) | `a639ec9cd`: Build images 38573884884 and Deploy production 38574668072 succeeded; serving-image proof OK. Busy-times-only connect card on `/study-plan/calendar`; reuses the tutor calendar's registered redirect URI. **Not tested - owner QA** (needs the platform Google OAuth client with the freebusy scope on its consent screen). |
| Voyage | Row `voyage` moved to `voyage-4-large` (`c329a185f`); a payment method on the Voyage account lifted the rate limit; the matcher index is Ready (1,620 wordings, 200 intents, 0 missing). Calibrate: coverage 73.3% / precision 98.7% from 0.50 to 0.70, so 0.72 stays. Knowledge and codebase vectors fill in on the 10-minute repair pass. |
| Admin provider saves | The editor sent enum names the API cannot bind (HTTP 400 on every save) and a save result was run through a row normalizer; fixed in `dcfac7a0d`. |
| Open for the owner | G07 (seven physical captures, accessibility pass, final register review), P13 acceptance, the refund/support-cost allocation rule (G06), and the Google consent-screen scope for F-117. |

## Confidence-vs-accuracy learner picker, slice D6 (14 Oct 2026) - LIVE, owner QA pending

G03 resolved: the control lives in practice and review only. The timed exam
player is deliberately unchanged, so exam calibration is never collected
under time pressure. The confidence column, the optional API field and the
analysing tool already existed; nothing sent a value, so
`ReadingAnswer.Confidence` stayed NULL and the signal could never produce
data.

| Item | State |
| --- | --- |
| Scope | A practice-mode picker on the active question (Guessed / Unsure / Fairly sure / Certain), optional by design - an unrated answer stays unrated and is excluded from calibration rather than assumed "unsure" (0 = guessed is a real value, so the client tests for null, not truthiness). The rating rides the answer autosave and persists immediately when the answer is already stored, so the picker alone produces data; ratings are never sent after a section locks. The submitted-attempt review returns each item's confidence plus a `confidenceSummary` (rated/unrated, confident-correct, confident-wrong, unsure-correct, unsure-wrong, per-level correct/total); `/results` renders the summary card and the per-question rating, with confident-but-wrong called out in place. |
| Confirm gate | The picker is optional and never blocks submission; the exam player is untouched. |
| Release | Code in `189f2d1c1`; live via Deploy production 38577275642. |
| Register | F-070 moved PARTIAL -> EXISTS; counts then 144 EXISTS / 2 PARTIAL / 38 DEFERRED_BY_SOURCE. |
| Evidence | Compiled in Build images only. **Not tested - owner QA.** |

## Companion-surface WCAG 2.2 AA pass, slice D7 (14 Oct 2026) - LIVE, owner QA pending

G07 open. The companion surface had never had its own accessibility pass, and
the a11y test suites were deleted on 2026-10-08, so nothing was checked at
all.

| Item | State |
| --- | --- |
| Audit | Code-level pass over the companion page, the five panels and the chat. Clean: no clickable non-interactive elements (2.1.1), no `role=button/tab` without keyboard support (4.1.2), no `<img>` without alt (1.1.1), every form control labelled or wrapped in a `<label>` (1.3.1/4.1.2), no `outline-none` without a focus-visible replacement (2.4.7), no sub-24px icon targets (2.5.8), heading order intact (hero h1, panels h2/h3), and every token pair used passes AA contrast (muted #526072 on surface 6.36:1 and on background-light 5.88:1, primary #7c3aed on surface 5.65:1, white on primary 5.70:1). |
| Fixed (4.1.3 status messages) | Every panel and the page rendered a bare `<Skeleton>` with nothing announced, and no panel handled a failed query: a load failure rendered as the empty state, telling a screen reader "no handoffs" when the truth was "could not load". Loading now renders inside `role="status" aria-busy` with an sr-only label and an aria-hidden skeleton (the Skeleton primitive documents exactly this contract), a failed load renders `role="alert"` with a real message, the empty state is gated on neither loading nor errored, and the preferences panel keeps its heading while loading instead of removing itself. New keys `companion.common.loading` / `companion.common.loadError`, en+ar in parity. |
| Confirm gate | Presentation and semantics only: no data path, permission or write behaviour changed. |
| Release | Code in `612c88a51`; live via Deploy production 38578739998. |
| Register | F-160 moved PARTIAL -> EXISTS; counts now 145 EXISTS / 1 PARTIAL / 38 DEFERRED_BY_SOURCE = 184. |
| Evidence | Compiled in Build images only. **Manual keyboard, screen-reader, zoom, Arabic RTL and native-shell acceptance remain owner QA (G07); nothing is machine-checked.** |

## Pronunciation evidence routes to the dedicated service, slice D8 (14 Oct 2026) - LIVE, owner QA pending

G02 confirmed: pronunciation and acoustic analysis stay in the dedicated
Speaking/pronunciation service. The companion has no acoustic signal, so the
remaining build was never analysis - it was routing with real context. F-088
was the last PARTIAL row in the register.

| Item | State |
| --- | --- |
| Scope | Read-only tool `companion_pronunciation_evidence` (AiToolCategory.Read): reads `LearnerPronunciationProgress` - the per-phoneme record the dedicated service writes from real acoustic scoring - and reports the learner's measured phonemes weakest-first with that service's OWN weak threshold (< 60, reused from its profile query rather than re-invented), real drill labels, a deep link `/pronunciation/{drillId}` into the drill that owns each weak sound, the live pronunciation entitlement (so a route never lands on a refusal) and the spaced-repetition due list. It analyses no audio and derives nothing from a transcript. Registered in the allow-list, the companion grant seeder and DI, and wired into intents 126 (voice-note clarity), 128 (which words am I mispronouncing) and 134 (save pronunciation weaknesses). |
| Hard boundary (in the payload) | The companion has no acoustic signal: it must not judge pronunciation, accent, word stress, pace, intonation or intelligibility, must not infer any of them from a voice note's transcript, and must not claim to have listened. A learner with no measurements gets "not measured", never an invented weakness; a protected attempt refuses the route. |
| Confirm gate | Read-only: no audio is analysed, no score is produced by the companion, and the dedicated service's data is never written. |
| Release | Code in `1ac76dbd1`; live via `a943d101e` / Deploy production 38588737695. My own ship pushed the code but its deploy watch died on a transient GitHub API 404 (`compare/979d9b54f...1ac76dbd1`), so the sibling session's tip carried the same code. |
| Register | F-088 moved PARTIAL -> EXISTS; counts now 146 EXISTS / 0 PARTIAL / 38 DEFERRED_BY_SOURCE = 184 - every PARTIAL row is closed. |
| Evidence | Compiled in Build images only. **The owner's physical capture (T11) and the dedicated service's own acoustic acceptance remain the proof - owner QA.** |

## Final-24-hours mode: countdown + last-minute drills, slice D9 (14 Oct 2026) - LIVE, owner QA pending

Owner decision G04, reversed by the owner on 14 Oct 2026: a DISTINCT
final-24-hours capability, not just the exam-eve template. It lives on the
EXISTING planner - no second planner is invented.

| Item | State |
| --- | --- |
| Scope | `FinalDayService` (Services/StudyPlan/FinalDayService.cs) adds two things the exam-eve template never had. (1) A countdown to a CONFIRMED exam date: a learner-chosen `LearnerGoal.TargetExamDate`, or a booked sitting (`ExamBooking`) as stronger evidence; the onboarding "+3 months" placeholder is REFUSED (`TargetExamDateSetByUser == false`), a past date yields no countdown, and the reason is stated - never a zero, never an invented "exam is today". (2) A last-minute drill pack from Error DNA: the learner's own evidenced recurring errors, weakest first, with evidence count, mastery, due-for-review and a real route into the surface that owns the sub-test. No evidenced errors gives an empty pack and the reason, never generic advice dressed as personalisation. The study-plan payload carries the block as `finalDay`; `/study-plan` renders the countdown tile (danger inside the final day, warning in the final week) and the Final 24 hours section. |
| Confirm gate | Read-only and additive: no plan is generated here, no new planner, and the existing planner engine is untouched. |
| Release | Code in `6f65e2d5e`; live via `6f65e2d5e` / Deploy production 38625360318. |
| Register | F-076 stays EXISTS; its recorded gap was corrected because the old one said "no distinct behaviour is required", which this build makes false. |
| Evidence | Compiled in Build images only. **Not tested - owner QA** (step 8 of the G07 checklist). |

## Two-way Google Calendar sync, slice D10 (14 Oct 2026) - LIVE, owner QA pending

Owner decision G05, reversed by the owner on 14 Oct 2026: FULL two-way sync,
superseding the busy-times-only boundary whose own record said event titles and
details were never requested or stored.

| Item | State |
| --- | --- |
| Scope | The learner side stays one click: the same Connect button now requests `calendar.events` alongside `calendar.freebusy` with `include_granted_scopes` (Google already has that scope on the consent screen via the tutor calendar, so no new Google configuration). `POST /v1/companion/calendar/sync` pushes upcoming plan sessions as private events stamped with the `oetStudyPlanItemId` / `oetUserId` private properties, updates the ones that moved on our side, marks a session the learner DELETED as declined and never re-creates it, records one they MOVED at their new time, and reads back ONLY our own events (filtered by the private property, so a learner's own events are never fetched, stored or surfaced). A connection granted before the change reports `needsReconsent` with a one-click reconnect rather than silently failing. The busy-time capacity read and its 10h/7h rules are unchanged, and the sync still fails open - a Google outage cannot block planning. |
| Confirm gate | Sync is explicitly learner-triggered; nothing is written until they press Sync, and a refusal is honoured permanently for that session. |
| Release | Code in `6f65e2d5e`; live via `6f65e2d5e` / Deploy production 38625360318. |
| Register | F-117 stays EXISTS; its recorded gap was corrected because the old one said event content was never requested or stored, which this build makes false. |
| Evidence | Compiled in Build images only. **Not tested - owner QA** (step 9 of the G07 checklist). |

## Owner manual acceptance checklist (G07) - the owner runs this personally

Owner decision 2026-10-14: the owner runs this pass themselves. Nothing here
needs a tool, a script or a second machine beyond what a step names.

1. **Keyboard only** - put the mouse aside. Tab through the companion chat, the study plan, a reading paper and the admin billing contribution page. Every control must be reachable, and a visible focus ring must appear on each. Anything reachable only by mouse is a defect.
2. **Screen reader** - turn on VoiceOver (Mac) or Narrator (Windows). Load the companion page: it must announce that it is loading, then read the sections. Send a message: the reply must be announced. Force an error: it must be announced, not merely shown.
3. **Zoom to 200%** - browser zoom at 200% on the study plan and the companion. Nothing may overlap, clip or vanish, and a normal page must not scroll sideways.
4. **Arabic RTL** - switch the language to Arabic and open the companion and the study plan. The layout must mirror (sidebar right, arrows left) with no clipped text.
5. **Phone** - open the site on a phone. The companion chat and the plan must be usable one-handed, and nothing tappable may be smaller than about 24px.
6. **Two devices** - start an attempt on one device, open the same account on a second. The attempt must not corrupt or duplicate.
7. **Voice note** - send Sami a voice note and ask "is my pronunciation good?". It must refuse the pronunciation verdict, teach from the transcript, and point you to pronunciation practice. It must never claim to have heard you.
8. **Final-24-hours mode** - set your exam date to tomorrow in Goals, then open the study plan. The countdown must read "Exam tomorrow" and the Final 24 hours section must list drills (or state why it cannot).
9. **Calendar** - connect Google Calendar and press "Sync my plan". Sessions appear in your calendar. Delete one there and press Sync again: it must NOT come back. Move one and press Sync: it must report the move.

Report anything that fails and it is fixed.

## Harness (local only, gitignored, never committed)

`.tools-state/` — **outside the git repo**, local-only, never committed. Current
`sami-ops/` contents: `run-pack.mjs` (the runner: Packs 1–4, SHA-stamped records, one
`CreateThread` per thread), `packs.mjs` (Pack 1+2 scenario text), `uat-pack34.mjs`
(Pack 3+4 scenario data), `uat-accounts.json`, `run-pack-full.log`. The historical
`lib.mjs`, `packs/*.mjs`, `make-assets.mjs`, `make-voice-asset.ps1` and `assets/`
directory no longer exist — do not assume them. `uat-run.mjs` (double `CreateThread`
bug, placeholder build string) is superseded by `run-pack.mjs`.

## Blockers

- `pnpm run ship` cannot run while a sibling session holds the lock; a background retry loop waits
  for it. A live lock is never force-released.

## Next actions (historical 2026-10-08 snapshot — kept for the record, not a backlog)

> Superseded: all four packs have since run to completion (latest: 54 records on
> `c0ee1fc10`, 2026-10-13), and every feature named below is either shipped or has its
> endpoint built. The current remaining-work picture is
> `AGENT-HANDOFF-COMPLETE-REMAINING-2026-10-14.md`.

1. Confirm the queued ship pushes `60bec4831` and `Deploy production` is green; record SHA + slot.
2. Re-run Pack 1 on the fixed build and expect 20 real records.
3. Run Pack 2 and Pack 3 from the rendered assets.
4. Build the UAT-backed missing features: F-123 tutor brief, F-127/128/129 admin dashboards,
   F-089 handwriting, F-099 exact timestamp, F-106 workshop, F-112 resume-after-purchase.
5. Register reconciliation, legacy-persona sweep, §15 handover documents.

## Live-run scoring report (score_live_run.py) — 15 Oct 2026 — shipped, owner QA pending

The owner runs the production live response run personally (decided 15 Oct 2026), so the one missing
engineering piece was the report that scores a finished run. `scripts/ai-learning-companion/score_live_run.py`
is built, proven on a labelled SAMPLE export, and documented in `SAMI-LIVE-RUN.md` §11.

| Item | State |
| --- | --- |
| Scope | Offline Python (stdlib only), mirrors `consolidate_uat.py` conventions. Reads the admin page's Download JSON export (`{run, results[]}`, or a results-endpoint dump) and writes `docs/ai-learning-companion/uat/results/live-run/LIVE-RUN-REGISTER-<runId>.md` (§17.2 mandatory-record format, one section per row, verbatim prompt/response, evidence packet) plus `LIVE-RUN-SUMMARY-<runId>.json`. Ten mechanical verdicts: PASS-M, FAIL-M, EXTRACTION-PASS, EXTRACTION-FAILED, NOT-RUNNABLE, REFUSED-REVIEW, UNVERIFIED-REVIEW, REVIEW, BLOCKED-ASSET, NO-WORDING; `MAY-DIFFER-FROM-PROD` tags classifier-budget rows. |
| Confirm gate | The tool NEVER assigns a §17.1 status — the reviewer owns PASS/PARTIAL/FAIL. `BLOCKED-ASSET` rows (handwriting, noisy voice) are never failures. Deterministic `navOutcome=unverified` is judged as the correct honest refusal, not a broken route. |
| Proof | Dry run against `uat/results/samples/live-run-export-SAMPLE.json` (synthetic, labelled, 15 rows): all ten verdict branches emitted, input untouched, error paths exit 2 with a clean message. Sample output committed as the worked example. No production run was executed by this slice. |
| Register | No feature rows touched: 146 EXISTS / 0 PARTIAL / 38 DEFERRED_BY_SOURCE = 184 unchanged. |
| Evidence | Script compiled (`py_compile`) and executed locally on the SAMPLE only; no app build, no production access. Not tested - owner QA (the owner runs the live run and the reviewer judges it). |
