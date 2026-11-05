# Pricing and package display + Listening Part C navigation (owner brief 5 Nov 2026)

Source: `OET_Pricing_and_Listening_PartC_Developer_Changes_05_Nov_2026_UPDATED.pdf`. Copy and UI only: no price, duration, allowance,
credit, eligibility or entitlement changes. Native apps (Capacitor Android/iOS, Tauri desktop) load the live web app, so one web deploy
reaches every client; the public website is a separate repo (`oetwebsite`).

## Pricing and packages

- **Retired line.** "No Assessment Credits Required" (and the checkout variant "Marking included - no assessment credits required")
  is gone from `lib/catalog-website-packages.ts`, `LearnerService.Checkout.cs`, the catalog seed, the two catalogue docs and, through
  migration `20270305090000_PricingAccessLabelsAndRecallsCopy`, every stored feature list (admin overlay, `BillingAddOns`,
  `BillingAddOnVersions`, `ContentPackages`). Older migrations keep the phrase as history.
- **Access in bold.** `lib/catalog-benefits.ts` `emphasiseAccess` bolds only the stored period ("90 Days" in "90 Days Access",
  "Permanent Access"); metadata chips emphasise any period, benefit lines only when they are about access. `AccessText`
  (`components/domain/catalog/access-text.tsx`) renders it on the plan card, detail drawer, subscriptions catalog, marketplace and
  ai-packages pages and the Ultimate card. `cardBenefits` keeps the access line on a compact card. Nothing is inferred from a tier name.
- **Lead benefit in bold.** A feature written "Lead - explanation" shows the lead bold (`splitLead`). No markdown reaches a card.
- **Headline.** A description whose first line is followed by a line break shows that line as the bold headline
  (`PackageDescription`, `splitHeadline`). Listening Recalls, TutorBook (GBP 45) and TutorBook add-on (GBP 32, active-enrolment
  wording; the eligibility gate in checkout is untouched) use it. The text is admin-editable in Admin > Billing > Pricing > Packages.
- **Recalls claims.** The web app already has the historical frequency badge, spelling practice, mini spelling test, persisted
  mistakes list, favourites and British-accent audio (`app/(learner)/recalls`); not re-tested here (owner QA).

## Listening Part C

- Standalone practice (`app/(learner)/listening/player/[id]/page.tsx`): the "Jump to" row is removed for Part C; the "Questions"
  selector is the only number navigation. Q37-Q42 from Extract 1 open the same "Lock Part C - Extract 1 and continue?" dialog as
  Next Section. The unanswered warning counts only the extract being locked (Q31-Q36). In Extract 2 the Q31-Q36 buttons are
  locked and Previous stops at Q37. The lock is remembered per attempt on the device (`lib/listening/part-c-lock.ts`) so a refresh
  or reopen resumes in Extract 2. Helper copy no longer says all Part C cards stay available.
- Full Exam (`app/(learner)/listening/paper/[paperId]/page.tsx`): same locked Q31-Q36 buttons and floor in Extract 2, same helper
  copy, and the confirmation lists the unanswered question numbers. Its lock already persists through the server `sectionCursor`.
- Not changed: audio handling, timers, scoring, the server rule that still accepts Part C answers for either extract.
