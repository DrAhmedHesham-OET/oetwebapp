# Pending Actions Addendum (11 Dec 2026): delta status

Prepared 11 Dec 2026 from the addendum PDF, the 11 Dec closeout evidence report (`2026-12-11-development-final-closeout-evidence-report.md`, release 324b2a61e at its writing) and a read-only code check in this session. **No production run, dispatch or purchase was made in this session; the only code change is the OpenAI funding pool (off by default).** Measured spend this session: USD 0. Cairo time of writing: 11 Dec 2026. Statuses: PASS / FAIL / BLOCKED / NOT VERIFIED.

## P0 OpenAI multi-account routing and payment protection

| Item | Status | Evidence / finding | Next owner |
|---|---|---|---|
| Single OpenAI key today | VERIFIED IN CODE | The OpenAI key is one value, `LiveVoiceOptions.OpenAiApiKey` (`Configuration/LiveVoiceOptions.cs:23`). Live Speaking uses it directly (`LiveVoiceService.cs:199`, `:1364`; preview and probe the same). The OpenAI-compatible Speaking audio row borrows the same key when none is pasted on the row (`AiProviderRegistry.cs:87-91`). | Faisal |
| Priority: Support promo, then Dr Hager promo, then paid 222 | BUILT, OFF (not yet deployed or proven) | Built 11 Dec 2026 on the existing encrypted account table (no migration): `OpenAiFundingPool`, container row `openai-funding`, tunable `speaking.openai_funding_pool_enabled` (default OFF). Live voice session creation tries accounts by priority, configured paid key last. Details and limits: `docs/ops/OPENAI-FUNDING-POOL-2026-12-11.md`. Still needs the three keys from the account owners and an owner QA pass; the audio judge, previews and probe still use the configured key. | Faisal (design), account owners (keys) |
| Quota exhaustion is recognised | VERIFIED IN CODE | `insufficient_quota`, `billing_hard_limit_reached`, `billing_not_active` are typed errors (`AiProviderError.cs:117`). | - |
| Return to promo credit after genuine renewal, masked identity, no duplicate charge on retry | BUILT, OFF | Exhausted account parked for `speaking.openai_funding_park_hours` (default 6) then tried first again; Reset clears at once. Masked label/last four and reason recorded per session. Only quota/credential refusals roll to the next account; a timeout is never retried on another account. Provider-billed money is read from the OpenAI dashboard. | Faisal |
| Auto-reload on 222 ($5 / $10) and no monthly limit | NOT VERIFIED | Provider-side setting; development has no OpenAI account access. Do not change before an authorised working fallback exists. | Instinct / account owner |
| Preserve live Speaking and its Gemini fallback | PASS (unchanged) | Nothing touched. | - |

## P0 Financial accuracy

| Item | Status | Evidence | Next owner |
|---|---|---|---|
| Reserve $5, floor $3, alerts $7/$5; grant expiry 27 Dec 2026 10:12 UTC | PASS | Closeout A1, A3a (runs 48651640550, 48651801792). No renewal invented (A3b NOT VERIFIED). | - |
| One canonical calculator | PASS | A3c, run 48657181701: dashboard USD 25.0323 on every surface. | - |
| $12.628 provider-vs-ledger gap; Console organisation/project/key match | BLOCKED | Needs the owner's Console export (closeout A4). The older double count measured USD 350.98 (consumed 518.49 vs canonical 167.51). | Owner |
| Explain $1,588 vs $400 (397%) | NOT VERIFIED | Not yet decomposed into cash charges, promo credits, estimates, subscriptions and duplicates. Can be produced from the existing `ai-credit-audit` `inspect` and `reconcile` phases (read only) once dispatched. Console purchased credit was 0.00 with auto-reload off on 10 Dec (A5), so a cash figure of that size is not supported by what was read. | Faisal / AI-finance |

## 600 Free Credits

| Item | Status | Evidence | Next owner |
|---|---|---|---|
| Trial live, 29/29 matrix, catalogue 3/3/3/3 for Medicine | PASS | Runs 48653529759, 48656718120. | - |
| Learner-visible vs admin catalogue, all 12 professions | NOT VERIFIED | Admin selection reported 3/3/3/3 per profession except Veterinary Writing (0) and short Writing/Speaking for academic-english and other-allied-health (F1b). The learner API view per profession has not been read back. | Faisal |
| Veterinary Writing | BLOCKED | Waiting for Shalby/Dot upload; locate or request secure handoff. Nothing generated or duplicated. | Owner / Shalby |
| Instinct sees Writing 0/3, Speaking 0/3 | NOT VERIFIED | Root cause not yet found. Compare role, profession, published/approved flags, mode, entitlement, catalogue selection and the learner API. Note: an uncommitted incident hotfix by another agent is in the working tree (`FreeTrialService.cs`, `FreeTrialService.Eligibility.cs`: state-specific "not offered" wording); not touched here. | Faisal |
| Real public claim creates one 600 wallet; 100/100/200/200 debits | NOT VERIFIED | QA matrix covered admin grants and debits; the verified public claim by an isolated account is a remaining gap. 705 eligible = snapshot, not grants. | Faisal |
| Strict policy, Super Admin controls, Turnstile sign-in off, token replay, ProxyCheck quota exhaustion, contact-form protection | PARTLY PASS | Strict v1, controls and sign-in Turnstile off: PASS (F2, F3a). Token replay and quota exhaustion: code only. Website contact-form Turnstile not built (website repo). | Faisal / Website |
| Website and landing claims match available content | NOT VERIFIED | Do not state free Writing/Speaking for professions with 0 items. | SEO lead / Owner |

## P1 Landing payments, attribution

| Item | Status | Evidence | Next owner |
|---|---|---|---|
| USD 92 Fawaterak order paid, activated, recorded once | PASS | Closeout P1 (run 48630047822). GA4 purchase sent. Instinct's GBP 70.80 is a currency conversion of the same order (to confirm). | - |
| Five-letter entitlement and candidate submission instructions | NOT VERIFIED | Entitlement and notification not yet read back. Repair only idempotently. | Faisal |
| 86 app orders / GBP 5,918; GBP 1,716 unassigned; campaign conflicts | NOT VERIFIED | Needs GA4 channel report and the Orders ledger for the same dates and scope. | Instinct / Owner (GA4) |
| Cross-domain continuity, consent-respecting tracking | BLOCKED | Owner's Google access (P3a). No Google Ads account to be created. | Owner |
| Whop/Fawaterak regression and delayed pending recovery | BLOCKED | No sandbox exists; real-gateway cases are owner QA (P2a, P2c). | Owner |

## P1 Mock Exams, Tutor Book, SEO

| Item | Status | Evidence | Next owner |
|---|---|---|---|
| Mock Exams 108/108 (run 48661751155) and 175/175; staff-only / Coming Soon | PASS | Virtual Speaking used the staff fixture, not live voice. Open: mail/PDF look in a real inbox, exclusive content inventory, prices and public release (owner). | Owner |
| Tutor Book: zero approved content vs 15/15 commerce | NOT VERIFIED | The 15/15 run tests commerce and reservation only (run 48180891660); it does not test content approval. The two findings are about different things; confirm with a read-only content inventory. Digital stays locked, GBP 45 / GBP 25, GBP 32 deferred. Physical fulfilment not yet confirmed. | Faisal / Owner |
| SEO/GEO exports, 50-prompt panel | BLOCKED | GSC/GA4/Ahrefs exports needed (M1-M4, T3b, G1). | SEO lead / Owner |

## AI Engineer item

Reported 98 findings and 36 unsigned versions: NOT VERIFIED. Needs checking whether they concern current release candidates or historical drafts; not started.

## Decisions and access still needed

1. OpenAI: three authorised keys/projects (Support promo, Dr Hager promo, paid 222), their expiry and renewal facts, and the account owner's go-ahead before any auto-reload change.
2. Console export for the $12.628 and $1,588 reconciliation.
3. Google (GA4/GSC) and Ahrefs read-only exports.
4. Veterinary Writing tasks from Shalby/Dot.
5. Owner approval for any pricing, public release, or Reading G4 apply (unchanged).

## Read-only production checks run 11 Dec 2026 (about 11:54-11:56 Cairo, 09:54-09:56 UTC)

Spend: USD 0 (read-only, no provider call, no purchase). Release serving at the time: cc40e259f or later. Logs: run 48758492079 (free-trial-inspect), 48758530011 (credit reconcile), 48758658681 (credit inspect). Evidence files are encrypted for the dispatcher.

| Item | Status | Measured |
|---|---|---|
| Admin catalogue per profession (usable items Writing/Speaking) | PASS for 11 professions; FAIL for 3 | Listening 3 and Reading 3 shared by all. Writing/Speaking 3/3 for dentistry, dietetics, medicine, nursing, occupational-therapy, optometry, pharmacy, physiotherapy, podiatry, radiography, speech-pathology. Veterinary Writing 0 (Speaking 3). academic-english and other-allied-health short on Writing and Speaking. Medicine is 3/3, so Instinct's "Writing 0/3, Speaking 0/3" is **not reproduced on the admin side**; the learner API/UI read-back is still NOT VERIFIED. |
| Trial state and protections | PASS | Master on, one_time, Strict v1, allocation 600, verified e-mail, disposable e-mail, VPN/proxy, same-device and Turnstile on, limits and caps OFF, no weekly campaign active, server self-check 24/24, 29 checks with 1 FAIL. That FAIL is the old pre-launch expectation R1 ("trial not live yet"); it is out of date, not a defect. |
| Weekly history | PASS | 964 enrolled, 243 used, 195 open windows untouched. |
| Anthropic reserve $5 / floor $3 / alerts $7, $5; order API, Max, Gemini | PASS | Effective values read from production; live voice openai then gemini. |
| Grant 27 Nov 10:12 to 27 Dec 10:12 UTC; renewal not invented | PASS | Identical on Admin, guard, Command Centre, report, CSV, PDF. |
| Remaining credit, one calculator | PASS | USD 12.6675 on every surface (Console-anchored operator reading, not provider-confirmed). **At the $5 reserve the guard moves Claude Max ahead of the paid API by itself.** |
| Double count | PASS (measured) | Previous method consumed USD 543.22 against canonical USD 179.88 (2,388 priced calls): USD 363.34 double-counted. |
| USD 1,588 vs 400 (397%) | NOT VERIFIED | Not reproduced: the platform ledger shows USD 179.88 for the grant period and no abnormal job. The 1,588 figure and the 12.628 provider gap need the Console usage export (owner). |
| Real public claim, 100/100/200/200 debits, learner view | NOT VERIFIED | Not run (needs an isolated eligible account; the matrix 29/29 covered admin grants). |
