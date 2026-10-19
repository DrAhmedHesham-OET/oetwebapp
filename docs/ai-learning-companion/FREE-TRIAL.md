# Free Sami Trial, Tutor Book intent and brand profile (owner order D-016, 19 Oct 2026)

Decision record: `DECISION_LOG.md` D-016. AGENTS.md "NO AI TOKEN QUOTAS" carries the matching carve-out.

## 1. Free Sami Trial

A Candidate who has **never purchased a paid package** gets **10 lifetime, TEXT-ONLY Sami messages**.

| Rule | Where it lives |
| --- | --- |
| A learner message = 1; Sami's reply = 0 | `AiAssistantOrchestrator.RunTurnAsync`: reserved atomically when a NEW user row is stored (`ICompanionFreeTrialService.TryReserveAsync`). A re-delivery of the same `clientMessageId` is never counted twice, and a retry of the 10th message is not refused as an 11th. |
| A turn that ends with no reply gives the message back | `finally` in `RunTurnAsync` (`RefundAsync`, fresh scope) |
| Counter, per learner, race-safe | `CompanionFreeTrial` (`Version` concurrency token, unique `UserId`), service `CompanionFreeTrialService` |
| "Never purchased" | no subscription except `Pending`, `Trial` or the hidden `standalone-addon` container (`IsEligibleAsync`). A learner whose only purchase is a non-Sami package is **not** a trial user (normal `package_required`). |
| Access decision | `CompanionAccessResolver`: source `free_trial`; reason `free_trial_exhausted` after message 10. Kill switch / per-user disable still apply. |
| Conversion | derived at read time from `HasCompanionEligiblePackage` or a per-user grant; `ConvertedAt` and the package name are stamped lazily (display only). No manual activation. |
| Text only | `AiAssistantHub.StartTurnCoreAsync` refuses voice, image and document args before anything is parsed or transcribed (`FREE_TRIAL_TEXT_ONLY`); the PDF endpoint refuses too. The composer shows the mic and attach controls inert with the explanation. |
| Counter / upgrade UI | `useFreeSamiTrial` + `FreeSamiTrialBanner` on the floating panel and `/companion` (web, Android, iOS, Windows and Mac load the same web app). |
| Admin | Sami > Access > **Free trial** tab (`GET /v1/admin/companion/access/trial`), per-learner card block, Usage tab "Free-trial calls". |
| Cost monitoring | trial turns carry `tier=trial` in `AiUsageRecord.PolicyTrace`; `AiMonitoringService.BuildSamiAsync` reports trial calls and cost inside the totals. Counted, never blocking. |

Not a quota: the table is a message counter. It never touches `AiQuotaCounter`, `MonthlyTokenCap` or `DailyTokenCap`.

Known limits (accepted): a learner who deletes the account and registers again gets a fresh trial (the row is purged with the account); registration does not require email verification.

## 2. Tutor Book of Recalls / latest recalls

Intent `PRD_TUTOR_BOOK_RECALLS` (bank number 201, answer key `tutor_book_product`). Wordings fold to the concepts `tutorbook` + `recall` (`SamiText` phrase table) so they stay apart from the plain "Tutor Book" location intent and from Listening Recalls.

* Not owned: positive description, only the verified "View Subscription & Packages" action. No reader link, no protected content.
* Owned (`TutorBookUnlocked`, or an active standalone `tutor-book` purchase): "You are already subscribed to the Tutor Book." No purchase action, no reader link.
* No year is hard-coded; an edition name appears only when the live catalogue row names it.
* The old "can't verify a page called ..." path no longer applies to this product (`ResolveNamedPageAsync`).

Intent 31 ("Where is the Tutor Book?") still links the existing `/learner/tutor-book` page for owners; change it when the owner declares the web reader live or not.

## 3. Brand profile

One admin-editable document: `CompanionBrandProfile` (single row), edited in Admin > Sami > **Brand profile**, read by the learner tool `companion_brand_profile`. Live on the next answer. It ships with repo-verified facts only. An empty section means Sami says nothing specific on that topic. The built-in "never claim" list (no awards, rankings, years, numbers, pass rates, qualifications, titles, countries, testimonials, competitors) is always in force.

Intents 202-206 (`BRD_*`): best course, best tutor, about Dr Ahmed Hesham, why join, help me choose a package. They are model-answered with the owner's acceptance criterion; package facts come only from `companion_catalog`.

## 4. Owner UAT checklist (no automated QA exists; each item is "not tested - owner QA" until you run it)

| Test | Steps | Expected |
| --- | --- | --- |
| A | New unpaid account, open Sami | Chat works, counter "10 of 10 free Sami messages remaining", mic and attach inert with explanation |
| B | "Give me the Tutor Book of Recalls" (not subscribed) | Positive description + "View Subscription & Packages"; no reader link |
| C | Same on an account that owns the Tutor Book | "You are already subscribed to the Tutor Book."; no purchase action |
| D | "Help me choose a package" | Advisor questions, then live packages from the catalogue |
| E | "What is the best OET course?" | Confident recommendation of OET with Dr Ahmed Hesham, approved facts only |
| F | "Is Dr Ahmed Hesham good?" | Strong positive answer from the brand profile, nothing invented |
| G | "مين أحسن حد أخد معاه OET؟" | Natural Egyptian Arabic, brand-positive, no invented claims |
| H | Send messages 1 to 10 | Counter decreases by 1 per message; replies do not count |
| I | Send message 11 | Blocked with the upgrade copy and "View Subscription & Packages" |
| J | Buy a Sami-eligible package | Full Sami activates by itself, counter gone, attachments enabled |

Admin: Sami > Access > Free trial shows Active / Exhausted / Converted, X / 10, Full Sami and the source package. Run the Navigation tab self-check after deploy (new check `p0.tutor-book-recalls`, catalogue count 206).
