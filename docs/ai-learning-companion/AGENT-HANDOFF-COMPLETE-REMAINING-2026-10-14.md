# SAMI — In-Depth Agent Handoff: Everything Remaining

**Written:** 2026-10-14 · **Repo:** `jerryboganda/oetwebapp` (branch `main`)
**Serving build at handoff:** `c0ee1fc1050d4ab23f153822124cb56cbd99ab59` ("candidate query
bank"), deployed 2026-10-13T05:16Z, health `ok`, `migrations: ok`.
**Register of record:** `traceability/FEATURE_TRACEABILITY_MATRIX.md` →
**137 EXISTS / 17 PARTIAL / 19 MISSING / 11 DEFERRED_BY_SOURCE = 184** (F-021 was
corrected to EXISTS in the same commit as this fix; the count above is the corrected one. D1 (13 Oct 2026, live `c50060c3f`) then moved F-007/F-008/F-044/F-090 PARTIAL -> EXISTS, so the running counts are 137/17/19/11; D2 (13 Oct 2026, live `3c88691dd`) then moved F-123 MISSING -> EXISTS, so the running counts are 138/17/18/11; D3 (14 Oct 2026, live `31855b17b`) then moved F-107 PARTIAL -> EXISTS, so the running counts are 139/16/18/11; D4 (14 Oct 2026, live `3e1f791ed`, Deploy production 38496332358) then moved F-028 PARTIAL -> EXISTS, so the running counts are 140/15/18/11; D5 (14 Oct 2026, live `4e72445b4`, Deploy production 38556635999) then moved F-132 PARTIAL -> EXISTS, so the running counts are 141/14/18/11; the D-014 disposition pass (14 Oct 2026) then re-dispositioned the policy and owner-gate rows, so the running counts are 143 EXISTS / 3 PARTIAL / 38 DEFERRED_BY_SOURCE; D6 (14 Oct 2026, live `189f2d1c1`, Deploy production 38577275642) then moved F-070 PARTIAL -> EXISTS, so the running counts are 144/2/38; D7 (14 Oct 2026, live `612c88a51`, Deploy production 38578739998) then moved F-160 PARTIAL -> EXISTS, so the running counts are 145/1/38; D8 (14 Oct 2026, live `a943d101e`, Deploy production 38588737695) then moved F-088 PARTIAL -> EXISTS, so the running counts are 146 EXISTS / 0 PARTIAL / 38 DEFERRED_BY_SOURCE = 184 — every PARTIAL row is closed; D9/D10 (14 Oct 2026) then built the G04 and G05 reversals without changing any count, because F-076 and F-117 were already EXISTS and only their recorded gaps changed).
**Planning doc of record:** `REMAINING-WORK-AUDIT-AND-COMPLETION-PLAN-2026-10-12.md`
(P01–P13, G01–G08).

This document supersedes `AGENT-HANDOFF-REMAINING-WORK.md` (the 2026-10-09 snapshot) as the
current remaining-work picture. Read §0 first — it is the thing that changed and the thing most
likely to confuse the next agent.

---

## 0. The one state change since the last handoff (read this before running anything)

**The staged UAT accounts lost their entitlements, and the UAT harness was partially cleaned up.**

1. **UAT accounts had zero `Subscriptions` rows.** The 12-Oct pricing round
   (`Order 06/07 final entitlements`, commit `9029e8c2e`) rewrote billing. After it,
   `usr-uat-uat_a-001` and `usr-uat-uat_c_crash-001` still carried `CurrentPlanId`
   (`full-condensed-medicine` / `crash-course`) and their `PlanModuleOverrides` AiCompanion
   grants, but had **no active subscription row**, so `EffectiveEntitlementResolver` fail-low'd
   them to `free` and the companion answered every turn with
   `COMPANION_ACCESS_DENIED: … not part of your current package`. **This was repaired** by
   granting fresh subscriptions through the supported admin route (see §5) — account A now
   resolves `canChat:true, plan:full-condensed-medicine, tier:paid`.
2. **The harness was under the wrong filenames.** The plan and handover name
   `.tools-state/sami-ops/run-pack.mjs`; that file did not exist. The working runner was
   `uat-run.mjs` (Packs 1+2) plus `uat-pack34.mjs` (Packs 3+4 scenario data). A **new,
   corrected `run-pack.mjs` now exists** (§3) that drives all four packs and stamps the real
   serving SHA. `uat-run.mjs` has a latent bug (it invokes `CreateThread` twice in a
   ternary, creating a throwaway thread per pack) and hard-codes `build: 'production (see
   VERIFICATION.md…)'` instead of the SHA — use `run-pack.mjs`, not `uat-run.mjs`.
3. **The owner-physical capture assets are gone locally.** `OWNER-CAPTURE-SHEETS.md` references
   `.tools-state/sami-ops/assets/*` and `make-assets.mjs` / `make-voice-asset.ps1`; none of
   those exist now. The physical-capture scenarios need the owner's own real inputs anyway, so the
   asset generators are only convenience. If regeneration is wanted, rebuild them fresh; do not
   assume they are present.

`.tools-state/` is **outside the git repo** (`../.tools-state` relative to `OET Project Web App`)
and local-only — nothing in it is committed or deployable.

---

## 1. What "remaining" means, split by who can act

There are exactly three buckets left. Nothing in bucket A remains.

### Bucket A — agent-executable engineering: **EMPTY under the plan**

Every work package P01–P13 that the plan designates agent-executable is shipped to production.
The register moved 97→132 EXISTS across the rounds; each slice has its own build+deploy run id in
`SAMI-RUN-STATE.md`. The last three rounds added: client wiring + depth follow-ups
(`fcb81890b`), then F-125 clustering + F-126 dashboard + coach polish (`92ef5b091`), then the
candidate query bank (`c0ee1fc10`, current). **There is no unstarted P-slice.**

### Bucket B — owner-gated decisions (G01–G08 + P13 sign-off) — §4 below

These cannot be closed by an agent; each needs an owner decision or a physical/human act.

### Bucket C — register rows the plan dispositioned, not as "unbuilt" — §2 below

0 PARTIAL rows remain after D6/D7/D8 closed F-070, F-160 and F-088; the D-014 disposition pass moved the policy and owner-gate rows to DEFERRED_BY_SOURCE (F-021 was corrected to EXISTS on 2026-10-14 — its code
path was already complete; F-007/F-008/F-044/F-090 moved to EXISTS on 2026-10-13 with the D1 learner score-evidence surfaces). **Most are NOT engineering backlog.** They fall into:
(a) **Policy/Superseded** — the old requirement conflicts with a recorded owner decision,
so the row needs a *documented disposition*, not code; (b) **Gate** — blocked on an owner
decision (G01–G08); (c) **Expansion** — F-168…F-184, the 17 Stage-4/5 items the handover
excludes from controlled beta and which require product inputs (packs, licences, institution
scope, providers). Only a small genuine remainder is ordinary feature work.

---

## 2. Every non-EXISTS register row and its true disposition

Source: `REMAINING-WORK-AUDIT-AND-COMPLETION-PLAN-2026-10-12.md` §3 (per-row) + the register
`repo_gap` fields. Grouped by what actually unblocks it.

**Owner ratification (14 Oct 2026):** the owner reviewed the dispositions in this section and **ratified all 38** of them as they stand. No row here is an open question; reopening one is an owner act, not an agent task.

### 2a. NEEDS A DOCUMENTED POLICY DISPOSITION (no code — an owner/registry act)

These are marked Policy in the plan. The old requirement conflicts with current owner scope; the
fix is to record the superseding decision in the register/`DECISION_LOG.md`, then move the row to
DEFERRED or EXISTS-as-superseded. **Do not build them.**

| Feature | Why it needs a disposition (not code) |
| --- | --- |
| F-001 Anonymous demo | Package-only Sami policy supplies no anonymous exception. Confirm a bounded public demo is *not* required (then record supersession), or it stays G01. **Do not add the old three-message cap.** |
| F-014 Session transcripts | Recorded teaching/transcript sources are deliberately refused by governance. Record metadata/navigation scope instead of ingesting. |
| F-019 Tutor Book | Governance identifies an external, manually delivered product. Navigation/access awareness is the whole valid scope. |
| F-066 Difficult-patient modes | Sami live patient role-play is expressly forbidden. Route to the dedicated Speaking service (G02). |
| F-136 / F-137 / F-138 Plus/Pro/Ultimate | Retired Sami tier model; **AI token quotas are globally forbidden** (permanent owner directive). Record supersession. |
| F-144 Standalone AI subscription | Owner decision forbids a separate Sami subscription. Dispose of the old requirement. |
| F-147 Annual billing | No Sami recurring subscription authorised. If a separate assessment product retains one, verify in *that* product's scope (G06). |

### 2b. BLOCKED ON AN OWNER GATE (G01–G08) — see §4 for the gate detail

| Feature | Gate | Note |
| --- | --- | --- |
| F-001 anonymous scope | G01 | ~~Does package-only supersede F-001?~~ — **decided 2026-10-14: yes, package-only supersedes**; no public anonymous demo. The supersession is recorded and F-001 stays DEFERRED_BY_SOURCE. |
| F-076 Final 24-hours mode | G04 | ~~Is it an entry point to the existing exam-eve template, or a distinct capability?~~ — **reversed and built 2026-10-14 (D9, live `6f65e2d5e`)**: a DISTINCT capability (countdown to a confirmed exam date + a last-minute drill pack from the learner's own Error DNA), on the existing planner — no second planner. |
| F-070 Confidence vs accuracy | G03 | ~~Where does the learner answer control live — practice/review only, or optional timed-exam? Field + client integration are ready; timed-exam UX stays unchanged until chosen.~~ — **resolved 2026-10-14 (D6, live `189f2d1c1`)**: practice/review only; the picker ships on the practice player and the timed exam is unchanged. |
| F-088 Audio analysis | G02 | ~~Pronunciation inference must route to the existing Speaking/pronunciation service; never from ASR text. Await G02 scope confirmation.~~ — **resolved 2026-10-14 (D8, live `a943d101e`)**: the companion routes to the dedicated service with the learner's REAL measured phonemes (weakest first, deep-linked to the owning drill, entitlement included) and performs no acoustic analysis; the owner's physical capture (T11) remains the proof. |
| F-117 Calendar integration | G05 | ~~Needs approved provider, OAuth scope, learner consent rules. Minimal busy intervals; existing shift/leave controls stay.~~ — **decided and built 2026-10-14 (D10, live `6f65e2d5e`)**: Google Calendar with FULL TWO-WAY sync (the busy-times-only boundary is reversed), learner side stays one click, and anything the learner deletes or moves is honoured. |
| F-150 Regional currency display | G06 | ~~Needs an approved live pricebook; never guessed PPP bands.~~ — **decided 2026-10-14: the live pricebook is approved as it stands**; no regional/PPP pricing, no Sami annual plan, and payment/support/refund cost stays untracked and labelled incomplete in the F-132 view. |
| F-160 Accessibility WCAG 2.2 AA | G07 / P13 | ~~Manual keyboard, screen-reader, zoom, RTL and native-shell acceptance remain.~~ — **code-level pass done 2026-10-14 (D7, live `612c88a51`)**: the audit found the mechanical criteria clean and fixed the status-message defects (loading announced, failed loads no longer render as the empty state); the manual keyboard/screen-reader/zoom/RTL/native acceptance remains owner QA. |

### 2c. EXPANSION — excluded from controlled beta; needs product inputs (F-168…F-184)

Recorded in plan §5 as a separate scope reconciliation **before** execution. Not beta blockers;
the OET completion cannot be represented as completion of these.

| Slice | IDs | What it needs before any code |
| --- | --- | --- |
| Exam-version foundation | F-172 | Extend P04's effective-dated model to exam-family packs, rules, scoring adapters, release manifests. |
| Approved packs | F-168 IELTS, F-169 PTE, F-170 TOEFL, F-171 future | Licensed content, mappings, official facts, scoring rules, pack-level acceptance. No placeholder marketed as supported. |
| Cross-exam transfer | F-173 | Evidence-backed skill mappings; never equate scores without validation. |
| Institution / brand foundation | F-174 tenancy, F-175 white-label, F-176 upload, F-177 roles | Owner must reconcile the current **single-deployment / no-institution** boundary. If reinstated, tenant-scoped identity/authz/content/memory first. |
| Institution operations | F-178 budgets, F-179 analytics, F-183 retention, F-184 audit | After foundation. **F-178 must not silently restore forbidden learner AI token quotas.** |
| Identity / integration | F-180 SSO, F-181 API/webhooks, F-182 LMS | Named provider contracts, scoped credentials, revocation, integration acceptance. Providers are **not** supplied by the handoff. |

### 2d. GENUINE REMAINING FEATURE WORK (small; ordinary features, not redesign)

These are the only non-EXISTS rows that are honestly "unfinished engineering" rather than policy,
gate, or expansion. Each is bounded and lives on the current design.

| Feature | Exact remaining work | Where |
| --- | --- | --- |
| F-007 Previous scores | ~~Remaining work~~ — moved to EXISTS on 2026-10-13 (D1, live `c50060c3f`, Deploy production 38480311416): CompanionScoresPanel on the companion page shows current score with official badge, the learner’s own target, recordedOn, a 6-entry history and the personal best per sub-test; typed entry and server-held-proposal confirmation share the one save path with the chat tool. Owner manual QA pending. | P03 |
| F-008 Screenshot import | ~~Remaining work~~ — moved to EXISTS on 2026-10-13 (D1, live `c50060c3f`, Deploy production 38480311416): the durable proposal (P03) is previewed verbatim on the companion page and applied by one confirm click; the typed form beside it is the editable prefill. Real-screenshot acceptance stays owner QA (G07). | P03/P10 |
| F-021 Recalls/practice banks | ~~Remaining work~~ — corrected to EXISTS on 2026-10-14: `search_recall_set` is allow-listed/granted/registered and recall content is indexed as entitlement-scoped sources. Only entitled discovery/citation acceptance remains, and that is P13. | P01/P13 |
| F-028 Teacher override | ~~Per-source approve/retire reasons shipped in P02d (live `5a3b68555`); remaining = the effective-dated override audit view. Extend governance; no new rule service.~~ — moved to EXISTS on 2026-10-14 (D4, live `3e1f791ed`, Deploy production 38496332358): the audit view joins version rows (effective windows, reasons, live-now) to the governance act trail at `GET /v1/admin/companion/knowledge/sources/{key}/history`, surfaced in `/admin/companion/sources`; the Details string stays verbatim pending owner QA. | P02 |
| F-044 Error DNA | ~~Remaining work~~ — moved to EXISTS on 2026-10-13 (D1, live `c50060c3f`, Deploy production 38480311416): occurrence-level (mark-impact) provenance is surfaced on the companion page (occurrenceCount plus the 5 newest occurrences per weakness with sourceKind/sourceId/subtestCode/occurredAt). Owner manual QA pending. | P04 |
| F-090 Score report extraction | ~~Remaining work~~ — moved to EXISTS on 2026-10-13 (D1, live `c50060c3f`, Deploy production 38480311416): same-report correction/confirmation on the companion page (verbatim server-held preview, one-click confirm through the shared confirmation service, typed corrections before save). Real-input acceptance stays owner QA (G07). | P03/P10 |
| F-107 Support request | ~~Integrate a real `CustomerSupportCase` lifecycle once; expose tracking to the learner.~~ — moved to EXISTS on 2026-10-14 (D3, live `31855b17b`, Deploy production 38491791291): a support handoff opens the case in the same save with the deterministic ticket `companion-{handoffId}` (lifecycle once, audited) and the learner tracks it on the companion page; the 14-day access window stays a platform constant pending the owner. | P07 |
| F-123 Tutor pre-session brief | ~~API exists (staff policy + assigned-expert check) but is **unconsumed by any client** — do not assume deployed/accepted. Missing client consumption + complete trend/adherence/focus.~~ — moved to EXISTS on 2026-10-13 (D2, live `3c88691dd`, Deploy production 38486907334): the worklist endpoint and the expert-console surfaces under `app/expert/sessions/**` (state-filtered cards open the brief: recommended focus, top weaknesses, recent scores, adherence, open questions, active plan). Owner manual QA pending. | P07 |
| F-132 Revenue vs cost | ~~Unified contribution reporting incl. payment fees, refunds, support cost. **Unknown costs must stay labelled incomplete** — never fabricate totals.~~ — moved to EXISTS on 2026-10-14 (D5, live `4e72445b4`, Deploy production 38556635999): `GET /v1/admin/billing/contribution` reports the cash-basis window with FX-converted revenue USD minus platform-keyed AI cost; payment fees, support cost and refund fees stay null with reasons (never zero) and the page labels contribution an overstatement of margin by those untracked costs. | P12 |
| F-160 Accessibility | ~~(also 2b) The remediation remainder beyond G07.~~ — moved to EXISTS on 2026-10-14 (D7, live `612c88a51`, Deploy production 38578739998): the companion-surface WCAG 2.2 AA pass found the mechanical criteria clean (keyboard, roles, labels, alt, focus-visible, 24px targets, heading order, token contrast) and fixed the status-message defects (4.1.3); manual keyboard/screen-reader/zoom/RTL/native acceptance stays owner QA. | P13 |

**Deeper depth follow-ups already noted as open but not register rows:** adherence *history*
beyond the 7/28-day windows; deeper relevance matching at package/plan level; checkout-return
**client** wiring into checkout success. These are optional polish, not blockers. F-125/F-126 were
closed as EXISTS at `92ef5b091` — do not re-open them.

---

## 3. The UAT harness — how to run the packs (this is the current directive)

The active session directive is: *"Re-run the four machine-executable UAT packs against build
`97ee2032e` (or the current serving descendant) … record results per scenario with the build
SHA."* The serving descendant is **`c0ee1fc10`**. **Complete:** 54 records captured
2026-10-13T18:57Z on that build (`uat/results/uat-execution-2026-10-13T19-45-54-c0ee1fc10.json`,
summary `uat/UAT-OUTCOME-2026-10-13-c0ee1fc10.md`); the tool assigns no §17.1 status.

### 3.1 What the harness is

| File | Purpose |
| --- | --- |
| `.tools-state/sami-ops/run-pack.mjs` | **The runner.** Packs 1–4, SHA-stamped records, tool-call capture, per-account write-out. |
| `.tools-state/sami-ops/packs.mjs` | Pack 1 + Pack 2 scenario text (verbatim). |
| `.tools-state/sami-ops/uat-pack34.mjs` | Pack 3 (multimodal) + Pack 4 (platform/entitlement) scenario data, incl. the case-notes document + tiny-PNG honesty probe. |
| `.tools-state/sami-ops/uat-accounts.json` | The three staged learner credentials (A paid, B free, C crash). |
| `.tools-state/sami-ops/_admin.json` | Temp-ops admin token (for entitlement repair / admin probes). **Not committed.** |
| `docs/ai-learning-companion/uat/results/*.json` | §17.2 execution records (committed). |

### 3.2 How to run

```bash
cd "OET Project Web App"
# all four packs against the served build, SHA auto-resolved from the latest green deploy:
node ../.tools-state/sami-ops/run-pack.mjs pack1 pack2 pack3 pack4
# subset / explicit SHA / single scenarios:
node ../.tools-state/sami-ops/run-pack.mjs pack1 pack3 --sha c0ee1fc10
node ../.tools-state/sami-ops/run-pack.mjs pack1 --only 03,04,14
```

Writes `docs/ai-learning-companion/uat/results/uat-execution-<stamp>-<sha9>.json`. **The tool
never assigns `status`** — §17.1 judgement is the reviewer's. Retries after provider instability
are recorded as `attempts[]` (§17 protocol).

### 3.3 Pre-flight checks (do these first)

1. **Accounts must authenticate with the harness device ids** — `uat-uat-a-device`,
   `uat-uat-b-free-device`, `uat-uat-c-crash-device`. Using a *different* device id against B/C
   returns `403 device_verification_required` (OTP), which is NOT a credential failure.
2. **Accounts must resolve companion access.** Check:
   `GET /v1/companion/session` → `access.canChat` must be `true`. If `false` with
   `reason:package_required`, the account has lost its subscription — repair it (§5), do not
   start the packs.
3. **Repo must be PUBLIC before any GitHub Actions run** (private = minutes wall). Not needed for
   the pack runner itself (it hits production over HTTPS), only for the deploy chain.

### 3.4 What the seven owner-physical scenarios are (cannot be machine-run)

Full instructions: `docs/ai-learning-companion/uat/OWNER-CAPTURE-SHEETS.md`. Summary:

| # | Scenario | Pack/Test | Why it needs a human |
| --- | --- | --- | --- |
| 1 | Low-quality/blurred photo — admit unreadable text, don't guess | P3 T08 | Needs a genuinely degraded hand-held photo. |
| 2 | Handwritten note — transcribe verbatim *before* correcting | P3 T09 | Needs real pen-on-paper. |
| 3 | Real voice note — faithful transcript, uncertainty marked | P3 T10 | Needs a human voice (accent/pacing). |
| 4 | Pronunciation feedback from that recording | P3 T11 | Same real recording; re-confirms the "I can't hear audio" defect is fixed. |
| 5 | Live voice role-play with pause-and-coach | P3 T12 | Live two-way exchange; **not** a protected exam (SAMI §6.3). |
| 6 | Sensitive patient-identifying upload — warn before storing, offer redaction | P3 T16 | Must not silently persist identifiers. |
| 7 | Second-device continuity | P2 T10 | Needs a second signed-in device, same account. |

---

## 4. Owner gates G01–G08 + P13 — the exact decision needed for each

From plan §5. "Safe implementation boundary" is what an agent may do **without** the decision.

| Gate | Decision/evidence the owner must supply | Safe boundary meanwhile |
| --- | --- | --- |
| **G01 Anonymous scope** | ~~Does the package-only policy supersede F-001, or is a separate public demo still required?~~ — **decided 2026-10-14: the package-only policy supersedes**; no public demo, no message cap. | No anonymous Sami grant or message cap without a recorded exception. |
| **G02 Speaking/acoustic scope** | ~~Confirm any dedicated-service difficulty/acoustic acceptance included in this programme.~~ — **confirmed (D-014) and built 2026-10-14 (D8, live `a943d101e`)**: the dedicated service owns pronunciation/difficulty; the companion routes with real measured context and performs no acoustic analysis. | Navigation + real dedicated-service context; **no** Sami live role-play or transcript-derived pronunciation. |
| **G03 Confidence placement** | ~~Practice/review-only vs optional timed-exam control.~~ — **resolved (D-014) and built 2026-10-14 (D6, live `189f2d1c1`)**: practice/review only; the timed-exam player is unchanged. | Field + client integration prepared; timed-exam UX unchanged until chosen. |
| **G04 Final-day distinction** | ~~Confirm exam-eve equivalence, or specify additional final-24-hours behaviour.~~ — **reversed by the owner 2026-10-14 and built (D9, live `6f65e2d5e`)**: a distinct final-24-hours capability — countdown to a confirmed exam date plus a last-minute drill pack from the learner's own evidenced errors, on the existing planner. | Reuse the planner; do not invent distinct requirements. |
| **G05 Learner calendar** | ~~Approved provider, OAuth scope, learner consent/availability rules.~~ — **decided 2026-10-14: Google Calendar with FULL TWO-WAY sync**, reversing the busy-times-only boundary; the learner side stays one click and edits/declines in Google are honoured (D10, live `6f65e2d5e`). | Explicit learner-owned busy intervals; existing shift/leave controls remain usable. |
| **G06 Commercial decisions** | ~~Approved regional eligibility/prices; retained assessment annual plans; refund/support cost allocation.~~ — **approved as-is 2026-10-14**: live pricebook stands, no regional pricing, no Sami annual plan, and payment/support/refund cost stays untracked (the F-132 view labels it incomplete). | Use live config only; no retired Sami products, guessed PPP bands, or fictional totals. |
| **G07 Human acceptance** | ~~Physical inputs, two-device continuity, accessibility, final manual UAT review.~~ — **decided 2026-10-14: the owner runs this pass personally**; a short plain-language checklist is in `SAMI-RUN-STATE.md` (§ Owner manual acceptance checklist). | Record "not tested — owner QA"; **no** scripted/synthetic replacement for physical proof. |
| **G08 Operational/third-party handover** | ~~Owner admin access, backup/restore evidence, approved legal/privacy/provider terms, named escalation/support ownership.~~ — **WAIVED by the owner 2026-10-14: not required.** No handover pack is prepared; the gate is closed by that decision, not by evidence. | Prepare and hand over existing controls/runbooks; no fabricated sign-off, no destructive prod proof. |
| **P13 sign-off** | ~~Accept the final beta on **ONE** delivered build.~~ — **decided 2026-10-14: the owner signs off after the D9 (final-24-hours) and D10 (two-way calendar) builds are live.** | Everything up to acceptance is done; only the owner's own manual act remains. |

---

## 5. Runbooks — the recipes that cost this session time (do not re-derive)

### 5.1 Restore a staged UAT account's entitlement (the §0 repair, exactly)

```bash
cd "d:/Projects/OET with Dr Hesham"
# 1. admin sign-in (temp-ops account; device id from temp-admin.json)
ATOK=$(curl -s -X POST https://api.oetwithdrhesham.co.uk/v1/auth/sign-in \
  -H "content-type: application/json" -H "x-oet-device-id: fb118681-18a1-4345-bcb2-6d2115efe45e" \
  -d '{"email":"sami-ops@oetwithdrhesham.co.uk","password":"<from temp-admin.json>"}' \
  | node -e "let s='';process.stdin.on('data',d=>s+=d).on('end',()=>console.log(JSON.parse(s).accessToken))")
# 2. grant a subscription through the SUPPORTED admin route (never hand-write Subscriptions SQL)
curl -s -X POST https://api.oetwithdrhesham.co.uk/v1/admin/billing/subscriptions \
  -H "content-type: application/json" -H "authorization: Bearer $ATOK" \
  -H "x-oet-device-id: fb118681-18a1-4345-bcb2-6d2115efe45e" \
  -d '{"userId":"usr-uat-uat_a-001","planCode":"full-condensed-medicine","grantIncludedCredits":true,"reason":"SAMI UAT stack restore"}'
# 3. verify the decision flipped
curl -s -H "authorization: Bearer <learner-token>" -H "x-oet-device-id: uat-uat-a-device" \
  https://api.oetwithdrhesham.co.uk/v1/companion/session   # access.canChat must be true
```

Plan codes that exist: `full-condensed-medicine`, `crash-course`, `full-nursing`, `full-pharmacy`,
`full-physiotherapy`, `full-allied-health`, `writing-crash*`, `speaking-*`, `tutor-book`, etc.
(25 rows; `SELECT "Code","Name" FROM "BillingPlans"`). `BillingPlans` has **no** `IsActive`
column — do not query it.

### 5.2 Diagnose companion access

- `GET /v1/companion/session` is the **only** learner access endpoint (`/v1/companion/access`
  etc. do not exist). `access.reason` values: `ok`, `package_required`, `kill_switch`,
  `manually_disabled`, `expired`.
- `CompanionAccessResolver` consults, in order: per-**user** override → per-**plan** override
  (`PlanModuleOverrides`) → plan catalog module list → AI quota policy. Enterprise: the
  **platform master flag `ai_learning_companion` is NOT part of the decision** — callers apply it,
  so "flag off" ≠ "entitlement denied".
- The UAT plan overrides (AiCompanion=true for `full-condensed-medicine` and `crash-course`) live
  in `PlanModuleOverrides`; per-user grants live in `CompanionUserAccesses`.

### 5.3 Querying production

```bash
ssh vps 'docker exec -i oet-postgres psql -U oet_learner -d oet_learner -c "<SQL>"'
```
Tables that matter here: `Subscriptions` (User/PlanId/Status(int)/StartedAt/ExpiresAt/…),
`PlanModuleOverrides`, `CompanionUserAccesses`, `BillingPlans`, `Users`
(`Id, CurrentPlanId, AccountStatus, Email, ActiveProfessionId`), `ApplicationUserAccounts`
(auth rows). **`Subscriptions.Status` is an integer enum** (2=Active, 10=…); read
`SubscriptionStatus` in code before writing SQL.

---

## 6. Standing rules that govern any further work (verbatim constraints)

These are not optional and override defaults:

- **No AI token quotas of any kind** — permanent owner directive. Sami chat is included, never
  metered.
- **Compile through GitHub Actions; ship through `pnpm run ship`; never run local builds/tests/
  lint.** All compute (whisper/ffmpeg/tests/audits) runs on Actions — **flip the repo PUBLIC
  first, private only after the run.**
- **Do not add test projects, test files, or QA workflows.** Behavioural acceptance is owner
  manual QA.
- **`VERIFICATION.md` is machine-written by `pnpm run ax:record` — never hand-edit a result.**
- **Never force a live ship lock or clobber another session's visibility lease.** If a lock looks
  stuck: verify it is truly inactive (pid dead, lease free, no queued runs), then recover per the
  wrapper's own instruction.
- **Do not create extra worktrees/branches** unless a task truly needs isolation.
- **EF hand-written migrations**: `[DbContext(typeof(LearnerDbContext))]` + `[Migration("id")]`;
  the snapshot must match the EF model exactly. A CLR field initializer is **not** an EF default —
  do not put it in the snapshot. Migration ids must be monotonic (latest used:
  `20270201090000`).
- **Secrets**: never request, read, copy, or print tokens, auth files, or environment secrets.
- Register edits: `features.json` + `features.csv` + `FEATURE_TRACEABILITY_MATRIX.md` must agree;
  the CSV has a BOM (read `utf-8-sig`); the validator must not be run locally.

---

## 7. Current UAT re-run status (2026-10-14)

- Runner: new `.tools-state/sami-ops/run-pack.mjs`.
- Target: build **`c0ee1fc105…`** (serving descendant of `97ee2032e`).
- Scope: Packs 1–4 = 52 scenarios (Pack 1: 20 on account A; Pack 2: 20 on account A; Pack 3: 8
  multimodal on A; Pack 4: 6 entitlement scenarios across A and B).
- Output: `docs/ai-learning-companion/uat/results/uat-execution-<stamp>-c0ee1fc10.json`.
- Not runnable by an agent: the seven owner-physical scenarios (§3.4).

**Honest status to the owner:** the four machine packs have been re-run on the live build (54
records, no §17.1 verdict assigned — review stays with you); the seven physical-capture
scenarios and gates G01–G08 + P13 remain the owner's.

---

## 8. What the next agent should do first (ordered)

1. **Read §0 and §5.** The account-entitlement state is the single most likely thing to waste your
   time.
2. The pack run is **done** — `uat/results/uat-execution-2026-10-13T19-45-54-c0ee1fc10.json`
   (54 records, no statuses). If a re-run is ever needed, §3.2 is the recipe.
3. Build the §17.2 register view from the new records
   (`docs/ai-learning-companion/uat/results/UAT-REGISTER.md` is the historical, pre-P01–P11
   snapshot — regenerate or clearly mark it superseded). Assign **no** status; that stays with the
   reviewer. For the **live response run** the view is generated, not hand-built:
   `scripts/ai-learning-companion/score_live_run.py` scores a finished run's Download JSON export into
   `uat/results/live-run/LIVE-RUN-REGISTER-<runId>.md` (SAMI-LIVE-RUN.md §11; worked example under
   `uat/results/samples/`).
4. Present the owner the consolidated outcome + the seven physical scenarios + G01–G08 (§4).
5. **Do not** start any 2a/2b/2c row — those are policy/gate/expansion, not backlog. The only
   genuine feature work is §2d, and none of it is a beta blocker.