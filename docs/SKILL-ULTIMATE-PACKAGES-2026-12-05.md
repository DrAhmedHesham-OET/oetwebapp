# OET Mastery GBP 100, Writing / Speaking Ultimate (held) and GPT-Live 1.1 - 5 Dec 2026

Source: owner implementation brief "OET Mastery Pricing and GPT Live Upgrade" (5 Dec 2026, for the developer, two pages).
Status of every change below: **written, not compiled, not tested** (owner directive 2026-10-06: the owner QAs by hand).
Nothing was charged, no account was created, no ad campaign was touched.

## 01 OET Mastery (Package 32, `pkg_oet_mastery`) is GBP 100

- Production Admin already holds GBP 100 (was 75). The code now agrees with it, so nothing can pull it back:
  - `Data/Seeds/oet-2026-catalog.json` `pkg_oet_mastery.price` 100 (the manifest seeder upserts from this file).
  - Website `site/src/data/pricing.json` Package 32 and every page that quotes it (see the Website repo, `AGENTS.md` pricing note).
- Unchanged on purpose: 6 months access, unlimited Listening / Reading / Writing / Speaking, priority assessment and detailed reports,
  existing purchases (an access window and its credit lots are fixed at purchase; the catalogue price is only read when a new order is
  quoted), and the GBP 150 comparison ("was") price, which is a separate admin value.
- Do **not** search-and-replace GBP 75: Crash Essential (75), Writing Pro and other products legitimately keep their own prices.
- Positioning (brief 01): Mastery is the recommended four-skill option. The static card now carries the **Recommended** badge
  (`lib/catalog-website-packages.ts`). The line "GBP 25 less than buying Writing Ultimate and Speaking Ultimate separately (GBP 125 in total)"
  is **true only while both Ultimate tiers are on sale**, so it is *not* in the static copy. When the tiers are published, add it from
  Admin > Billing > Pricing > Packages (overlay on `pkg_oet_mastery`), and in the Website repo flip the publication flag.
- Wording boundary: Mastery grants **no recorded lesson or video entitlement** (it is an AI package: practice and assessment only). Never
  write "unlimited lessons and videos" or "unlimited everything" on it. Check on any change: `GrantEntitlementsJson` has no course or video key.
- Surfaces to verify after deploy (read-only, no card): Candidates web app catalogue `/subscriptions`, `/ai-packages`, package detail, cart
  and the pre-payment quote (GBP 100 base; local displays follow the existing currency rules), `go.oetwithdrhesham.co.uk`, and the iOS /
  Android / Windows / macOS builds, which read the same API (`GET /v1/billing/ai-packages`, public catalogue); refresh stale caches by
  reloading (the catalogue is fetched live and revalidated on resume).

## 02 Writing Ultimate (GBP 60) and Speaking Ultimate (GBP 65): built, HELD as Draft

| | Writing Ultimate | Speaking Ultimate |
|---|---|---|
| Code / slug / package no. | `pkg_writing_ultimate` / `writing-ultimate` / 70 | `pkg_speaking_ultimate` / `speaking-ultimate` / 71 |
| Price, access | GBP 60, 180 days (6 months) | GBP 65, 180 days (6 months) |
| Section | `writing-ai`, straight after Writing Pro | `speaking-ai`, straight after Speaking Pro |
| Entitlement | unlimited Writing letter assessments, **Writing only** | unlimited live Speaking cards, **Speaking only** |

Package numbers 70 and 71 are my allocation (30-50 and 56-69 were taken); change them only together with the static definition,
`WEBSITE_PACKAGE_CATEGORIES` and the website kicker.

### How the entitlement works (server side, one skill each)

- The purchase creates the normal `SubscriptionItem` (`ItemCode` = the package code, `EndsAt` = purchase + 180 days) and a zero-credit
  `AiPackageCreditLot`. `Services/Billing/SkillUltimatePackages.cs` names the two codes; `AiPackageCreditService.HasActiveSkillUltimateAsync`
  asks "is there an active item with this code?" for the one subtest asked about.
- `DeductGradingCreditAsync` / `CheckGradingCreditAsync` return `BalanceSource: "unlimited"` with **no ledger row** for that skill only
  (`HasUnlimitedEntitlementForSubtestAsync`). Nothing is deducted, and no other skill is unlocked.
- **The shared Writing/Speaking Unlimited rule is untouched**: `HasActiveUnlimitedGradingAsync` still means Ultimate plan or active
  `pkg_oet_mastery`, and neither Ultimate tier feeds it. The learner snapshot reports `writingUnlimited` and `speakingUnlimited`
  separately (the old code reported one flag twice), and the Listening, Reading, Shared, Flexible and Mocks buckets never turn unlimited.
- Expiry, refund and cross-device behaviour come from the item itself, exactly as for OET Mastery: checkout completion
  (`LearnerService.Fulfillment`) creates the item from the quote, `EndsAt` is purchase + the add-on's `DurationDays`, and a refund
  (`RefundService`) or an admin revoke (`UserAccessAllocationService`) sets it to Cancelled. The next request on any device then reads
  no entitlement, because nothing is cached on the client. The item must sit on an Active / Trial subscription, as for Mastery.
- No usage quota: the code adds no cap, counter or "fair use" refusal. The paid Speaking provider bills by the minute, which the
  owner must weigh before publishing (below); it is never expressed as a hidden limit.
- Neither card includes a private tutor session, a personal Writing correction, the other skill, Listening, Reading, mocks or priority queue.

### Why it is Draft

Migration `20270323090000_AddSkillUltimateDraftPackages` inserts both add-ons with `Status = Draft`. The AI-packages endpoint, the
catalogue and the cart read only Active add-ons, so nothing is shown or sold. They are deliberately **not** in
`oet-2026-catalog.json` (the manifest seeder force-activates what it lists). The static card copy in
`lib/catalog-website-packages.ts` is the brief's text verbatim and stays inert until the row is Active.

### Publication checklist (the brief says HOLD until every line is true)

1. **Purchase**: one real test purchase of each tier on a test learner (UK bank transfer or a test-mode gateway; never a real card), grant appears once.
2. **Access**: Writing letters submit and are assessed with no credit change; live Speaking cards run end to end; the other skill still asks for its own entitlement.
3. **Expiry**: move the item's `EndsAt` into the past on the test learner; access stops everywhere.
4. **Refund**: reverse the order from Admin; access stops and no credit lot survives.
5. **Cross-device**: the same learner on web, iOS, Android and the desktop apps sees the same state; the chosen tier survives sign-in and registration
   (`/sign-in?package=writing-ultimate`, `...speaking-ultimate`).
6. **Handwritten eligibility** (Writing copy): confirm with the owner whether Paper-Based (handwritten) letters are included, then adjust the Writing copy if needed. Not assumed.
7. **Voice cost** (Speaking): the owner must confirm the real billed live-voice cost per minute against GBP 65 unlimited before publishing. Evidence to read:
   the provider's usage reconciliation on Admin > AI Pipelines and `docs/ops/AI-PROVIDER-MODEL-VERSIONS.md` (gpt-live-1.1 is the same price as gpt-live-1).
8. **Arabic copy** reviewed by the owner (website Arabic pages were authored by me, not supplied).
9. Publish both rows from Admin > Billing (Draft -> Active); add the Mastery "GBP 25 less than both" line and flip the Website publication flag in the same hour.
10. Bold price, "Unlimited" and "6 months" check on the real UI including mobile and Arabic; neither card shows a private session or personal correction.

## 03 GPT-Live 1.1 (urgent: `gpt-live-1` is shut down by OpenAI on 1 Jun 2027)

- Allowlist (`LiveVoiceOptions`): `gpt-live-1.1` is the current model, `gpt-live-1` the rollback until it retires. Provider probe, tunable
  `speaking.live_openai_model`, `appsettings*.json` and `docker-compose.production.yml` default to `gpt-live-1.1`. **No production setting was
  flipped ahead of compatible code**: the Admin value (if set) still wins; set it to `gpt-live-1.1` only after this release is live.
- Rollback: set the same admin setting (or `LIVEVOICE__OPENAIMODEL`) back to `gpt-live-1`; no redeploy needed.
- **Live test result: NOT RUN.** The one-practice-card and two-card-mock test with an approved test learner (model, two-way audio, reconnect /
  fallback, transcript, grading, no duplicate credit deduction, usage reconciliation) needs a real microphone session and the provider bill; the
  runbook is `docs/speaking/live-voice.md` ("Live test for a model change"). Until it passes, keep the admin value on the old model.
