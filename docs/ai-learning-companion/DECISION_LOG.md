# SAMI Program Decision Log

Material decisions with Product Owner authority, newest first. Per the acceptance
spec's change-control rule (SAMI PDF §24): "If a requirement changes after sign-off,
update this master PDF/version and record the change. Do not manage acceptance through
undocumented chat messages or hidden assumptions." Owner instructions received in the
2026-10-07 planning session are recorded here verbatim-in-substance.

---

## D-016 · 2026-10-19 · Free 10-message Sami trial; Tutor Book / latest recalls intent; canonical brand profile

**Decision (owner order, 19 Oct 2026).** This is the owner's explicit answer to the "ask the owner first" rule in
D-008, D-012 and D-014 (G01). It supersedes only those parts that said no message cap or free allowance may exist.

1. **Free trial.** Every Candidate who has never purchased a paid course or package gets **10 lifetime TEXT-ONLY Sami
   messages**. The learner's message is 1; Sami's reply costs nothing. No voice, microphone, image, PDF, document or
   file attachment during the trial. After message 10 the next message is refused with the upgrade copy and the
   Subscription & Packages action. Buying a Sami-eligible package activates full Sami automatically and the counter
   disappears. A free-trial learner never receives protected content: entitlement gates are unchanged.
2. **It is not a token quota.** It counts learner messages in its own table (`CompanionFreeTrial`), never tokens, never
   `AiQuotaCounter`, never `MonthlyTokenCap`/`DailyTokenCap`. Usage is still recorded in `AiUsageRecord` and never
   blocks. The NO-AI-TOKEN-QUOTAS rule in AGENTS.md stands; the trial is a commercial trial entitlement like
   `FreeSampleClaim`. Learner copy says "free messages", never "allowance", "credits" or "AI".
3. **Tutor Book / latest recalls.** "Tutor Book of Recalls", "latest recalls book" and Arabic/Egyptian equivalents mean
   the Tutor Book product. Not owned: a positive description and only the verified Subscription & Packages action.
   Owned: "You are already subscribed to the Tutor Book" with no purchase action. No Tutor Book reader link until the
   web reader is officially live. The year is never hard-coded: wording is "latest recalls / latest available edition".
   Tutor Book and Listening Recalls stay separate products.
4. **Brand profile.** One admin-editable canonical brand profile (`BrandProfileJson`) is the only source of facts about
   Dr Ahmed Hesham. Sami promotes OET with Dr Ahmed Hesham confidently but never invents awards, rankings, years,
   student numbers, pass rates, qualifications, titles, countries or testimonials. The profile ships with repo-verified
   facts only; the owner fills the rest in Admin.

**Defaults taken (owner may change):** standalone `tutor-book` purchasers count as owners for Sami's wording; a learner
whose only purchase is a non-Sami package is not a trial user; "converted" is stamped the first time an eligible package
is seen; a turn that fails before the model call refunds its message.

---

## D-015 · 2026-10-15 · Model-independent link guard; clean A/B baselines; attachment and consistency packs

**Decision (owner order, 15 Oct 2026).** Candidate Sami keeps PRIMARY = DeepSeek 4.1 Flash (via OpenCode, High) and
FALLBACK = GLM-5.3-Flash (via OpenCode, High), no third hop, until the owner reviews the final side-by-side report.
The final model decision is not made by an agent. To make that report trustworthy:

* **No invented URL ever reaches a candidate, whichever model answers.** `SamiLinkGuard.cs`: the streamed answer is
  split into text and link candidates (markdown links, bare URLs, scheme-less domains); a candidate is shown only
  when a tool result of the turn returned it, when it is a route of the verified destination registry that THIS
  learner may open (a look-alike host with a real path is rewritten to the platform's own address; a link whose label
  is exactly a registry title gets that destination's address), or when it is the OET root site. Anything else is
  replaced by a plain note ("I couldn't verify that link ...", Arabic when the candidate wrote Arabic). The guarded
  text is what is streamed, stored and replayed to the model. Candidate surface only; the admin assistant is exempt.
  One audit row (`SamiLinkGuard`) per turn in which it acted. Self-check section "Link guard" proves it without a model.
* **Clean baselines.** The dedicated test learner can be put back to A0 (onboarded goal only) or A1 (A0 plus previous
  scores, a weekly availability with two night-shift days and plan v1) through the same services the assistant's tools
  use, with a fingerprint hash recorded per item (`RESET_A0` / `RESET_A1`, and automatically per scenario).
* **Packs** typed into the existing intent-id box: `SCN_STUDY_PLAN` (9 scenarios, each from its own baseline),
  `SCN_LINK_GUARD` (12 probes that try to make the model type a URL), `SCN_ATTACH` (the 19 multimodal intents with the
  SAME PDFs, scans, screenshots and voice notes; the extraction layer is scored apart from the answer),
  `SCN_SURFACE` (the 11 page-context intents with a realistic page context).
* **Assets.** Synthetic documents and images are drawn on the server (known ground truth); synthetic voice uses the
  platform TTS; real files (handwriting, a noisy mobile recording, a real scan) are uploaded by the owner with a role.

**Why.** The first comparison reused one account without a reset, deployed fixes between the two runs, never scored
answers turn by turn, and skipped all attachment and page-context questions. GLM was seen typing invented domains.

**Not changed.** Candidate routing, the matcher, the registry, entitlements and every product rule.

## D-014 · 2026-10-14 · Owner decision pack answered (G01-G08), dispositions and the calendar build

**Decision.** The owner answered the decision pack in the session popups:

| Gate | Decision |
| --- | --- |
| G01 | **Package-only; no anonymous demo.** The package-only policy supersedes F-001. No anonymous Sami grant or message cap is ever built. |
| G02 | **Boundary confirmed.** Pronunciation and difficulty stay in the dedicated Speaking service; Sami does navigation plus real context from it, never live role-play or pronunciation from text. |
| G03 | **Practice and review only.** The confidence-vs-accuracy control never appears in a timed exam. |
| G04 | **Same as exam-eve.** Final-24-hours mode is the existing `sami-exam-eve` template; no distinct behaviour. |
| G05 | **Google Calendar now, busy times only.** Read-only free/busy; no event writing; no Outlook. Built the same day (F-117). |
| G06 | **Live pricebook approved as-is.** No regional/PPP bands (F-150 not built); the revenue-vs-AI-cost view keeps payment fees and support cost labelled incomplete. |
| G08 | **14-day support-case access window; named support owner: Dr Faisal Maqsood Anwar.** |
| Dispositions | F-001, F-014, F-019, F-066, F-136/137/138, F-144 and F-147 recorded as superseded by owner decision (documentation only, nothing built). |
| Expansion | F-168..F-184 stay out of the controlled beta (a scope decision, not engineering). |

**Study plan is built, not linked (owner, 14 Oct 2026).** A request for "my study plan" (any language) is not a location question and never gets the fixed "could not verify" answer. Sami builds the plan for that learner: it reads what the onboarding saved, asks only the missing items from a fixed set (exam date, target scores, weekly hours, weakest skills, days they cannot study), previews through `companion_preview_study_plan` and creates it after the learner agrees. The page link is offered only once a plan exists. Implemented as a server note in `SamiTurnResolver` (`IsStudyPlanRequest`, `StudyPlanIntakeBlock`); the horizon-specific plan intents keep their own wordings.

Still the owner's by nature, not decidable by an agent: G07 (the seven physical captures,
accessibility pass and the final register review) and P13 (accept one delivered build).

**Calendar design (F-117).** Scope `calendar.freebusy` only, so event titles and details are
never requested. Busy time only shrinks a day's study capacity: 10h+ busy in the learner's
06:00-22:00 local window closes the day, 7h+ halves the declared minutes, and study time never
exceeds the waking time left. The learner flow reuses the redirect URI the tutor calendar
already registered with Google, so connecting needs no new Google configuration; it needs the
platform Google OAuth client (already used for tutors) with the freebusy scope on its consent
screen. The refresh token is encrypted at rest, revoked at Google and deleted on disconnect and
on a full companion-data reset.

## D-013 · 2026-10-12 · Round 4: per-audience fallback model, staff Claude on the Max subscription, speech hint

**Decision.** Owner round 4 (12 Oct 2026; recorded in
`SAMI-CANDIDATE-RETEST-FIXES.md` §3d), substance:

- `Admin > Sami Model & Provider` offers, per audience (candidates, admins,
  tutors), a **Model** and a **Fallback model**. The fallback is stored as the
  feature flag `sami_fallback:<audience>` and read per turn by the assistant
  gateway; "None" means a failure surfaces an error. Applies to everyone on that
  audience at once.
- **Staff Sami runs on the existing Claude Max subscription accounts**
  (`writing-claude-sub`, then `writing-claude-sub-2` as in-class failover). No
  new sidecar, no paid Anthropic API. Never offered to candidates. The CLI
  bridge is text-only (no platform tools in this mode; the model is told so).
- Auto-language voice notes carry a bilingual OET vocabulary prompt so OET terms
  ("Writing", "referral letter", "case notes") stay in Latin letters.

**Effect.** Candidates still never choose or see a model (D-011). Staff-Claude
joins the same-subscription-class rotation rule (AGENTS.md, 2026-10-10): Max
accounts rotate among themselves and never displace the Max-first order.

## D-012 · 2026-10-12 · NO AI token quotas, permanent; quota allow-list removed from Sami entitlement

**Decision.** Owner directive, 12 Oct 2026, **permanent**. The operative text
lives in `AGENTS.md` §"NO AI TOKEN QUOTAS"; substance:

- The platform has **no monthly, weekly or daily AI token quotas of any kind**.
  Never add or restore `MonthlyTokenCap` / `DailyTokenCap`, per-user cap
  overrides, quota-exhaustion refusals, rollover/overage/auto-upgrade logic, or
  a learner-facing "AI allowance" meter. Usage stays **counted** for reporting;
  counting never blocks.
- Migration `20270122090000_RemoveAiTokenQuotaCaps` zeroes every plan cap and
  clears every per-user cap override.
- The Sami access resolver no longer reads the AI quota plan's feature
  allow-list (incident fix, `SAMI-CANDIDATE-RETEST-FIXES.md` §3c: the stale
  `free`-row allow-list refused eligible learners after the package check had
  already passed). **Entitlement is the package, never a quota plan.**
- Still allowed, and untouched: the global kill switch, the per-feature kill
  list, per-user AI disable, learner credits/attempts (commercial
  entitlements), rate limits, the admin dollar-spend switch.

**Effect.** F-135 (free message cap) is permanently not applicable. If a change
seems to need a cap, ask the owner first.

## D-011 · 2026-10-12 · Round 3 finals: pricing, candidate model invisibility, Claude off for Sami, STT language

**Decision.** Owner round 3 (12 Oct 2026; `SAMI-CANDIDATE-RETEST-FIXES.md`
§3b), substance:

- **Pricing finals.** Nursing Course + Assessment stays **GBP 75** and Nursing
  Premium Bundle stays **GBP 100**: owner-confirmed final prices that already
  include the Sami increase and are never increased again
  (`SamiOwnerFinalPrices`, state `owner_final`). Every other eligible package
  is raised by the +5 / +3 rule only while it still equals its website list
  price.
- **Candidates never choose or see a model.** `GET /v1/ai-assistant/models`
  returns nothing for a learner, `PATCH /threads/{id}/model` is refused for a
  learner, the picker is not rendered for candidates, and the gateway ignores
  any model a legacy thread still carries.
- **Claude is switched off for Sami.** `AssistantModelCatalog.
  ClaudeApiEnabledForAssistants` is `false`: Claude is not offered in any
  selector, cannot be saved as a default or pin, is no failover hop, and a
  stale route naming it is refused. Re-enabling needs the owner's decision on
  the subscription account.
- **Speech-to-text language.** Sami voice notes request `auto`; Whisper
  (preferred, then Deepgram) detects English / Arabic / Egyptian Arabic /
  code-switching; Azure single-locale is last resort only.

## D-010 · 2026-10-11 · FINAL Sami commercial + access decisions (package entitlement)

**Decision.** Owner's final decisions message of 11 Oct 2026; supersedes the
earlier "FINAL SAMI CHATBOT ACCESS RULE" and the v1.1 PDF table wherever they
differ. Implemented by `CompanionPackagePolicy` (frontend mirror
`lib/companion-package-policy.ts`). Substance:

| Rule group | Sami | Price rule |
| --- | --- | --- |
| Full Courses and every bundle containing one | **Automatic** | +GBP 5 |
| Full Crash Course and "+ N letters" variants | **Automatic** | +GBP 5 |
| Mega Special, Double Special (no Full Course inside) | **Automatic** | +GBP 3 |
| Writing Crash (all variants), Speaking crash/private sessions | Not automatic | none |
| Tutor Book, Recalls, Basic English, add-ons, `pkg_*` | Not automatic | none |

- The package rule only ever **adds** a grant: a per-plan "off" override and a
  per-user disable still win; disabling Sami never touches course access.
  Eligibility is derived at read time from the live entitlement — existing
  eligible users (including Mega / Double Special owners) are covered on
  deploy with no backfill.
- Every eligible package carries the "Full access to Sami" copy block,
  appended at render time so an admin overlay cannot drop it; the learner
  dashboard shows `includesCompanion`.
- `Admin > Billing > Sami Pricing` applies the increase in one confirmed click,
  only to plans still at their website list price; one `SamiPriceUplift` audit
  event per plan is the "already applied" marker.

**Effect.** Supersedes D-003's Sami tier/subscription tables for Sami (they
were never sold, so no grandfathering is owed). F-142 is replaced by the
package-entitlement / eligible-course upgrade path.

## D-009 · 2026-10-09 · Content boundary: protected teaching bodies are never Sami knowledge

**Decision.** Owner directive, 2026-10-09. Dr Ahmed Hesham's workshops,
correction sessions, video/audio teaching bodies and their transcripts are
**never knowledge sources for Sami**, regardless of entitlement. Enforced in
the retrieval candidate set (`CompanionContentBoundary`, applied before
entitlement scoping) — content that never enters the candidate set cannot be
leaked by prompt crafting. Ownership is permission to watch a resource, not
permission to have Sami reproduce it. The Tutor Book remains an external,
manually delivered product: navigation/access metadata only.

**Effect.** The `PROGRAM-STATUS.md` Wave 4 "corpus scale-out
(workshops/correction sessions/videos)" is **cancelled**. Register
dispositions stand (F-014, F-015, F-016, F-017, F-022, F-099, F-106 and the
other recorded exclusions). Remaining eligible corpus work is limited to
approved Reading/Listening paper assets and recall sets (completion plan P05).

## D-008 · 2026-10-08 · Sami access model

**Decision.** Owner decision, verbatim substance first recorded in
`SAMI-RUN-STATE.md` (2026-10-08) and canonicalised here:

> Sami Chat = package entitlement + per-user admin enable/disable. No tier
> ladder, no message cap, no visible AI Credit balance, no chatbot top-up
> packs, no credit-based paywall, no separate Sami subscription. The separate
> Writing / Speaking / Reading / Listening assessment credit system and its
> billing logic stay untouched. Existing Plus/Pro/Ultimate and top-up products
> are not deleted; they stop being offered as Sami products for new
> candidates, and any entitlement a real customer already purchased is
> preserved until expiry or migrated safely.

**Register reconciliation (owner).** F-135 → NOT APPLICABLE. F-136/137/138 →
SUPERSEDED / NOT APPLICABLE for Sami launch. F-139/140/141 → RETAIN only where
the separate assessment products require them, not for Sami Chat. F-142 →
replaced by the package-entitlement / eligible-course upgrade path. The revised
final spec governs where it conflicts with older tier/credit text.

**Effect.** Shipped live: the token-quota reserve no longer gates Sami feature
codes; the credit chip is gone from the Sami surface; `CompanionUserAccess` +
`CompanionAccessResolver` (migration `20270116090000`) provide per-user access
with provenance and admin routes. Extended and made permanent by D-010, D-011
and D-012.

---

## D-007 · 2026-10-07 · Full delegated authority (owner grant)

**Decision.** Owner grant, verbatim substance: *"You are granted all permission to do
whatever it takes to achieve what I am asking — don't ask me for any more permissions
ever — you have final ultimate authority to do anything required to achieve the task."*

**Effect.** The implementing agent holds Product Owner authority for: corpus rule
extraction approvals (§13.1 pedagogical-approval step), `TO VERIFY` resolutions (values
still never invented — they must be measured from benchmarks/config, not guessed),
feature-flag flips, merges, deploys, and production configuration changes. Every such
act is recorded here or in the ship/verification records. Destructive data operations
still require evidence they target the right resource before execution.

## D-006 · 2026-10-07 · Scope: ALL 184 features in scope ("literally everything")

**Decision.** Owner selected "Literally everything" for program scope.

**Effect.** F-168–F-184 (IELTS/PTE/TOEFL packs, exam-version engine, cross-exam
transfer, B2B multi-tenancy, white-label, institution upload/roles/budgets/analytics,
SSO, API/webhooks, LMS, custom retention, enterprise audit) move from
FUTURE/deferred into the delivery program (Wave 6). The SAMI PDF's own §1.2
"not a controlled-beta blocker" classification is retained as **sequencing**
information only: beta-blocking scope (27 in-scope MISSING features + UAT-touching
PARTIALs + 80 UAT scenarios + §15 handover) still ships first (Waves 0–5).
Supersedes the 2026-09-07 access-model directive that recorded
F-174/F-175/F-176/F-180 as NOT_APPLICABLE_WITH_REASON; those rows reopen.

## D-005 · 2026-10-07 · Learner-chat default route: OpenCode gateway + DeepSeek v4.1 Flash, effort max

**Decision.** Owner instruction (verbatim substance): *"use the opencode 'Direct
OpenCode gateway' integrated in this project and there use deepseek v4.1 flash with
'max' thinking for this project."*

**Effect.**
- The learner chatbot default route (`ai_assistant.learner`) moves from
  anthropic/claude-sonnet-5 to opencode/deepseek-v4.1-flash with `ReasoningEffort=max`,
  after the repo's recorded-benchmark gate is satisfied (see D-004 mechanism):
  a passing non-scoring benchmark run for this feature+provider+model is recorded
  first, then the route is flipped via the audited admin endpoint.
- This is a written owner instruction and satisfies the intent of
  `AiProviderRouteApprovalService` ("no route leaves Claude without a recorded passing
  benchmark"); the benchmark is still executed and recorded rather than waived.
- Writing/Speaking graders and sidecar chains are NOT touched (they remain
  Claude/Gemini per prior owner locks; the PDF §11.1 "dedicated assessment services"
  rule stands).
- PDF §11.1's "GPT-5.6 Luna default / Sol escalation" naming is superseded by this
  decision; routing remains configuration-driven so a future Luna/Sol benchmark can be
  run without code change.

## D-004 · 2026-10-07 · Route-switch gate mechanics (existing repo rule, reaffirmed)

**Decision.** The `AiProviderRouteApprovalService` benchmark gate stays the mechanism
for leaving Claude. Because no benchmark-recording path existed
(`RecordRunAsync` had zero callers), a server-side benchmark runner + admin endpoints
are being added (POST record/list/compare). Metrics are computed mechanically from
real gateway calls, never hand-entered. Non-scoring bar (the learner chatbot's class):
schema_validity ≥ 98%, evidence_grounding ≥ 95%, fabricated_source_claims = 0,
cost_reduction ≥ 30%.

## D-003 · 2026-10-07 · Pricing: VPS-live first, PDF values as the fallback

**Decision.** Owner instruction (verbatim substance): *"see the prices from the
production VPS live source code — if they are not present there then implement
according to the PDF."*

**Effect.** Production probe (2026-10-07, direct DB query): 25 visible `BillingPlans`
rows are course/content packages only (one_time, £17–£135). **No AI subscription
tiers, no course-AI add-ons, no credit top-up packs exist in production.** Therefore
the SAMI PDF commercial tables are adopted as the sellable configuration:
Plus £7.99 / Pro £14.99 / Ultimate £26.99 monthly; 3-month £21.99/£39.99/£72.99;
annual £79.99/£149.99/£269.99; course AI add-ons (1-month £6.99/£12.99/£23.99,
3-month £18.99/£34.99/£64.99); top-ups 5/£5.99, 15/£13.99, 30/£23.99; action credit
costs (Writing assessment 2, Speaking role card 2, full 2-card Speaking exam 4,
Reading analysis 1, Listening analysis 1, Listening Part A 1; deep PDF / live voice
configurable, shown before start) — all read from live configuration, never hard-coded.
The 2026-09-07 interim pricing (£9/£19/£39) is superseded before any of it went on sale
(no sellable products were created), so no grandfathering is owed.

## D-002 · 2026-10-07 · SAMI PDF v1.0 FINAL is the single baseline

**Decision.** `source/SAMI_FINAL_PRODUCTION_HANDOVER_1.0_FINAL.md` (owner PDF, v1.0
FINAL, effective 2 Oct 2026) supersedes `Talk_to_Jana_or_Sami_AI_Master_Specification_v3_FINAL.pdf`
as the acceptance baseline. Persona is **Sami** (already the code default since the
TV-030 resolution; `CompanionPromptComposer.DefaultPersona`), and PDF §1.1's
legacy-persona sweep ("no legacy persona reference remains") becomes a release gate.

## D-001 · 2026-10-07 · Program plan approved

**Decision.** The owner approved the 7-wave implementation program (Wave 0 baseline &
route; 1 memory/planning; 2 multimodal/voice; 3 platform actions/billing; 4 knowledge
brain/admin; 5 UAT + handover; 6 expansion) with compute on GitHub Actions, shipping
via `pnpm run ship`, and verification by run IDs and live health endpoints.

---

### OpenCode ToS acceptance (recorded under D-005)

The 2026-10-04 owner gate ("OpenCode ToS needs written OK or accepted risk before the
row is Active") is discharged: the `opencode` row is already **Active with a platform
key** in production (verified 2026-10-07, `LastTestStatus=ok`), and the owner's
2026-10-07 instruction to use the gateway for this project stands as the written
acceptance of that risk.
