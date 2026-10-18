# Admin page treatment (the standard for every admin page)

Owner decision, 18 Oct 2026: every remaining admin page gets the same four treatments, section by section.
Read `docs/admin-redesign/ADMIN-STRUCTURE.md` first (registry, hubs, permissions). This file is the checklist.
Nothing here changes what a page does: no API call, payload, permission, route, validation rule or state shape
changes. If a treatment would, skip it for that page and say so in your report.

## 1. Cut the wording

- `PageHeader description` is already shown behind a small "i". Keep it to one short sentence (about 90
  characters or fewer). Longer rules go in an `InfoTip` next to the thing they explain.
- Delete in-page helper paragraphs (`<p className="... text-admin-fg-muted">`) that repeat what the label, title or
  button already says. Convert the ones that carry a real rule, warning or consequence into an `InfoTip`
  (`components/admin/ui/info-tip.tsx`) beside the field or heading. One line per hint at most.
- Labels: 1-3 words. Buttons: a verb, 1-2 words. Empty states: one line. Section titles: 1-3 words.
  Toast text: short. Remove "Use this page to...", "Here you can...", "Note that..." style sentences.
- NEVER remove or weaken: confirmation text, error and validation messages, anything that prevents data loss or an
  irreversible action, privacy/consent/compliance text, the Speaking "Provisional" label and scoring notes,
  credit/entitlement wording, and any text a `data-testid`/accessibility label depends on. Keep `aria-label`s.
- Do not rewrite learner-facing copy that an admin edits (templates, package copy, notifications): only the admin
  chrome around it.

## 2. Tabs on long pages

- A page over about 500 lines, or any page with 3+ clearly separate sections, becomes 3-5 tabs (plain 1-2 word
  labels) using `HubTabs` (`components/admin/hub-tabs.tsx`, `?tab=`; pass `param="tab"`). Needs a `<Suspense>` above it
  (wrap the default export: `export default function Page() { return <Suspense fallback={null}><PageInner/></Suspense>; }`).
- Method (lowest risk): keep ONE component with all its state, hooks, handlers, loading and polling exactly as they
  are. Move the existing section JSX into `const xxxPanel = (...)` elements or small render functions and give
  `HubTabs` `render: () => panel`. Header, KPI strip and modals stay outside the tabs. Never call a hook inside
  `render`. If state or refs inside a section must survive tab switches, use the same "keep mounted" approach as
  `components/admin/people/user-detail-tabs.tsx`.
- Keep any permission gate: if a section was permission-gated, give the tab the same `permissions`.
- Add registry deep links in `lib/admin/registry.tsx`: `page('<section>', '/admin/<route>?tab=<id>', 'Label', 'keywords')`
  for each new tab (the static guard `scripts/admin/verify-admin-registry.mjs` strips the query). Dynamic `[id]`
  routes need none. Do not exceed 6 `tab(...)` entries per menu section; deep links are `page(...)`.

## 3. Summary tiles on list pages

- A list page that already loads rows with a status/state/type field gets one row of up to 4 tiles above the table:
  `KpiTile` (`components/admin/ui/kpi-tile.tsx`: `label`, `value`, `tone`, optional `href`/`hint`) or a `SegmentBar` /
  `RingStat` (`components/admin/ui/viz.tsx`). Compute from the data ALREADY on the page. Add NO new fetch, no new
  endpoint, no polling.
- Tones: `success` = healthy/done, `warning` = needs attention, `danger` = failed/overdue, `info`/`primary` =
  neutral highlights. Colour is never the only signal: every tile has a text label and value. 2-4 words per label.
- Skip pages that are forms, editors, detail pages, or have no meaningful status field. Do not add tiles to hub panels
  whose hub already shows a strip. When a page shows paginated rows, say "on this page" in the tile hint if the
  counts only cover the loaded page, or use a server total the page already has.

## 4. Tables: 4-6 columns

- Keep the identifying column, status, the 1-3 columns people sort/filter by, and the actions column. Move the rest
  to the row detail: an expandable row, or a `Drawer` (`components/ui`) opened from the row's primary cell. Never
  drop an action, a filter, a sort or a bulk action that does something. Never drop a column that is the only place a
  value is shown unless the same value appears in the row detail.
- Keep column ids, accessors and the data the table is fed. Do not change pagination, sorting or API usage.
- Remove duplicate columns (two columns showing the same fact) and columns that are always empty.

## Rules for everyone

- Use the admin kit only (`components/admin/ui/*`, admin tokens such as `text-admin-fg-muted`). The learner redesign is
  FROZEN: do not touch learner or expert screens, the learner shell or design tokens.
- Edit only. No build, tsc, lint, tests, dev server, installs, or state-changing git commands. You cannot compile, so
  re-read every edited file: every identifier imported or defined, JSX balanced, no hook after an early return, no
  reference to removed state. Type errors do not fail `next build` here, but unresolved imports and missing exports do.
- Shared files (`lib/admin/registry.tsx`, `next.config.ts`, `lib/admin-permissions.ts`) are edited by sibling agents:
  small targeted Edit calls only, re-read the exact lines first, never rewrite them whole. Do not rename or move
  pages. Do not add tests. Do not add AI quota, token cap, rollover or overage fields (AGENTS.md).
- A file you judge already clean (short, no helper text, small table) is left alone; say so in the report.
- Report under 250 words: per file what changed (wording / tabs / tiles / table), what was skipped and why, and the
  spots with compile risk.
