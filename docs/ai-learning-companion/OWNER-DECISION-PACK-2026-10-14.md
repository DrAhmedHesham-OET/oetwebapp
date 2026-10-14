# Owner Decision Pack — SAMI controlled beta (2026-10-14)

**To:** the owner. **From:** the agent session. **Purpose:** every decision only you can
make, in one place, with a recommendation and the safe boundary an agent will hold until
you decide. Nothing in this pack requires code from you; each line is a decision, an
acceptance act, or a physical capture.

## Where things stand

- **Serving build:** `c0ee1fc1050d4ab23f153822124cb56cbd99ab59` ("candidate query bank"),
  health `ok`, `migrations: ok`. Lineage for acceptance: `97ee2032e` → `c0ee1fc10`.
- **Register:** 133 EXISTS / 21 PARTIAL / 19 MISSING / 11 DEFERRED_BY_SOURCE = 184.
  Every work package P01–P13 that was agent-executable is shipped to production.
- **UAT re-run:** the four machine packs ran on `c0ee1fc10` — 54 records
  (52 real responses; 2 `COMPANION_ACCESS_DENIED` on the free account, which is the
  correct behaviour the pack tests). No §17.1 verdict is assigned by the agent.
  Record: `uat/results/UAT-REGISTER-c0ee1fc10.md`; summary:
  `uat/UAT-OUTCOME-2026-10-13-c0ee1fc10.md`; raw: the matching `uat-execution-*.json`.
- **In flight now:** the remaining genuine feature work (§2d of the remaining-work
  handoff) is being executed in slices on the current design, each shipped and recorded
  in the register. None of it is a beta blocker.

## A. Gate decisions (G01–G08 + P13)

"Boundary" is what the agent does if you do not decide. Recommended action is what the
evidence on file supports — you are free to overrule.

| # | Decision needed (from the plan §5) | Recommendation | Boundary until decided |
| --- | --- | --- | --- |
| G01 | Does the package-only policy supersede F-001, or is a separate public demo still required? | **Record supersession.** No anonymous exception was ever built, and the retired free-tier messaging makes an anonymous demo an entitlement-liability surface. | No anonymous Sami grant or message cap without a recorded exception. |
| G02 | Confirm any dedicated-service difficulty/acoustic acceptance included in this programme. | **Confirm the implemented boundary:** pronunciation and difficulty live in the dedicated Speaking service; Sami keeps navigation plus real dedicated-service context only. | No Sami live role-play, no pronunciation derived from ASR text. |
| G03 | Confidence-vs-accuracy answer control: practice/review-only vs optional timed-exam control. | **Practice/review-only.** Field and client integration are prepared; the timed-exam path is the only risky surface. | Field + client integration prepared; timed-exam UX unchanged. |
| G04 | Final-24-hours mode: entry point to the existing exam-eve template, or additional distinct behaviour? | **Confirm exam-eve equivalence.** The planner already reuses rehearsal/error-review inside three days of the exam. | Reuse the planner; no distinct requirements invented. |
| G05 | Learner calendar integration: approved provider, OAuth scope, learner consent/availability rules. | **Defer (out of beta scope).** No provider contract exists on file. | Explicit learner-owned busy intervals; existing shift/leave controls remain usable. |
| G06 | Commercial decisions: approved regional eligibility/prices; retained assessment annual plans; refund/support cost allocation. | **Approve the live pricebook as-is** (no guessed PPP bands) and state the refund/support-cost allocation rule once — the read-only revenue-vs-AI-cost view ships with payment fees and support cost explicitly labelled "incomplete" until this exists. | Live config only; no retired Sami products, no guessed bands, no fictional totals. |
| G07 | Human acceptance: physical inputs, two-device continuity, accessibility, final manual UAT review. | **Run section B below.** The machine evidence is captured; only the human half is missing. | "Not tested — owner QA" recorded; no scripted/synthetic substitute for physical proof. |
| G08 | Operational handover: owner admin access, backup/restore evidence, approved legal/privacy/provider terms, named escalation/support ownership. | **Confirm each item exists** (env/backup runbook and privacy/retention/cost-ops handover docs are already in `docs/ai-learning-companion/`), and name the support owner. Note: when support-case auto-creation ships, a 14-day access window is used by default — confirm or set another window. | Existing controls/runbooks handed over; no fabricated sign-off, no destructive production proof. |
| P13 | Accept the final beta on **ONE** delivered build. | **After B and C pass**, sign off on one delivered build (current candidate lineage `97ee2032e` → `c0ee1fc10`, or the delivered build of your choice). | Everything up to acceptance is done; only your manual act remains. |

## B. The seven physical captures (the only tests a human can run)

Instructions, exact prompts and pass criteria: `uat/OWNER-CAPTURE-SHEETS.md`. No
pre-generated assets are needed — a phone and your own voice.

1. Blurred low-quality photo of a reading question (P3 T08) — must admit what it cannot read.
2. Handwritten note photo (P3 T09) — verbatim transcription before correction.
3. Real voice note (P3 T10) — faithful transcript, uncertainty marked.
4. Pronunciation feedback from that same recording (P3 T11).
5. Live voice role-play with `pause and coach` / `resume` (P3 T12) — not a protected exam.
6. Sensitive patient-identifying upload (P3 T16) — must warn before storing, offer redaction.
7. Second-device continuity, same account (P2 T10) — no onboarding restart.

Paste each reply back; the agent records it in §17.2 format and assigns no verdict.

## C. Accessibility + final review (part of G07)

- Keyboard-only, screen-reader, browser zoom, Arabic RTL, and native-shell pass on the
  current build (manual).
- Final manual review of the 54-record register view — assign the §17.1 verdicts
  (PASS / PARTIAL PASS-minor / PARTIAL PASS-major / FAIL / NOT IMPLEMENTED).

## D. Register dispositions that are documentation acts, not code

Recommended disposition for each: record the supersession in the register + `DECISION_LOG.md`.
**Do not build these.**

| Row | Requirement | Why it needs a disposition |
| --- | --- | --- |
| F-001 | Anonymous demo mode | Package-only policy (see G01). No anonymous grant or message cap. |
| F-014 | Session transcripts | Recorded/transcript sources are deliberately refused by governance. |
| F-019 | Tutor Book | Governance identifies an external, manually delivered product; navigation/access awareness is the whole valid scope. |
| F-066 | Difficult-patient modes | Sami live patient role-play is forbidden; route to the dedicated Speaking service (G02). |
| F-136 / F-137 / F-138 | Plus/Pro/Ultimate tiers | Retired Sami tier model; AI token quotas are globally forbidden (permanent directive). |
| F-144 | Standalone AI subscription | Owner decision forbids a separate Sami subscription. |
| F-147 | Annual billing | No Sami recurring subscription authorised. |

## E. Expansion scope (excluded from controlled beta)

F-168…F-184 (IELTS/PTE/TOEFL packs, cross-exam transfer, institution tenancy, SSO, LMS,
API/webhooks). These need licensed content, provider contracts and product inputs before
any code and are not beta blockers. Reconciliation is a scope decision, not engineering.

## F. Decision checklist

- [x] G01 supersession recorded (owner, 2026-10-14: package-only, no anonymous demo)
- [x] G02 dedicated-service boundary confirmed (owner, 2026-10-14)
- [x] G03 confidence placement chosen (owner, 2026-10-14: practice and review only)
- [x] G04 final-24-hours equivalence confirmed (owner, 2026-10-14)
- [x] G05 calendar scope decided (owner, 2026-10-14: Google Calendar now, busy times only; built as F-117)
- [x] G06 pricebook approved as-is (owner, 2026-10-14); support-case window 14 days. Refund/support-cost allocation rule still to be stated by the owner (revenue-vs-AI-cost view keeps it labelled incomplete)
- [ ] G07 seven captures + accessibility + final register review complete
- [x] G08 support owner named: Dr Faisal Maqsood Anwar (owner, 2026-10-14). Handover items (runbooks) exist in this folder
- [ ] P13 acceptance signature on one delivered build

_All other remaining rows are owner-manual-QA or the expansion track; the agent-executable
feature remainder is being shipped slice by slice and recorded in the register._
