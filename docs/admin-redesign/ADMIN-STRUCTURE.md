# Admin panel structure (restructure of 18 Oct 2026)

Owner brief: a simple, visual, low-text admin panel with one home for each thing. This file is the
map for anyone adding or moving an admin page. Design rules stay in `DESIGN.md` and
`.github/instructions/admin-hallmark.instructions.md`; the learner redesign freeze in `AGENTS.md`
does not cover the admin panel, but admin work uses only today's design system.

## The shape

Six menu items (sidebar and phone bottom bar): **Home · Review · Content · People & Billing · AI · System**.
Under the menu every admin page shows one tab strip (at most 7 labelled tabs, then a "More" menu).
Each section has an overview page of plain tiles (`/admin/review`, `/admin/people`, `/admin/ai`,
`/admin/system`; Content uses `/admin/content`). Ctrl/Cmd+K searches every page the viewer may open.

| Section | Tabs | Hubs (one page, several tabs) |
|---|---|---|
| Review | Queue · Escalations · Calibration · Quality · Analytics · Private · SLA | `/admin/review/calibration`, `/admin/review/quality`, `/admin/review/analytics` |
| Content | Reading · Listening · Writing · Speaking · Mocks · Videos | `/admin/content/import`, `/admin/content/ai-draft` |
| People & Billing | Users · Readiness · Billing · Pricing · Orders · Payments · Freeze | `/admin/billing/pricing`, `/admin/billing/orders`, `/admin/billing/payments`, `/admin/billing/revenue`, `/admin/people/sponsors` |
| AI | Usage · Providers · Routing · Pipelines · Sami · Voice | `/admin/ai/sami`, `/admin/ai/routing` |
| System | Health · Audit · Security · Settings · Flags · Notices · Webhooks | `/admin/system/health`, `/admin/notifications/templates` |

## One list of pages: `lib/admin/registry.tsx`

Every static `app/admin/**/page.tsx` has one entry (`ov`, `tab`, `more`, `page` or `hid`). The menu, the
tab strip, the overview tiles and the search palette are all built from it. Rules:

- **Add a page** → add its entry. `pnpm run ship:gate` runs `scripts/admin/verify-admin-registry.mjs`
  and fails the push if a page has no entry, an entry points at a missing page, an href is registered
  twice, or a section has more than 7 tabs.
- **Permissions are not in the registry.** A page's permissions are always `adminRoutePermissionMap`
  (the route gate, `lib/admin-permissions.ts`), so the menu can never disagree with who may open it.
- `hid` = a redirect stub or the parent prefix of dynamic detail pages (kept so detail pages stay in
  their section). An href with a query (`/admin/ai/sami?view=usage`) is a deep link into a hub tab:
  searchable and listed on the overview, never in the strip.
- Top-bar titles come from `lib/admin-navigation.ts` (`getAdminPageTitle`).

## The hub pattern

A hub page renders existing pages as tabs, so nothing was rewritten:

1. `git mv` the old `page.tsx` to `components/admin/<area>/panels/<name>-panel.tsx` (default export kept).
2. The hub page (`HubTabs` in `components/admin/hub-tabs.tsx`) lazy-loads each panel with
   `next/dynamic` (the `import()` must be written inline in each call). The open tab is in the URL
   (`?view=`; Pricing uses `?tab=`).
3. Panels render inside `EmbeddedProvider` (`components/admin/embedded.tsx`): `PageHeader` and
   `AdminPageShell` then drop the title, breadcrumbs, padding and landmark, keeping action buttons.
4. Redirect every old URL in `next.config.ts` (exact paths, so dynamic detail pages stay), and update
   in-app links to the new tab.
5. **Permissions:** each `HubTab` can carry `permissions` (any-of) = the gate its old page had; the hub's
   own entry in `adminRoutePermissionMap` must be the **union**, and must be **explicit**: the
   section overview keys (`/admin/review`, `/admin/ai`, ...) are open to every admin, so a hub under
   them would otherwise inherit "any admin" by prefix.
6. Page intros (`PageHeader description`) show behind a small "i" popover (`InfoTip`), not as a paragraph.

## What was deliberately left alone (needs a decision or a careful port)

- **Billing Ops page** (`app/admin/billing/page.tsx`) no longer has plan, add-on or coupon editors: the
  Pricing editors are the only ones. What they gained from the old page: version history drawer
  (`catalog-version-history-drawer.tsx`), the OET 2026 field blocks, the content scope panel, typed `ARCHIVE`
  confirmation, a Redemptions card on the coupon page, and `diagnosticMockEntitlement` carried through plan
  saves. The coupon-variant field and the dead 409 conflict banner were dropped.
- **Provider keys have one home, AI Providers.** `/admin/ai-pipelines` shows a read-only summary (Test only)
  and stays a standalone page (backend alerts link to its `#ai-monitoring` anchor). Runtime Settings, Voice
  Design, Conversation settings and the Whisper block show key status and link to AI Providers; the dead
  Speaking AI Providers section and the AI Assistant master switch were removed. AI Providers has presets for
  the voice rows, and switching a `writing-claude-sub*` row off needs the typed `DISABLE CLAUDE MAX`.
- **Kill-switches** live on AI Usage > Budget; Writing options and Runtime Settings only point there. The
  Writing "AI Grading" toggle was removed (its server check is unreachable); the two coach switches are
  labelled legacy coach-check vs coach hints (V2).
- **Owner ruling (18 Oct 2026):** the Quota Plans editor lost its rollover, overage, allowed-features and
  allowed-models controls (stored values are sent back unchanged; usage is only counted). The Runtime
  Settings caps (coach cost cap and hint limits, AI tool-call and response-size caps, assistant context
  limits) and the Conversation realtime-STT budget, concurrency and free-tier limits were kept: they are
  safety limits, request-rate guards, dollar-spend guards or commercial limits, which AGENTS.md allows.
- **Professions:** merged into Signup Catalog (`/admin/signup-catalog?tab=professions`); `/admin/taxonomy`
  redirects there. They were different tables: `SignupProfessionCatalog` is canonical and `Professions` is a
  mirror kept in sync on boot. Force-delete now needs the profession archived first and removes the mirror
  row too. Hard-coded profession lists in 8 files should still move to `useProfessions`.
- **Papers:** the three preview pages and the Reading/Listening/Writing paper lists were not merged.
- **Permission tables:** `adminRoutePermissionMap` stays the single gate. Its dead keys are not pruned,
  because removing a key changes prefix inheritance for the routes under it.
- **Backend:** only the no-caller duplicates were deleted (`/v1/admin/coupons`, `/v1/admin/products`,
  `PUT /billing/catalog/presentation`, `POST /ai/credits/sweep-expired`, the escalation-stats file,
  notification-template GET/DELETE by id). Stripe promo codes, IAP, support cases, free samples, remote
  workers, notification rules and the AI data-repair tools were kept (some serve the mobile apps).
  `AdminEndpoints.cs` is now a 51-line shell plus six capability files (`AdminPeopleAccessEndpoints`,
  `AdminBillingOpsEndpoints`, `AdminContentCatalogEndpoints`, `AdminModuleAuthoringEndpoints`,
  `AdminConversationEndpoints`, `AdminPlatformOpsEndpoints`); routes, policies and handlers are unchanged.
- **Built since:** `GET /v1/admin/search` (people and papers in Ctrl+K) and the Home 7-day sparklines.
- The Speaking calibration list links to `/admin/calibration/speaking/<id>`, a page that does not exist.

## Known divergence

`app/admin/_design/admin-tokens.css` and `.admin-compact-theme` use a cool `#f8fafc` page and `#ffffff`
surface; `DESIGN.md` specifies a cream `#f7f5ef` / `#fffefb`. The admin look was kept as it is.

## Cleanup (done)

- 13 redirect-only pages and the disabled Recalls bulk-upload page are now plain redirects in `next.config.ts`
  (`/admin/analytics`, `/calibration`, `/recalls`, `/recalls/bulk-upload`, `/billing/wallet-tiers`, `/experts`,
  `/learners`, `/permissions`, `/roles`, `/onboarding`, and the old Speaking `mock-sets`, `role-play-cards`,
  `shared-resources`). `/admin/learners` keeps its dynamic study-plan page.
- The legacy role-play card editor (`/admin/content/speaking/role-play-cards/[id]` and its interlocutor and
  preview pages) is retired. Cards use the Speaking wizard (`/admin/speaking/cards/[id]`), which is the same
  card on the same API, and its Review step now also has Archive, Duplicate and Preview (`/admin/speaking/card-preview/[id]`).
  The AI draft and import flows open cards there; old URLs redirect.
- 22 pages lost their no-op bulk-action bars ("coming soon" or empty handlers) and their useless checkboxes;
  bars with real actions (Sami threads archive, vocabulary, content bulk operations, the managed tables) stay.
- The old menu tables (`adminNavGroups`, mobile nav lists) and `sidebarPermissionMap` are gone: the registry feeds
  the menu and `adminRoutePermissionMap` is the only permission source. The Content hub cards now show a card only
  when the viewer can open its page (they used the weaker sidebar map, which let every viewer see the new
  `?view=` import cards).
