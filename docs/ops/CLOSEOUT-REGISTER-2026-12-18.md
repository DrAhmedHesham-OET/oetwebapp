# Closeout register, 18 December 2026

Written from the owner's consolidated closeout instruction of 18 December 2026. One row per item: implemented, deployed, verified, evidence, and the blocker with its owner and next action.
No dates are promised: a blocked item is waiting for the decision, file or access named in its last column (ids refer to the questionnaire in the closeout report PDF).
A passed build is not a passed test: the repository has no automated QA, so behaviour is `Build only; owner QA pending` until a person checks it.

Report date: 18 December 2026, 11:12 local time. Production commit at report time: 609734358.

| ID | Sec | Item | Status | Implemented | Deployed | Verified | Evidence | Blocker, owner, next action |
|---|---|---|---|---|---|---|---|---|
| R01 | 1 | Reading batch 1: the 37 booklet-compatible rows (23 papers, 9 change the answer key) | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | Reviewer, you: INF-01, INF-03; DEC-014, DEC-015 |
| R02 | 1 | Reading batch 2: 46 rows (25 old wording, 21 to inspect) and the 4 booklet-only checks | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | Content team: INF-03, INF-05 |
| R03 | 1 | Rosters: 97 tutor, 58 parked, 166 damaged, 136 drafted. Overlaps counted locally; the 58 parked and the 136 roster are not on this machine | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | Dot, you: INF-04 |
| R04 | 1 | Revision-bound batch 1 payload and rollback plan. The read ran (5,906 questions, 334 revisions; 89 published papers, 72 with a stored copy; nothing held, no automatic re-mark) and sits in one encrypted file on GitHub for one day | BLOCKED BY USER DECISION | No | No | No | https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50236389239 | AI: DEC-016 (download of the 5.6 MB encrypted file); then DEC-014, DEC-017 |
| R05 | 1 | VDRE 22 B4 (BFA chart) and the held VDRE 07, 22, 23 defects | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | Dot, you: INF-05 |
| R06 | 1 | Dot's handover ZIP (18 archival answer candidates, 13 replacement-page proofs) | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | Dot, you: INF-01, ACC-009 |
| R07 | 1 | Restricted shared folder for the answer-bearing Reading files | BLOCKED BY USER DECISION | No | No | No | - | You: INF-03, DEC-016 |
| R08 | 1 | Rollback proof for the release (isolated copy or backup restore) | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-017 |
| W01 | 2 | Export of the Writing letters for academic review (no learner data). Read 18 letters: the 9 awaiting review (open flags on 6 of them), 7 other published letters already independently reviewed, and the 2 Pharmacy letters; the served text equals the registered text for all 18. Nursing 362 and Occupational Therapy 281 words confirmed | BLOCKED BY USER DECISION | No | No | No | https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235967960 | AI: The encrypted export (1,061,240 B, one day) needs DEC-016 to be downloaded and DEC-018 to be delivered |
| W02 | 2 | Academic review and correction of all 11 letters (Nursing 362 words and Occupational Therapy 281 first) | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | Qualified reviewer: INF-06, DEC-018 |
| W03 | 2 | Run Dot's 30 blind validator fixtures unchanged in isolation, then compare with the gold key | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | Dot, AI: INF-02, DEC-019 |
| S01 | 3 | Speaking Factory: 21 of 24 cards still need a real-microphone check | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | QA Specialist: INF-09, DEC-020 |
| S02 | 3 | Speaking register: counts only genuine passed checks, cost and first-reply basis labelled, CSV hardened | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 2133c8fd6) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 2133c8fd6) | AI: Owner QA (live now); DEC-021 sets what evidence is stored |
| Q01 | 4 | Paper-based Writing with genuine handwriting (15-minute result, retry and close paths, one debit) | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | You: INF-08, DEC-020 |
| Q02 | 4 | Listening, Reading and Writing client QA on devices, two networks and mobile data | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | QA Specialist: INF-09 |
| Q03 | 4 | Free-trial cases for Radiography and Speech Pathology (device-exemption capacity) | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 2133c8fd6) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 2133c8fd6) | AI, you: Harness fix released; DEC-023 |
| Q04 | 4 | Video library playback on devices and admin copy | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | QA Specialist: INF-09 |
| Q05 | 4 | Mock Centre: honour legacy paid mock entitlements, open verified content only | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-024 |
| Q06 | 4 | Paper letter countdown now starts from the upload (below 15:00) | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-022 |
| A01 | 5 | Reading and Listening agents: finish the Dr Nosheen specification (183 and 170 rules, 93 automatable checks) | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-025 |
| A02 | 5 | Import the four approved recordings as hidden drafts, without regenerating any audio | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-027 |
| A03 | 5 | New Listening paper audio within USD 30 and the 20,000 / 45,000 character ceilings | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-026 |
| A04 | 5 | Audio ceilings 20,000 and 45,000 characters enforced before any voice call | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 2133c8fd6) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 2133c8fd6) | AI: Owner QA (live now) |
| A05 | 5 | Seven guessable Reading Part C and 17 Listening trial questions | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | Human editor: INF-07 |
| G01 | 6 | Routing preserved: paid API, then ONE Claude Max, then Gemini text; live voice GPT-Live then Gemini Live | COMPLETED AND VERIFIED | Yes | n/a (a read or a setting) | Yes (read back) | https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50236331356 | AI: None; no route, order or Max setting is touched by any of the four commits |
| G02 | 6 | API-first recovery proved on a genuine new grant (record source, time, route) | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | You: ACC-001; no grant may be invented |
| G03 | 6 | Reviewer fallback after the four seats (Z.AI last resort or single Max): flagged by the routing report; not changed because you ordered routes preserved | DEFERRED BY EXPLICIT USER INSTRUCTION | No | No | No | - | You: Not re-asked |
| C01 | 7 | Credit guard uses the current verified usable credit; stale reading alert; reviewer and Listening paths guarded | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 32edf2840) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 32edf2840) | AI: Owner QA (live now) |
| C02 | 7 | Fresh verified console reading recorded (console USD 0.00 against app USD 2.77; the last reading on record is USD 30.28 from 10 Dec 17:49 UTC; grant window 27 Nov to 27 Dec) | BLOCKED BY ACCESS OR PERMISSION | No | No | No | - | You: ACC-001 |
| C03 | 7 | Audit of the Anthropic API reviewer sends against exact guard times: 9 reviewer calls on the paid API in the audit; the 8 of 13 and 14 Dec each failed at the provider (USD 0.00) and all predate the reviewer guard (live 15 Dec 20:13 UTC); none since; no bypass found | COMPLETED AND VERIFIED | Yes | n/a (a read or a setting) | Yes (read back) | https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50236263403 | AI: None; the audit run is run 50236263403 |
| C04 | 7 | Stale reading behaviour (alert only or treat as unverified) | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-011 |
| C05 | 7 | Anthropic Console: confirm auto-reload is off and supply the provider-billed usage for the grant period (platform priced usage USD 189.78 over 2,587 calls) | BLOCKED BY ACCESS OR PERMISSION | No | No | No | - | You: ACC-005 |
| F01 | 8 | OpenAI gift-first order, label mapping, expired grants skipped, mismatch shown | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 32edf2840) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 32edf2840) | AI: DEC-008, ACC-002 |
| F02 | 8 | Four OpenAI card invoices (USD 5.00, 5.04, 5.02, 5.03 = USD 20.09, 9 to 14 Dec): cause | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | You: ACC-002; DEC-007 |
| F03 | 8 | OpenAI auto-reload, issuer caps and the paid fallback: owner-only choice | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-007 |
| F04 | 8 | Gemini USD 14.28 of 25: near-limit alerts and fallback capacity | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 32edf2840) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 32edf2840) | AI: DEC-010, ACC-003 |
| F05 | 8 | Speaking acoustic judge bills the paid key on every grade | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-009 |
| F06 | 8 | Actual cash recorded separately from AICC estimated limits (USD 100/day, 600/month, 20/job) | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 32edf2840) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 32edf2840) | AI: Owner QA (live now) |
| F07 | 8 | Speaking outage retry and pool alert recipient | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-012, DEC-013 |
| T01 | 9 | Bind source, medium, campaign, click ids, landing page, GA ids and recorded consent to the order before the gateway redirect | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 5a289a403) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 5a289a403) | AI: Owner QA (live now) |
| T02 | 9 | Server-side GA4 purchase with stable transaction id; Meta purchase with shared event id, outbox uniqueness, retry, dead letter | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 5a289a403) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 5a289a403) | AI: Owner QA (live now) |
| T03 | 9 | One genuine consented order checked against Admin, GA4 and Meta, then replayed to prove exactly once | BLOCKED BY ACCESS OR PERMISSION | No | No | No | - | You: ACC-004 |
| T04 | 9 | Recovery preview run in production (8 orders in the look-back: 6 already sent to GA4 and Meta, 0 sendable now, 2 orders unrecoverable for no recorded consent, including 5e9320; none has campaign attribution because they pre-date the release). Apply is off | COMPLETED AND VERIFIED | Yes | n/a (a read or a setting) | Yes (read back) | https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50236149095 | AI: DEC-006 decides any apply |
| T05 | 9 | 93 paid GBP orders (GBP 6,324.70) with no campaign: unrecoverable unless contemporaneous evidence exists | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-003, DEC-006 |
| T06 | 9 | Consent rules, withdrawal after payment, browser details and IP storage, older-than-72-hour GA4 purchases | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-003, DEC-004, DEC-005 |
| T07 | 9 | TikTok excluded from this work | DEFERRED BY EXPLICIT USER INSTRUCTION | No | No | No | - | You: Not waited for |
| P01 | 10 | Delayed order 5e9320: cause found and traced in production. Verified callback 17:07 UTC, paid e-mail 17:07, admin approval 20:24 UTC (3 h 17 min); design Flow A parks paid plan orders for admin approval | COMPLETED AND VERIFIED | Yes | n/a (a read or a setting) | Yes (read back) | https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50236122706 | AI: None; DEC-002 decides the rule |
| P02 | 10 | Pending-payment sweep so provider-confirmed payments complete without a person | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 0d41a95e9) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 0d41a95e9) | AI: Owner QA (live now); settings in DEC-029 |
| P03 | 10 | Access after a confirmed payment: automatic or admin approval (Flow A) | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-002 |
| P04 | 10 | Alert and count for orders that are paid but waiting for approval | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 0d41a95e9) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 0d41a95e9) | AI: DEC-002 sets the reminder time |
| P05 | 10 | Genuine recorded or authorised sandbox payment proof | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-030 |
| P06 | 10 | 45 pending v2 invoices to check at the provider before v2 ends on 31 Dec 2026 | BLOCKED BY EXTERNAL DEPENDENCY | No | No | No | - | You, finance: ACC-008 |
| H01 | 11 | GitHub Dependabot alerts switched on (204); a later read shows 239 open alerts (13 critical, 91 high, 111 medium, 24 low). My earlier read of 0 was taken before GitHub had computed them | COMPLETED AND VERIFIED | Yes | n/a (a read or a setting) | Yes (read back) | GitHub settings API read-back | AI: None for switching on |
| H02 | 11 | GitHub secret scanning switched on in a ship window and read back: enabled, one open alert (a Google API key in android/app/google-services.json, the Firebase Android key) | COMPLETED AND VERIFIED | Yes | n/a (a read or a setting) | Yes (read back) | GitHub settings API read-back | AI: None; the key restriction is ACC-006 |
| H03 | 11 | Push protection (reads enabled while public by GitHub default) and Dependabot security updates (off) | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-028, ACC-007 |
| H04 | 11 | Whop webhook signing secret made mandatory: production read showed a readable secret and 64 of 64 verified callbacks, then the change was released (commit 609734358) | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 609734358) | Build only; owner QA pending | whop-state read https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235925935; build https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50236677147; deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50237328021 | AI: Owner QA of one Whop payment; DEC-001 for the checkout rule |
| H05 | 11 | Repository secret guard (refuses committed keys and tokens) | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 0d41a95e9) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 0d41a95e9) | AI: Owner QA (live now) |
| H06 | 11 | Rotate the credentials the docs name as exposed; restrict the Firebase Android key; Codex seat 3 token reads rejected and seat 4 none | BLOCKED BY ACCESS OR PERMISSION | No | No | No | - | You: ACC-006 |
| H07 | 11 | One final register: implemented, deployed, verified, evidence, blocker, owner | IMPLEMENTED BUT NOT VERIFIED | Yes | Yes (live, commit 2133c8fd6) | Build only; owner QA pending | Build images https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50234273737 and deploy https://github.com/DrAhmedHesham-OET/oetwebapp/actions/runs/50235318277 (commit 2133c8fd6) | AI: This report and the closeout register file in docs/ops |
| H08 | 11 | The 239 open dependency alerts, of which 5 critical and 19 high packages are in runtime code | BLOCKED BY USER DECISION | No | No | No | - | You: DEC-031 |
| X01 | - | 17 Dec items the 18 Dec instruction did not repeat (pull requests, Fleet build, flashcards, web search, second rater, Mock opening) | DEFERRED BY EXPLICIT USER INSTRUCTION | No | No | No | - | You: Left exactly as they are; not re-asked |

## Decisions awaiting the owner

- DEC-001 (Medium, own tick): Whop checkout if the signing secret is ever lost
- DEC-002 (Critical, own tick): Access after a confirmed Fawaterak payment
- DEC-003 (Critical, own tick): What counts as recorded consent for a purchase
- DEC-004 (High, own tick): Browser details and IP address for Meta matching
- DEC-005 (Medium, routine): GA4 purchases older than the 72-hour limit
- DEC-006 (High, own tick): Recover tracking for recent paid orders
- DEC-007 (Critical, own tick): OpenAI auto-reload, spending caps and the paid fallback
- DEC-008 (High, own tick): Gift-first order and which account is which
- DEC-009 (High, own tick): Speaking assessment's audio judge uses the paid key
- DEC-010 (High, own tick): Gemini monthly cap
- DEC-011 (Medium, routine): Stale Anthropic credit reading
- DEC-012 (Low, routine): Speaking grading when a provider has an outage
- DEC-013 (Low, routine): Alert e-mail address in the OpenAI pool settings
- DEC-014 (Critical, own tick): How batch 1 of the Reading corrections is released
- DEC-015 (Critical, own tick): The answer-key changes
- DEC-016 (High, own tick): Downloading the encrypted evidence and sharing the Reading files
- DEC-017 (High, own tick): How the release can be proven reversible
- DEC-018 (Medium, routine): How Dot and the Writing reviewer get the letters
- DEC-019 (Low, routine): Which validator Dot's fixtures test, and what is kept
- DEC-020 (High, own tick): Spending limit for paid QA runs
- DEC-021 (Low, routine): What a Speaking check records as audio evidence and cost
- DEC-022 (Low, routine): Paper letter countdown
- DEC-023 (High, own tick): Finishing the Radiography and Speech Pathology free-trial cases
- DEC-024 (High, own tick): Mock Centre: legacy paid mock entitlements
- DEC-025 (Medium, own tick): Check 93 rulebook rows by code
- DEC-026 (Medium, own tick): Paid audio for the new Listening paper
- DEC-027 (High, own tick): Download and load the four approved recordings
- DEC-028 (Medium, own tick): Repository security settings
- DEC-029 (Low, routine): Fawaterak sweep scope, v2 amounts and look-back
- DEC-030 (High, own tick): Sandbox payment replay for Fawaterak
- DEC-031 (High, own tick): 239 open dependency security alerts

## Information and files awaiting people

- INF-01 (Critical): Dot's handover ZIP of 18 December (its name starts OET_Reading_Writing_Academic and ends 18_Dec_2026.zip), or where it is
- INF-02 (High): Dot's 30 blind validator fixtures (20 flawed, 10 clean) and, later and separately, the gold key
- INF-03 (High): The restricted folder and people for the Reading files (release payload, differences, outcome per question, booklet check, pages to fix)
- INF-04 (High): Rosters with stable ids and current revisions: the 58 parked, and the 136 drafted of the 166 damaged
- INF-05 (High): The exact VDRE 22 B4 BFA chart, or a source-supported replacement with academic approval; the corrected booklet pages
- INF-06 (High): Names of the qualified Reading and Writing reviewers
- INF-07 (Medium): Name of the human editor for the 24 guessable questions and whether the pack was sent
- INF-08 (Medium): Authorised, anonymised genuine handwriting samples with task and case notes
- INF-09 (High): A QA Specialist with a microphone, a phone, a computer and the apps

## Access and external actions awaiting the owner

- ACC-001 (Critical): Read the current usable credit in the Console and record it as a fresh reading
- ACC-002 (High): Read, at issuer level, which organisation is 222, Dr Hager and Mercury, each promotional grant (amount, expiry), and the four card invoices
- ACC-003 (Medium): Read the real Gemini monthly cap and spend
- ACC-004 (Critical): Give viewing access to the GA4 property and Meta Events Manager, and place one genuine order with cookies accepted
- ACC-005 (Medium): Confirm that auto-reload is off, and send the provider-billed USD from the Console usage export for 27 November to today
- ACC-006 (Critical): Rotate three ChatGPT Codex seat tokens (pasted 15 December) and one OpenCode key (4 October), and restrict the Firebase Android key (GitHub secret scanning shows one open Google API key alert in android/app/google-services.json). The routing read of 18 December also shows Codex seat 3 reporting a rejected token and seat 4 no token
- ACC-007 (Medium): Apply the repository security choices of DEC-028 and DEC-031 that need an owner
- ACC-008 (High): Check the 45 pending v2 invoices the lookup could not answer for on 14 December
- ACC-009 (Medium): Share Dot's handover ZIP and the 30 fixtures with me, or approve my download (DEC-027 covers the four recordings)
