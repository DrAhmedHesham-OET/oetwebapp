# Report B: add-on purchase eligibility

Source: owner handover of 2 November 2026, Part B and sections 07 and 08.
Status of this report: **code complete, not tested. Owner QA is the verification** (repo directive of 2026-10-06). Every result column below that is not derived from the code reads `NOT RUN - owner QA`.

## 1. What was wrong

The screenshot proves the refusal, not its cause. A read of the code found that add-on eligibility depended on three flags stored on every plan row (`WritingAddonsEnabled`, `SpeakingAddonsEnabled`, `TutorBookDiscountEnabled`) and on a narrow lookup of the learner's subscriptions:

- the plan was matched to the subscription only by exact plan code or plan id (a subscription that points at its plan only through a plan version id, or with a different case or `plan_` prefix, found no plan);
- only `Active`, `Trial` and `FreezeRequested` subscriptions counted (a `Frozen` Ultimate account found no parent);
- the Tutor Book additionally needed the plan code to be on a hard-coded allow-list that did not contain `ultimate-*`, `full-practice-*`, `full-tutorbook-*`, `crash-essential`, `crash-letters`, `crash-complete`, `full-physiotherapy` or `full-allied-health`;
- if two enrolments qualified and the checkout link named no parent, the quote failed with `parent_subscription_required` instead of choosing one.

**Confirmed root cause (3 Nov 2026, read-only production query).** None of the four points above caused the demonstrated refusal. Every eligible-parent add-on row in production (`addon-3/5/7/10-letters`, `speaking-1session`, `speaking-2sessions`, `tutor-book-addon`) is seeded with `AppliesToAllPlans = false` and an empty `CompatiblePlanCodesJson`, and the Ultimate plan rows and subscriptions were healthy (flags on, `Active`, in date). The add-on quote then ran `IsAddOnCompatibleWithPlan` AFTER eligibility had passed, and that function refused every empty plan list for an eligible-parent add-on, so the quote failed with `addon_incompatible`, which the checkout screen shows as "This add-on is not available on your current enrolment". It affected every eligible-parent add-on for every enrolment, not only Ultimate. Fixed in `LearnerService.Quotes.cs` (an empty list means no extra restriction; eligibility is decided by `AddonEligibilityService`). The four points above were real weaknesses and stay fixed.

## 2. What now decides eligibility

One pure rule, `AddonEligibilityPolicy` (`backend/src/OetLearner.Api/Services/Entitlements/AddonEligibilityPolicy.cs`), read from the **plan code family**, never from the price paid, the profession or whether the base course already bundles the same service:

| Qualifying enrolment | Writing 3/5/7/10 | Private Speaking 1/2 | Tutor Book (GBP 32) |
|---|---|---|---|
| Any Ultimate Course (`ultimate-*`, all professions) | YES | YES | YES |
| Any Full Course, all tiers and professions (`full-*`: Classic GBP 105, Nursing, Nursing Premium, +Practice GBP 140, +TutorBook GBP 165) | YES | YES | YES |
| Any Full Crash (`crash-essential`, `crash-letters`, `crash-complete`, retired `crash-course`, `crash-3letters`, `crash-5letters`) | YES | YES | YES |
| Double Special, Mega Special | YES | YES | YES |
| Writing Crash, with or without assessments (`writing-crash*`) | YES | **NO** | YES |

Plans outside these families keep their stored flags exactly as before (standalone skill packages, `speaking-crash`, `speaking-1session`, `speaking-2sessions`, `tutor-book`, `basic-english`, `listening-recalls`, any admin-created plan). Standalone automated and computer-based packages (`pkg_*`) never needed a parent and still do not.

The same rule is used everywhere (`AddonEligibilityService.QualifiesFor`):

| Surface | File |
|---|---|
| Add-on quote and checkout (server-side, cannot be bypassed by a direct URL or forged client state) | `Services/Billing/AddonEligibilityService.cs`, `Services/LearnerService.Quotes.cs` |
| Public catalogue cards and candidate product pages | `Endpoints/Oet2026CatalogEndpoints.cs` (`PublicCatalogPricing`) |
| Candidate entitlement snapshot (drives the Speaking and Private Speaking screens) | `Services/Entitlements/EffectiveEntitlementResolver.cs` |
| Private Speaking booking eligibility | `Services/PrivateSpeakingService.Booking.cs` (through `ResolveAsync`) |
| Admin eligibility matrix | `Endpoints/Oet2026CatalogEndpoints.cs` (`AdminEligibilityMatrix`) |
| Admin PASS/FAIL report | `Services/Billing/AddonEligibilityReport.cs` |

Other fixes in the same change:

- the subscription is joined to its plan by code, `plan_` id **or plan version id**, case-insensitively;
- `Frozen` enrolments are qualifying parents: a frozen candidate may still buy the add-on (its validity then starts at resume, see the freeze report);
- with several qualifying enrolments and no named parent, the one that lasts longest is chosen, and the add-on modal preselects it, so a buyer is never blocked for it;
- a refused add-on now explains itself in plain English (`components/billing/addon-purchase-modal.tsx`), including the Writing Crash and private Speaking case, instead of showing an internal flag name.

## 3. Decisions to confirm (not silently decided)

1. **Tutor Book for enrolments that already include it (decided 3 Nov 2026).** Ultimate, the GBP 165 Complete Bundle and `crash-complete` already bundle the Tutor Book. Following the owner's instruction, a learner on such a course CAN now buy the GBP 32 add-on, as the matrix lists. This is an admin switch, not a code constant: Admin > Settings > All backend tunables > "Tutor Book add-on for courses that already include it" (`billing.tutor_book_addon_on_bundles`, default on); turn it off to refuse that purchase as "already owned" again. Buying the add-on twice, or on top of a separately bought `tutor-book` plan, is always refused. The plan-upgrade guard `tutor_book_already_owned` (a bundle bought by a learner who owns the Tutor Book) is unchanged.
2. **Repeat purchases.** A repeat purchase of letters or sessions adds a further grant (`AddonGrantProcessor`, idempotent per payment event; counters are added to, never overwritten).
3. **Purchases during a freeze.** Allowed; the new entitlement is paused with the rest of the account and its clock starts at resume (freeze report, section on purchases during a freeze).

## 4. Product-by-product matrix (derived from the rule; live check below)

`Y` = may buy. Letters = Writing 3/5/7/10, Sessions = Private Speaking 1/2, TB = GBP 32 Tutor Book.

| Plan code | Letters | Sessions | TB | Live result |
|---|---|---|---|---|
| ultimate-medicine / -nursing / -pharmacy / -physiotherapy / -allied-health | Y | Y | Y | NOT RUN - owner QA |
| full-practice-* (5 professions, GBP 140) | Y | Y | Y | NOT RUN - owner QA |
| full-tutorbook-* (5 professions, GBP 165) | Y | Y | Y | NOT RUN - owner QA |
| full-condensed-medicine, full-condensed-medicine-tbook, full-pharmacy, full-physiotherapy, full-allied-health (Classic GBP 105) | Y | Y | Y | NOT RUN - owner QA |
| full-nursing, full-nursing-assessment (regular Nursing, every price version) | Y | Y | Y | NOT RUN - owner QA |
| full-nursing-premium | Y | Y | Y | NOT RUN - owner QA |
| crash-essential, crash-letters, crash-complete, crash-course, crash-3letters, crash-5letters | Y | Y | Y | NOT RUN - owner QA |
| double-special, mega-special | Y | Y | Y | NOT RUN - owner QA |
| writing-crash, writing-crash-2/3/5/7/10 | Y | **N** | Y | NOT RUN - owner QA |

## 5. How to produce the live evidence (no developer needed)

Admin > Billing > **Eligibility** (`/admin/billing/eligibility`):

1. **Approved-rule check, "Run check".** Runs on the server against the live catalogue when clicked. It compares the owner's matrix (written out as an independent table in `AddonEligibilityReport.cs`) with what the shared rule answers for every live plan row, verifies the seven add-on rows (`addon-3/5/7/10-letters`, `addon-speaking-1session`, `addon-speaking-2sessions`, `tutor-book-addon`: active, parent required, correct flag, correct letters or sessions granted), and confirms the products that must stay unaffected (`tutor-book`, `basic-english`, `listening-recalls`, `speaking-crash`, the Speaking session plans, every `pkg_*` package). Result rows are PASS, FAIL or NOT LISTED. "Export CSV" is the **add-on permission test matrix** export. It writes nothing, calls no payment or AI provider, and never runs on a schedule.
2. **"Why was a learner refused an add-on?"** Enter the learner's user id and an add-on. It lists every subscription the learner has, whether it counts as a qualifying enrolment right now, the exact reason it does not (status, start in the future, expired, no matching plan) and which of the three families its plan unlocks. This is how the demonstrated Ultimate refusal is traced to its true cause on the live account.

## 6. Spec checkpoints (section 08)

| Checkpoint | Behaviour | Where |
|---|---|---|
| Catalogue | Eligible add-ons are returned with their live price; the discounted Tutor Book is shown only to a candidate who qualifies and does not own it | `PublicCatalogPricing` |
| Eligibility engine | One shared rule by plan code family; flags only for plans outside the matrix | `AddonEligibilityPolicy` |
| Checkout | Re-checked on the server when the quote is built; the saved quote is the only thing the payment is created from | `BuildBillingQuoteAsync` |
| Fulfilment | On confirmed payment (or admin-approved manual proof) the exact number of letters or sessions is added; idempotent per payment event | `AddonGrantProcessor.ApplyAsync` |
| Existing inclusions | A grant adds to the counters; nothing is overwritten or reset | `SubscriptionBundleInitializer.ApplyAddOnGrant` |
| Repeat buying | Allowed for letters and sessions (adds again); Tutor Book copy blocked by the no-double-charge guard | section 3 |
| Order records | Product id, parent enrolment, price, payment state, quantity and fulfilment time are on the quote, the payment transaction, the subscription item and the grant idempotency record | existing billing tables |
| Frozen access | Frozen enrolments qualify as parents; new entitlements are paused with the freeze | freeze report |

## 7. Owner test procedure

| ID | Scenario | Steps | Expected | Result |
|---|---|---|---|---|
| B1 | Ultimate + each Writing size | Sign in as an Ultimate account, open the 3-letter add-on, continue to checkout, repeat for 5, 7, 10 | Quote created, no "not available" message, payment page shows the add-on price | NOT RUN - owner QA |
| B2 | Ultimate + private Speaking 1 and 2 sessions | Same with `addon-speaking-1session` and `-2sessions` | Quote created | NOT RUN - owner QA |
| B3 | Ultimate + GBP 32 Tutor Book | Open `tutor-book-addon` | Quote created while the admin switch is on; "You already have Tutor Book access" when it is off (decision 1) | NOT RUN - owner QA |
| B4 | Regular Nursing Full Course, Nursing Premium, every other Full tier and profession | Repeat B1, B2, B3 | Writing and Speaking quotes created; Tutor Book per ownership | NOT RUN - owner QA |
| B5 | Full Crash Essential, + Letters, + TutorBook, Double, Mega | Repeat B1, B2, B3 | Same | NOT RUN - owner QA |
| B6 | Writing Crash with and without assessments | Writing 3/5/7/10 and Tutor Book; then try either private Speaking add-on | Writing and Tutor Book allowed; Speaking refused with the plain-English explanation | NOT RUN - owner QA |
| B7 | Standalone products unaffected | Buy a `pkg_*` package and the GBP 45 standalone Tutor Book with no course | Both unchanged | NOT RUN - owner QA |
| B8 | Fulfilment | Pay (or approve a manual proof) for B1 | Letters balance increases by exactly the add-on size; existing balance untouched | NOT RUN - owner QA |
| B9 | Two qualifying enrolments | Account with Ultimate and a Classic Full Course, open an add-on by direct link with no parent named | Quote created against the longer-lived enrolment | NOT RUN - owner QA |
| B10 | Frozen account | Freeze, then open an add-on | Allowed; new balance appears; its validity does not tick while frozen | NOT RUN - owner QA |
| B11 | Admin report | Admin > Billing > Eligibility > Run check | Zero FAIL rows; export CSV | NOT RUN - owner QA |

## 8. Platform coverage

Android and iOS (Capacitor) and Windows and macOS (Tauri) load the production web origin, so the server rule and the web screens change for every platform on the same deploy. No store build is required for this workstream. A native app that opens the shared web checkout is tested by opening an add-on from inside the app (rows B1 to B6 repeated per platform). Store builds: not applicable to this change (nothing is PENDING).
