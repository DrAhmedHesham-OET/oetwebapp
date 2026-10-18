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

- **Billing Ops page** (`app/admin/billing/page.tsx`, 3,446 lines) still has its own plan, add-on and
  coupon editors. They expose content scope, version history and hard delete that the Pricing editors
  lack, so those must be ported into Pricing before the duplicates are removed.
- **Provider key table inside `/admin/ai-pipelines`** and **AI keys in Runtime Settings** duplicate the
  Providers page; both write secrets, so they need a field-by-field check first. `/admin/ai-pipelines`
  stays a standalone page (backend alerts link to its `#ai-monitoring` anchor).
- **Kill-switches** are in three places (AI usage budget tab, Writing options, Runtime Settings).
- **Professions:** `/admin/taxonomy` and `/admin/signup-catalog` both edit professions. Data parity of
  their two backends is unverified, so they are not merged. Hard-coded profession lists in 8 files should
  move to `useProfessions` after that.
- **Papers:** the three preview pages and the Reading/Listening/Writing paper lists were not merged.
- **Permission tables:** `adminRoutePermissionMap` stays the single gate. Its dead keys are not pruned,
  because removing a key changes prefix inheritance for the routes under it.
- **Backend:** duplicate admin routes (coupons x3, products x5, notification templates x2, mock
  analytics x2, the 2,503-line `AdminEndpoints.cs`) are untouched; some may serve the mobile apps.
- **Not built:** the user/paper search endpoint, Home sparklines (needs trend data).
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
