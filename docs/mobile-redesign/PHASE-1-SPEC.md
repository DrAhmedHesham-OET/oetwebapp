# Phase 1 implementation spec: learner mobile redesign

Binding contract: `docs/mobile-redesign/README.md`. This spec merges four mapping sections into one ordered plan:
- tokens, type, motion and themes
- shared primitives, gestures and feedback
- learner shell and navigation
- the Aurora auth port

It was written on 2026-10-11 from reading code only. Nothing in it has been built, run or tested. Every check in it runs on GitHub Actions.

---

## 1. Goal and binding rule

**Goal.** Bring the live learner app and the auth flow up to the approved prototype in `docs/mobile-redesign/prototype/`. Do it in small commits, each one shippable on its own. Phase 1 builds the foundations every later screen phase plugs into:
- tokens, type, motion and themes
- shared primitives, gestures and feedback
- the persistent learner shell and its navigation
- the Aurora sign-in flow

**Binding rule.** The README says: "the real app must match the prototype's UI/UX exactly or improve on it. It must never drop in quality." Every parity line in this spec reads "matches the prototype when …". An improvement is allowed only when it is listed in §1.5.

**Precedence when sources disagree:**
1. The prototype.
2. Backend contracts and the AGENTS.md OET domain invariants: scoring via `lib/scoring.ts` / `OetScoring`, entitlements and module gates, HTTP via `apiClient`. When the backend disagrees with the prototype's copy or rules, the backend wins and the deviation goes in §1.5.
3. `.github/instructions/frontend.instructions.md`: motion imports come from `motion/react`. Badge uses the `danger` variant and Button uses `primary`. Learner surfaces are light, with class-based dark mode via next-themes. App code never uses `prefers-color-scheme`.
4. `DESIGN.md`. It is updated to match the prototype in F1.

**Citation keys:**
- `index Lnnn` means `prototype/index.html`: tokens L6-35, shell CSS L37-353, runtime JS L692-1223.
- `auth-a Lnnn`, `gestures Lnnn`, `depth Lnnn`, `illustrations Lnnn`, `motivation Lnnn` and `ns Lnnn` (notifications-settings.js) mean `prototype/mod/*.js`.
- A bare `file.tsx Lnnn` is a repo path.

**Compute policy (AGENTS.md).**
- The local machine only reads, inspects, edits, commits and pushes.
- Builds, vitest, lint, tsc, Playwright and dependency resolution run only on GitHub Actions: `qa-smoke.yml` (`workflow_dispatch`) and `deploy.yml`. No dev server or local Docker either.
- "Tests" in each increment means tests that are written or updated in that commit and executed in CI.

### 1.1 Scope

**In scope:**
- Global tokens, type scale, motion presets and reduced motion.
- Dark mode and native chrome theme.
- Safe-area and viewport hygiene.
- The cross-tab session refresh fix.
- Shared primitives:
  - sheet and action sheet
  - toast and undo snackbar
  - cues
  - swipe and long-press gestures
  - segmented control, switch, pills and tiles
  - progress ring and bars, count-up
  - skeleton
  - illustrated empty, error and offline states
  - confetti and the level-up overlay
- The persistent learner chrome:
  - top bar, 5-tab bar, More sheet, desktop sidebar and AI button
  - focus mode, route transitions, pull to refresh
  - Android back
- The Aurora sign-in, register, verify, forgot, MFA, device and social-callback flows.

**Out of scope:**
- Admin, expert, sponsor and tutor shells. They keep `TopNav`, `Sidebar` and `BottomNav`, and change only where shared tokens reach them (Q2).
- Screen content for Home, Practice hub, exam players, Results, Notifications, Settings, Progress and Goals. Those phases consume the primitives built here.
- `/privacy`, `/terms`, `/account-deletion` and `/mfa/setup`. They keep `AuthScreenShell`.

### 1.2 Canonical names (merge decisions)

The four source sections used different names for the same thing. Use only the left-hand column.

| Concept | Canonical | Replaces (do not use) | Why |
|---|---|---|---|
| Prototype `--line` | `--color-border` (`border-border`) with the new value `#e2e0ea` / `#1f2b40` | `--color-line`, `border-line` | Existing token, used everywhere; the admin scope already overrides it (globals.css L329-339) |
| Soft tints | `--color-{success,warning,info,danger}-soft` | `--color-{green,amber,blue}-soft` | Matches the existing semantic names |
| 900px layout switch | `--breakpoint-desk: 56.25rem`, giving the `desk:` variant | `shell:`, `lg:` (for the sidebar/tab-bar/sheet switch) | One breakpoint. Media-query rem resolves at 16px, so `a11y-large-text` does not move it |
| Reduced motion in React | `useReducedMotionConfig()` from `motion/react` | `useReducedMotion()`, `useReducedMotionPreference()` | It is exported by framer-motion 12.40 (checked in `dist/index.d.ts`) and honours `<MotionConfig reducedMotion="always">` (accessibility-context.tsx L126). The 4 test files that mock `motion/react` each get one extra line (F2), which avoids importing auth-context into every UI primitive |
| Reduced motion outside React | `isMotionReduced()` in `lib/motion.ts` | (none) | Confetti, WAAPI pops, view transitions |
| Elevation | plain CSS vars `--shadow-card`, `--shadow-lift`, `--shadow-sheet`, `--shadow-cta` in `:root` / `:root.dark`, used as `shadow-(--shadow-card)` | `shadow-card` theme utility | Tailwind 4.1 inlines `@theme` shadow values into `shadow-*` utilities (verified in `tailwindcss@4.1.11` `chunk-4WXWQT6Y.mjs`: `r.get(["--shadow-x"])`), so a dark override would never apply |
| Bottom sheet | `components/ui/bottom-sheet.tsx` `BottomSheet`, built on Radix Dialog + motion drag | `components/ui/sheet.tsx` on vaul | vaul's curve `cubic-bezier(.32,.72,0,1)` and its 25%-of-height / 0.4 px/ms thresholds differ from the prototype's `.5s cubic-bezier(.22,1,.36,1)`, 120px and 0.6 px/ms. `@radix-ui/react-dialog` 1.1.15 is installed |
| Back/overlay stack | `lib/mobile/overlay-stack.ts`: `pushOverlay`, `closeTopOverlay` | `lib/mobile/back-stack.ts`, `pushBackHandler` | One module |
| Learner toast | `components/ui/toast.tsx`: `notify`, `notifyUndo`, `dismissUndo`, `FeedbackLayer` | a restyled sonner learner `Toaster` | Single slot, plus the snackbar above the tab bar. Admin sonner stays as it is |
| Cues | `lib/feedback/cue.ts` `cue(type)`, with the native map in P1 | the auth section's HEAVY-for-error map | One owner |
| Skeleton | `.skeleton-shimmer`, and `[data-loading="true"] .sk` for "skeletonise the real layout" | `.skel .sk` | The state lives in an attribute next to `aria-busy` |
| Bloom | `.app-bloom` element | `[data-learner-chrome]::before` | Same CSS in AppShell (F4) and LearnerChrome (S2) |
| Scroll-driven vars | `--shell-scroll`, `--shell-glass` | `--dp-scroll`, `--dp-glass`, `--glass` | |
| Route direction attribute | `html[data-nav-dir="fwd"\|"back"]` | `html[data-dir]` | |
| Sheet-open signal | `[data-sheet-open]` on sheet content, read with `body:has(...)` | `html.dataset.sheetOpen` | No counting when sheets stack |
| Snackbar offset | `calc(var(--bottom-nav-height) + 14px + var(--safe-area-inset-bottom))` | `--app-snack-bottom` | The shell already zeroes `--bottom-nav-height` where there is no tab bar |
| Entrance | `.rise` utility (`--i` gives a 55ms step) | `animate-rise` theme key | One definition |
| Count-up | `components/ui/count-up.tsx` with the P5 API | two drafts | |
| Pill text | `text-*-ink` tokens on soft fills | `text-success`, etc. | AA, see §1.5 |
| Shell mode | `getLearnerShellMode(pathname)` returns `'full' \| 'focus' \| null`; `html[data-shell-mode]` | | `null` is the prototype's "bare" |

### 1.3 Current state (verified file:line)

| Area | Today | Problem |
|---|---|---|
| Tokens `app/globals.css` | `@theme` L60-107. `:root` L384-401. `:root.dark` L403-419. `--color-border #d8e0e8`, dark `#1f2937`. Dark muted `#94a3b8`, dark lavender `#1e1b4b`. | Missing: `surface-2`, `on-primary`, soft and ink tints, dark status tones, bounce ease, radius/type/z tokens. Dark `--shadow-*` overrides (L414-417) never reach `shadow-*` utilities (they are inlined). |
| shadcn aliases | L199 `--color-primary-foreground: #fffefb`. L203 destructive-fg is fixed. | Dark primary `#a78bfa` with white text is about 2.9:1. |
| Type | No scale. 402 sub-12px uses across 160 learner/auth `.tsx` files (e.g. sidebar.tsx L222, L529). | |
| Fonts | `app/layout.tsx` L18-28: Manrope `--font-sans`; Fraunces `--font-display` without `opsz`. | |
| Press | `.pressable` L301-317, L426-427, L460-493: three runtime profiles (180/160/140ms). | Prototype has one profile: 220ms spring, .975. |
| Motion | `lib/motion.ts` L8-74, L129-211: springs settle in about 150-220ms; Capacitor gets less motion. | Prototype `.rise` is .55s, 14px, .985, with a 55ms step. |
| Reduced motion | globals.css L616-651 and L704-723 zero durations but not delays. 42 `useReducedMotion()` calls in 33 files read only the OS. | The in-app toggle leaks stagger delays, width/stroke animations and JS count-ups. |
| Skeleton | `components/ui/skeleton.tsx` L13, L21, L37: `animate-pulse` on `bg-border/80`. | |
| Backdrop | `app-shell.tsx` L79-85: 3 `blur-3xl` blobs (violet, info, amber). globals.css L509-550: orange body bloom plus a grid veil. | |
| Focus / scrollbars | Focus offset is 3px (L565-568). Scrollbars show. | |
| Safe area | `:root` L396-399: `env()` with no fallback. 20 learner plus 11 admin/expert raw `env(safe-area-inset-*)` uses bypass the Android bridge (`lib/mobile/runtime.ts` L90-115). | |
| Theme | `components/theme-provider.tsx` L10: `defaultTheme="light"`, enableSystem. `theme-toggle.tsx` L32: 2-state, no crossfade. | |
| Native chrome | `runtime.ts` L52-58, L130-143: status bar follows `prefers-color-scheme`. L133, L186, L207 write inline `colorScheme`. | Picking Light on a dark OS gives dark native controls and light status icons. |
| Android back | `runtime.ts` L288-296: `history.back()` or `exitApp()`. | Navigates away under an open modal, drawer or sheet. |
| Overlays | `components/ui/modal.tsx`: `Modal` (centred) and `Drawer` (side only). No bottom sheet. vaul is only in `components/admin/ui/drawer.tsx` (0 importers). | |
| Toasts | `app/providers.tsx` L142 mounts the admin sonner `<Toaster/>` for everyone. 8 learner pages plus `mobile-runtime-bridge.tsx` import `sonner`. Legacy `Toast` in `alert.tsx` L79-115 has 131 files. | |
| Haptics | `lib/mobile/haptics.ts` L17-31: native only, no user setting, 26 call sites. | |
| Primitives | Button L32-46: `rounded-lg font-medium`, `whileHover` 1.02 (L130). Card L30-35: `rounded-2xl shadow-sm`. Tabs L83: one shared `layoutId` across instances. Progress L25-91: no gradient or marker. Empty/Error L9-72: dashed box. No switch, segmented control or sheet. | |
| Shell mounting | 205 `page.tsx` files each render `LearnerDashboardShell`. 88 `loading.tsx` files render a bare `PageSkeleton`. | The chrome remounts on every navigation. Route motion never runs (`AnimatePresence initial={false}` inside the remounting shell). |
| Shell props | `AppShellProps.backHref` / `subtitle` are declared (L28-29) but never destructured. | 56 pages pass `backHref` and 13 pass `subtitle`; both are ignored. |
| Bottom nav | `sidebar.tsx` `learnerMobileNavItems` L150-158: 7 items. `BottomNav` L489-554: `grid-cols-7 text-[10px]`. | |
| Desktop sidebar | 104px `NavRail` at `lg` (1024px) under a 96px header, with a collapse toggle. | Prototype: 252px sidebar at 900px. |
| Top nav | `top-nav.tsx` L309-436: PNG logo, hamburger dialog (L438-575). Display name falls back to `'User'`. | |
| AI button | `AiAssistantWidget.tsx` L21-25: `fixed bottom-6 right-6 z-50`, on every route including exams. | |
| z-index | Tokens exist only for overlay 40, modal 50, drawer 60, popover 70, toast 80. | Nothing for tab bar, FAB, snackbar, celebration or tour. |
| `--bottom-nav-height` | `4.75rem` (L387). Consumers: `app-shell.tsx` L160/L207 (learner and non-learner), `auth-guard.tsx` L80, `top-nav.tsx` L454, `alert.tsx` L96, `app/private-speaking/page.tsx` L835. | |
| Auth | Each page renders its own `AuthScreenShell` (SCSS, 1253 lines, no dark rules). Lucide social icons. Generic error block. Register validates `onTouched`. Zod password `min(8)` vs backend 10+. Register success URL carries personal data. Reset code is in the URL. Arrival redirects re-fire on success. | See A1-A7. |
| Session refresh | `lib/auth-client.ts` L330-345 dedupes per tab only. The backend burns the token family on rotated-token reuse (`AuthService.cs` L418-448). `lib/api/client.ts` L215-284 turns a 401 into `not_authenticated` without retry. | Two tabs refreshing at once sign the user out everywhere. |
| Biometrics | `lib/mobile/biometric-auth.ts` calls `verifyIdentity()`, which the v7 plugin does not have. | It always fails, but it has no callers today, so the fix ships with A7. |

### 1.4 Prototype-only bits (not ported)

- The toolbar, jump chips, notes panel, "States gallery" More item, Desktop/Theme demo toggles and demo data (index).
- In auth:
  - The Prototype button and popover: `.aa-pbtn`, `.aa-pop`, `CHIPS`, the "Simulate offline" switch (auth-a L451-466, L725-731, L1338-1352). The real `online`/`offline` events still drive the banner.
  - Demo logic:
    - the wrong-password 3-tries counter (L1249-1255)
    - routing any email containing "mfa" to two-step (L1257)
    - `000000` always rejected (L1170)
    - `DEMO_EMAIL` and the "Amira"/"AK" fallbacks
    - `nameOf()` mfa stripping
    - the `wait()` delays
    - the 1100ms fake social connect
    - the `[data-aa-doc]` toasts
    - `NOTES`, `registerScreen`, `OET.go`, `--aa-h` measuring
- Prototype XP thresholds. The server's `ComputeLevel` is authoritative.

### 1.5 Deliberate deviations (equal or better; each one is checked at parity review)

| # | Prototype | Ships | Reason |
|---|---|---|---|
| D1 | `.tab` label 11.5px; ring caption 11px | 12px (`text-micro`) | 12px floor |
| D2 | green/amber/blue text on soft pills at 2.2, 2.8 and 4.4:1 | `text-*-ink` tokens, 5.0-5.8:1 | WCAG AA |
| D3 | ring gradient hard-coded `#7c3aed→#2563eb` | Home and results ring: `var(--color-primary)→var(--color-info)`, so dark becomes `#a78bfa→#60a5fa` | Dark mode |
| D4 | px font sizes | rem (px ÷ 16), so `html.a11y-large-text` scales them. Geometry stays px | Accessibility |
| D5 | password "8+" | 10+ with mixed case, a digit and a symbol (`PasswordPolicyOptions.cs` L12-21) | Backend (Q8) |
| D6 | mobile number and exam date marked "(optional)" | required (`AuthService.cs` L112, L117-126) | Backend (Q7) |
| D7 | 8 target countries, 25 dial codes | the backend's 10 countries; 245 dial codes from `lib/countries.ts` | Backend |
| D8 | "N tries left" | no count (the backend returns a generic error during lockout) | Backend, security |
| D9 | undo snackbar 4000 or 5000ms | 5000ms, paused while hovered or focused | Accessibility |
| D10 | toast 2200ms | `min(6000, max(2200, chars × 55))` ms | Readability of wrapped text |
| D11 | whole sheet `touch-action:none` | `pan-y` on the scroll area; `none` only on the handle and header | 15 More tiles overflow at 360×640 |
| D12 | phone top bar always shows the brand | routes with `backHref` show a back icon button and the title | iOS has no hardware back |
| D13 | bell opens the Notifications screen | phones navigate to `/notifications`; desktop keeps the popover | No context switch on desktop |
| D14 | no search or streak in the desktop top bar | `GlobalSearch` and streak badges kept at `desk:` | Feature parity with today |
| D15 | `navigator.vibrate` only | native builds use `@capacitor/haptics` | iOS |
| D16 | LTR transitions only | mirrored under `html[dir="rtl"]` | Locale `ar` |
| D17 | auth lockup `cy` 34-44px | plus `var(--safe-area-inset-top)` | Notch and edge-to-edge |
| D18 | 3 social buttons | 1-3 columns from the provider catalog; hidden when it is empty | Real data |
| D19 | social callback / device verify have no pane | Aurora panes with the same primitives | Coverage |
| D20 | auth form fixed height | `.aa-x` auto-expands while the native keyboard is open | 667px phones |

---

## 2. Increments

### 2.0 Order, dependencies and the ship loop

| # | Commit | Depends on | Visible change |
|---|---|---|---|
| F1 | `feat(tokens): prototype colour, elevation, radius, type and z tokens` | none | border tone, dark tones |
| F2 | `fix(motion): in-app reduce-motion is honoured everywhere` | F1 | reduced-motion users only |
| F3 | `feat(motion): prototype motion presets and single press profile` | F2 | entrance and press timing |
| F4 | `feat(ui): prototype surfaces: shimmer, bloom, glass, hidden scrollbars, focus, brand font` | F1, F3 | backdrop, skeletons, scrollbars |
| F5 | `fix(mobile): safe-area vars and dynamic viewport height everywhere` | F1 | Android edge-to-edge only |
| F6 | `fix(auth): cross-tab refresh lock and central 401 retry` | none | fewer forced sign-outs |
| F7 | `fix(mobile): native chrome follows app theme; Android back closes overlays` | F1 | Android status bar and back |
| P1 | `feat(feedback): cue map, haptics and sound settings` | F2 | Settings → Accessibility gets 2 toggles |
| P2 | `feat(ui): learner toast and undo snackbar` | P1 | learner toasts restyled |
| P3 | `feat(ui): prototype button and card press, on-primary sweep, pills and tiles` | F1, F3 | global learner buttons and cards |
| P4 | `feat(ui): bottom sheet and action sheet` | F7, P1, P3 | mobile filters become a sheet |
| P5 | `feat(ui): segmented control, switch, progress ring/bars, count-up; tabs pill fix` | P1, P3 | progress visuals |
| P6 | `feat(ui): illustrated empty, error and offline states` | P2, P3 | 64 pages via `AsyncStateWrapper` |
| P7 | `feat(gestures): swipe rows, long-press and hints on study plan and notifications` | P2, P4 | study plan and notification centre |
| P8 | `feat(feedback): confetti bursts and level-up overlay` | P1; **Q5** | mark-all-read burst |
| S1 | `feat(shell): learner shell route policy and nav data` | none | none |
| S2 | `feat(shell): persistent LearnerChrome: tab bar, More sheet, top bar, sidebar, AI button` | F1-F7, P1-P4, S1 | the new shell |
| S3 | `feat(shell): directional route transitions` | S2 | slides |
| S4 | `feat(shell): top-bar frost, bloom parallax, pull to refresh; remove dead learner nav` | S2 | depth |
| S5 | `chore(ui): 12px type floor in chrome plus ratchet test` | S4 | small labels |
| A1 | `feat(auth): Aurora shell and sign-in (welcome/login/locked)` | F1, F4, F6, P1, P2, P6 (`useOnline`) | sign-in |
| A2 | `feat(auth): Aurora register 1-3 and created` | A1 (P8 for confetti) | register |
| A3 | `feat(auth): verify-email inside the Aurora shell` | A2 | verify |
| A4 | `feat(auth): Aurora forgot-password flow` | A1 | reset |
| A5 | `feat(auth): Aurora MFA, device verify and social callback` | A1 | 2FA, device |
| A6 | `chore(auth): remove dead auth components` | A2-A5 | none |
| A7 | `feat(mobile): biometric quick unlock` | A1; **Q10** | native cold start |

The auth track (A*) can run in parallel with the shell track (S*) once P6 has landed.

**Ship loop for every increment** (AGENTS.md Ship-It):
1. Edit.
2. Run `pnpm run ship:gate`.
3. Stage explicit paths only (never `git add -A`, `.env*` or `.impeccable/`) and commit.
4. Make the repo public, then `git push origin main`.
5. Watch `Build & Deploy (web + API)` for this SHA (`pnpm run ship:watch`).
6. On failure: `--log-failed`, fix, repeat, with at most 3 loops.
7. Make the repo private.
8. Confirm `https://app.oetwithdrhesham.co.uk/api/health`, `https://api.oetwithdrhesham.co.uk/health/ready` and `/health/live`, and that the VPS image tags contain the SHA.

Tests named below run in `qa-smoke.yml` (`workflow_dispatch`), dispatched while the repo is public. A failing check is fixed by a follow-up commit.

---

### F1 · Tokens

**Changes.** All of these are in `app/globals.css` unless noted.

**a. Existing `@theme` (L60-107):**
- L74: `--color-border: #e2e0ea;`
- L75: `--color-border-hover: color-mix(in srgb, #7c3aed 30%, #e2e0ea);`
- Reword the L99-100 comment to: "`--ease-spring` for transitions and layout. `--ease-bounce` only for elements of 64px or less (tab icon, tick, option key, badge, switch thumb, FAB, qdots). Never on containers, cards or sheets."

**b. New block after L107.** It is `static` so every variable is emitted even when it is referenced only from plain CSS (aurora.css, illustration.css), SCSS or inline styles.
```css
@theme static {
  --color-surface-2: #f3f0fa;
  --color-on-primary: #ffffff;
  --color-success-soft: #dcf5ec;
  --color-warning-soft: #fdf0dc;
  --color-info-soft: #e3ecfd;
  --color-success-ink: color-mix(in srgb, #10b981 55%, #0f172a);
  --color-warning-ink: color-mix(in srgb, #d97706 60%, #0f172a);
  --color-info-ink: color-mix(in srgb, #2563eb 80%, #0f172a);
  --color-danger-ink: color-mix(in srgb, #ef4444 72%, #0f172a);
  --color-scrim: rgb(7 11 22 / 0.45);

  --ease-bounce: cubic-bezier(0.34, 1.56, 0.64, 1);
  --ease-accelerate: cubic-bezier(0.55, 0, 0.75, 0.2);

  --radius-key: 10px;  --radius-seg: 12px;   --radius-icon: 14px; --radius-tile: 15px;
  --radius-control: 16px; --radius-row: 18px; --radius-list: 20px; --radius-card: 24px;
  --radius-dock: 26px; --radius-sheet: 30px;

  --text-micro: 0.75rem;
  --text-eyebrow: 0.75rem; --text-eyebrow--letter-spacing: 0.12em; --text-eyebrow--font-weight: 800;
  --text-caption: 0.78125rem;
  --text-meta: 0.8125rem;
  --text-label: 0.84375rem; --text-label--font-weight: 800;
  --text-body: 0.9375rem; --text-body--line-height: 1.5;
  --text-title: 1.0625rem; --text-title--font-weight: 800;
  --text-h2: 1.125rem; --text-h2--letter-spacing: -0.01em; --text-h2--font-weight: 800;
  --text-h1: 1.625rem; --text-h1--line-height: 1.15; --text-h1--letter-spacing: -0.02em; --text-h1--font-weight: 800;
  --text-h1-lg: 2rem; --text-h1-lg--line-height: 1.15; --text-h1-lg--letter-spacing: -0.02em; --text-h1-lg--font-weight: 800;
  --text-brand: 1.75rem; --text-brand--line-height: 1.12; --text-brand--letter-spacing: -0.015em; --text-brand--font-weight: 600;
  --text-brand-lg: 2.25rem; --text-brand-lg--line-height: 1.12; --text-brand-lg--letter-spacing: -0.015em; --text-brand-lg--font-weight: 600;
  --text-display: 3.25rem; --text-display--line-height: 1; --text-display--letter-spacing: -0.03em; --text-display--font-weight: 800;

  --breakpoint-desk: 56.25rem;
  --container-content: 73.75rem;

  /* stacking: existing overlay 40 < modal 50 < drawer 60 < popover 70 < toast 80 */
  --z-chrome: 30; --z-fab: 34; --z-tabbar: 35; --z-hint: 36; --z-snackbar: 38;
  --z-action-scrim: 55; --z-celebration: 90; --z-tour: 95;
}
```
The small text sizes leave out `--line-height` on purpose. `var(--text-x--line-height)` is then invalid, so the line height is inherited (1.5), as in the prototype.

**c. `@theme inline` (L189-206):**
- L199 becomes `--color-primary-foreground: var(--color-on-primary);`
- L203 becomes `--color-destructive-foreground: var(--color-on-primary);`
- Add:
```css
  --color-danger-soft: color-mix(in srgb, var(--color-danger) 14%, var(--color-surface));
  --font-brand: var(--font-display), Georgia, 'Times New Roman', serif;
```

**d. `:root` (L384-401):**
- The safe-area lines become `env(safe-area-inset-*, 0px)`.
- Leave `--bottom-nav-height` alone (S2 owns it).
- Add:
```css
    --dock-clearance: 110px;
    --shadow-card: 0 1px 2px rgb(15 23 42 / 0.05), 0 8px 24px -12px rgb(15 23 42 / 0.12);
    --shadow-lift: 0 2px 4px rgb(15 23 42 / 0.06), 0 18px 36px -16px rgb(76 29 149 / 0.28);
    --shadow-sheet: 0 -20px 40px -20px rgb(15 23 42 / 0.35);
    --shadow-cta: 0 10px 22px -12px var(--color-primary);
    --bloom-a: rgb(124 58 237 / 0.16); --bloom-b: rgb(16 185 129 / 0.10); --bloom-c: rgb(37 99 235 / 0.10);
```

**e. `:root.dark` (L403-419):**
- Change: muted `#9aa8bc`, border `#1f2b40`, border-hover `color-mix(in srgb, #a78bfa 30%, #1f2b40)`, lavender `#241b46`.
- Add:
```css
      --color-surface-2: #162036; --color-on-primary: #12091f;
      --color-success: #34d399; --color-success-soft: #0f2e25; --color-success-ink: #34d399;
      --color-warning: #fbbf24; --color-warning-soft: #33270f; --color-warning-ink: #fbbf24;
      --color-danger: #f87171;  --color-danger-ink: #f87171;
      --color-info: #60a5fa;    --color-info-soft: #14233d;    --color-info-ink: #60a5fa;
      --shadow-card: 0 1px 2px rgb(0 0 0 / 0.4), 0 8px 24px -12px rgb(0 0 0 / 0.6);
      --shadow-lift: 0 2px 4px rgb(0 0 0 / 0.4), 0 18px 36px -16px rgb(124 58 237 / 0.45);
      --bloom-a: rgb(167 139 250 / 0.14); --bloom-b: rgb(52 211 153 / 0.07); --bloom-c: rgb(96 165 250 / 0.08);
```

**f. `.hover-primary:hover` (L792):** colour becomes `var(--color-on-primary) !important`.

**g. `DESIGN.md`:**
- Header line: "Binding contract: docs/mobile-redesign/README.md. The prototype wins over this file."
- §2 colour rows: Border Mist `#e2e0ea`; Soft Dark Border `#1f2b40`; add surface-2, on-primary, soft and ink tints, dark status tones, dark muted and lavender.
- §3: the type scale below and the 12px floor.
- §4: button 16px radius, 48px tall, weight 800; card 24px with `--shadow-card`; motion values from F3, with bounce allowed for elements of 64px or less.
- §6: remove "faint grid veil".

**Token reference (prototype → app).**

| Prototype var | Light | Dark | App token |
|---|---|---|---|
| `--canvas` | `#f7f5ef` | `#07111d` | `--color-background-light` (unchanged) |
| `--surface` | `#fffefb` | `#0f172a` | `--color-surface` (unchanged) |
| `--surface-2` | `#f3f0fa` | `#162036` | `--color-surface-2` |
| `--ink` | `#0f172a` | `#e5eef9` | `--color-navy` (unchanged) |
| `--muted` | `#526072` | `#9aa8bc` | `--color-muted` |
| `--line` | `#e2e0ea` | `#1f2b40` | `--color-border` |
| `.press:hover` border (index L137) | violet 30% in line | `#a78bfa` 30% in `#1f2b40` | `--color-border-hover` |
| `--violet` / `--violet-deep` | `#7c3aed` / `#6d28d9` | `#a78bfa` / `#8b5cf6` | `--color-primary` / `-dark` (unchanged) |
| `--lavender` | `#ede9fe` | `#241b46` | `--color-lavender` |
| `--on-violet` | `#ffffff` | `#12091f` | `--color-on-primary` |
| `--green` / soft | `#10b981` / `#dcf5ec` | `#34d399` / `#0f2e25` | `--color-success` / `-soft` |
| `--amber` / soft | `#d97706` / `#fdf0dc` | `#fbbf24` / `#33270f` | `--color-warning` / `-soft` |
| `--red` / soft (illustrations L18) | `#ef4444` / red 14% in surface | `#f87171` / same formula | `--color-danger` / `-soft` |
| `--blue` / soft | `#2563eb` / `#e3ecfd` | `#60a5fa` / `#14233d` | `--color-info` / `-soft` |
| scrim (index L337) | `rgb(7 11 22 / .45)` | same | `--color-scrim` |
| `--bloom-a/b/c` | see d | see e | `--bloom-a/b/c` |
| confetti (index L753) | `#7c3aed #2563eb #10b981 #f59e0b` | same | `motionTokens.celebrate.colors` (F3) |

| Ink token | Contrast (light on soft / on surface) | Contrast (dark) |
|---|---|---|
| success-ink | 5.3 / 6.0 | 7.6 / 9.3 |
| warning-ink | 5.8 / 6.4 | 8.8 |
| info-ink | 5.6 / 6.6 | 6.2 |
| danger-ink | 5.0 / 6.0 | 6.4 |

Rule: tone colours (`text-success` and so on) are for icons, bars and rings. Text on soft fills or on the surface uses `text-*-ink`. Violet text is already fine: 4.8:1 on lavender, 5.2:1 on canvas. These ratios were worked out by hand; confirm them with a tool at parity.

**Type roles:**

| Utility | Size / lh / tracking / weight | Prototype role |
|---|---|---|
| `text-micro` | 12 | `.pill`, tab label, credit label, `.saved` |
| `text-eyebrow` | 12 / – / .12em / 800 | `.eyebrow` (add `uppercase text-primary`) |
| `text-caption` | 12.5 | `.note`, `.moreitem`, part meta |
| `text-meta` | 13 | muted meta, `.field label` |
| `text-label` | 13.5 / 800 | `.link`, `.seg button` |
| `text-body` | 15 / 1.5 | body, `.btn` (800) |
| `text-title` | 17 / 800 | top-bar title, question stem |
| `text-h2` | 18 / – / -.01em / 800 | `.h2` |
| `text-h1` / `text-h1-lg` | 26 / 32, 1.15, -.02em, 800 | `.h1` (32 at `desk:`) |
| `text-brand` / `-lg` + `font-brand` | 28 / 36, 1.12, -.015em, 600 | `.h1.dp-brand` (depth L31-33) |
| `text-display` | 52 / 1 / -.03em / 800 | result score (index L312) |

Inputs stay at 16px (`text-base`) so iOS does not zoom. Reading passages are 15.5px/1.7 and the letter editor 16px/1.7; those are arbitrary values in the player phases. Use `tabular-nums` on every number and `text-balance` on h1. Icons: 20px default (`size-5`, stroke 2, round caps), 16px inline or timer, 14px inside pills.

**Radii by prototype class:**

| Radius | Used by |
|---|---|
| key 10 | `.opt .key`, `.check` |
| seg 12 | seg button and knob, `.timer` |
| icon 14 | `.iconbtn`, `.avatar`, `.toast` |
| tile 15 | `.tile` (44px) |
| control 16 | `.btn`, `.input`, `.seg`, `.search`, `.credit` |
| row 18 | `.task`, `.opt`, `.part`, `.fab` |
| list 20 | `.paper`, `.moreitem`, `.tab`, `.tabpill` |
| card 24 | `.card` |
| dock 26 | `.tabbar` |
| sheet 30 | sheet; 28 when floating on desktop |

Pills use `rounded-full`.

**Spacing rhythm** (no new tokens; the Tailwind 4px scale covers it):
- Gutter: 16px on phone, 28px at `desk:`.
- Card padding: 16-18px.
- Gaps: stack 14px (`gap-3.5`); section 12px with 22px above each section; list 8px; chip 6px.
- Content: max width 1180px (`max-w-content`). Sidebar 252px.
- Dock: inset 12px, bar 66px, top edge 78px above the safe area. Content bottom clearance is 110px plus the safe area. FAB is 52px at `bottom: 96px + safe`, `right: 18px`.

**Tests (CI).** None new. Existing snapshot or class assertions that pin `#d8e0e8` or `border-border` values must be updated if CI flags them.

**Parity:**
- [ ] Matches the prototype when canvas, surface, surface-2, ink, muted and border sampled in DevTools equal the table above in both themes.
- [ ] Matches when the card hover border computes to the 30% violet mix.
- [ ] Matches when a soft pill's background equals `--*-soft` and its ink text measures 4.5:1 or better (D2).
- [ ] Matches when `/admin` keeps `#e4e7ec` / `#1f2937` borders (the `.admin-compact-theme` override at L329-339 still wins).

---

### F2 · Honest reduced motion

**Changes:**
- **42 call sites in 33 files.** Swap `useReducedMotion()` for `useReducedMotionConfig()` from `motion/react` (`grep -rn "useReducedMotion()" app components hooks contexts lib`). It is a drop-in with the same `boolean | null` return. Examples:
  - `components/ui/motion-primitives.tsx` L3, 46, 99, 117, 151 (keep the hydration guard at L54)
  - `button.tsx`, `accordion.tsx`, `alert.tsx`, `empty-error.tsx`, `form-controls.tsx`, `modal.tsx`, `stepper.tsx`, `tabs.tsx`
  - `components/layout/app-shell.tsx` L73, `sidebar.tsx` L312/L491, `top-nav.tsx` L231
- **The four `vi.mock('motion/react', …)` factories** each get `useReducedMotionConfig: () => false`:
  - `app/listening/player/[id]/__tests__/audio-resume.test.tsx` L98
  - `app/listening/player/[id]/__tests__/cbla-fidelity.test.tsx` L87
  - `app/vocabulary/flashcards/page.test.tsx` L32
  - `components/domain/vocabulary/VocabLookupPopover.test.tsx` L16
- **`lib/motion.ts`:** add
  ```ts
  /** Non-React check: in-app toggle (html.a11y-reduce-motion) or OS setting. */
  export function isMotionReduced(): boolean {
    if (typeof document === 'undefined') return false;
    return document.documentElement.classList.contains('a11y-reduce-motion')
      || window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  }
  ```
  A `matchMedia` query from JS is how the OS setting reaches non-React code. The no-`prefers-color-scheme` rule is about colour; reduced motion via matchMedia is already used in the codebase.
- **`contexts/accessibility-context.tsx` L120-125:** correct the comment. `MotionConfig reducedMotion="always"` stops transform and layout animations and makes `useReducedMotionConfig()` true. It does not affect `useReducedMotion()`, width, `strokeDashoffset` or JS animations. Those must check the hook or `isMotionReduced()`.
- **globals.css reduced-motion blocks (L626-633 and L712-719):** add `animation-delay: 0s !important; transition-delay: 0s !important;` to both `*` rules, plus `::view-transition-group(*), ::view-transition-old(*), ::view-transition-new(*) { animation: none !important; }`. This matches the prototype's .01ms durations, zero delays, single iteration and no smooth scroll (index L350-353).

**Tests (CI):** the existing suites, with the four mocks updated.

**Parity:**
- [ ] Matches the prototype when, with only the in-app toggle on (OS off), no list item waits for its stagger delay and no bar or ring animates its width or stroke.
- [ ] Matches when the same holds with only the OS setting on.

---

### F3 · Motion presets and one press profile

**`lib/motion.ts`:**
```ts
export const motionTokens = {
  duration: { instant: 0.12, fast: 0.16, base: 0.22, slow: 0.28, hero: 0.36,
    slide: 0.38, route: 0.42, knob: 0.45, sheet: 0.5, rise: 0.55, fill: 1.1, ring: 1.4, ringHero: 1.8, countUp: 1.2, countUpHero: 1.7 },
  ease: { standard: [0.22, 1, 0.36, 1], subtle: [0.32, 0, 0.2, 1], entrance: [0.16, 1, 0.3, 1], exit: [0.4, 0, 1, 1],
    bounce: [0.34, 1.56, 0.64, 1], accelerate: [0.55, 0, 0.75, 0.2], countUp: [0.33, 1, 0.68, 1] },
  spring: { /* unchanged: route, section, item, overlay */ },
  stagger: { step: 0.055, cap: 0.55, sheetStep: 0.035, sheetBase: 0.08, fillStep: 0.12, fillBase: 0.2 },
  distance: { route: 16, list: 14, section: 14, item: 14, overlay: 4, slide: 26 },
  scale: { route: 0.992, list: 0.985, section: 0.985, item: 0.985, overlay: 0.985 },
  press: { card: 0.975, button: 0.96, icon: 0.92, tab: 0.85, fab: 0.9, option: 0.98 },
  celebrate: { colors: ['#7c3aed', '#2563eb', '#10b981', '#f59e0b'] },
} as const;
```
- `motionRuntimeProfiles` (L52-74): all three runtimes get `{ distanceScale: 1, scaleScale: 1, durationScale: 1, staggerStep: 0.055, staggerCap: 0.55 }`. Keep the machinery so call signatures do not change.
- `list`, `section`, `item` specs (L140-174): `transition: { duration: 0.55, ease: standard }`.
- `getMicroTap` → `{ scale: 0.96, transition: { duration: 0.2, ease: standard } }`.
- `getMicroHover` → `{ y: -1, transition: { duration: 0.22, ease: standard } }`.
- `getCelebrateMotion` → initial `{ opacity: 0, scale: 0.3 }`, animate `{ opacity: 1, scale: 1 }`, exit `{ opacity: 0, scale: 0.9 }`, `{ duration: 0.5, ease: bounce }`.
- `getCollapseTransition` → `{ duration: 0.42, ease: standard }`.
- `getFadeSwitchTransition` → `{ duration: 0.32, ease: standard }`.
- `getProgressFillTransition` → `{ duration: 1.1, ease: standard }`.
- New `getFillDelay(i, reduced) => reduced ? 0 : 0.2 + 0.12 * i`.
- `route` and `overlay` are unchanged (S3 and P4 own them).

**`app/globals.css` press:**
- In `html`: `--pressable-transition-duration: 220ms; --pressable-active-scale: 0.975;`. Delete `--page-enter-*`.
- Delete the per-runtime pressable and page-enter overrides (L462-465, L483-486) and the Capacitor `:active` rule (L489-493). Keep the `--surface-blur` lines.
- `.pressable` becomes:
```css
  .pressable { transition: transform var(--pressable-transition-duration, 220ms) var(--ease-spring), box-shadow 250ms ease, border-color 250ms ease, background-color 200ms ease, color 200ms ease; }
  @media (hover: hover) and (pointer: fine) { .pressable:hover { transform: translateY(-1px); } }
  .pressable:active { transform: scale(var(--pressable-active-scale, 0.975)); }
```
  The hover shadow and border belong to `Card hoverable` (P3), not `.pressable`, because tabs use `.pressable` too.
- Delete dead CSS with no `.tsx` references: `.gpu-accelerated` (L215), `.page-enter` and its keyframes (L378-380, L604-614), `.card-hover-subtle` (L474-479), `.mobile-stack`/`.mobile-full-width`/`.mobile-card-view` (L285-299). Grep each name before deleting.

**Prototype timing reference** (consumers in later increments use these exact values):

| Behaviour | Value | Source |
|---|---|---|
| `.rise` | .55s spring from `translateY(14px) scale(.985)` and opacity 0; delay `--i × 55ms` | index L133-134 |
| More-sheet items | `.rise` .5s; delay `i×35ms + 80ms` | L346 |
| Action-sheet rows | `.rise` .45s; delay `i×40ms + 60ms` | L1062 |
| Card press | transform .22s spring; shadow and border .25s; active .975; hover -1px + lift + violet border | L135-137 |
| Button / icon / tab svg / FAB / option / switch thumb press | .96 (.2s) / .92 (.18s) / .85 / .9 (.3s bounce) / .98 / .88 | L160, L93, L105, L108, L272, ns L152 |
| Tab icon active | .35s bounce, `translateY(-1px) scale(1.12)` | L102-104 |
| Seg knob, tab pill, toast | .45s spring | L106, L175-176 |
| Bottom sheet | .5s spring, `translateY(105%)`; closes on a drag over 120px or speed over .6px/ms; scrim `1 - dy/400` | L339-342, L1035 |
| Route | .42s spring; forward: old to `-12%`, new from `+16%` | L138-146 |
| Question slide | .38s spring, 26px | L275-277 |
| Bar fill | width 1.1s spring; delay `i×120 + 200ms` | L171, L781 |
| Ring | stroke-dashoffset 1.4s (home) / 1.2s (goal) / 1.8s (result) spring | L197, L309 |
| Count-up | 1200ms (result 1700ms), easeOutCubic | L759, L779, L997 |
| Grade pop | .7s bounce from `scale(0) rotate(-30deg)` at 1500ms | L314-316, L998 |
| Celebratory pop | .5s bounce from `scale(.3)` | ns |
| Fade-switch / collapse | .32s (`translateY(-6px)`) / height .42s spring | L1007, L1009 |
| Shimmer | 1.1s linear infinite | L182-183 |
| Bloom drift | 18s ease-in-out infinite alternate to `translate3d(3%,-2%,0) scale(1.05)` | L82-83 |
| Long-press | 480ms; cancels after 8px; feedback `.96→1.02→1` over 320ms bounce | L1145-1153 |
| Swipe | threshold 72, max 160, rubber band ×.35, axis lock at 10px and 1.3×, spring back .4s, fly-out 280ms accelerate, then collapse 320ms spring | L1106-1128, gestures L200-202 |
| Toast | .45s spring from `translate(-50%,-140%)`; 2200ms (D10) | L176, L746 |

**Tests (CI):**
- `lib/motion.test.ts`:
  - L64-69: delay(4) becomes 0.22; cap 0.55.
  - L71-91 and L247-286: assert the runtimes are equal (they are no longer "progressively tighter").
  - L100-108 and L207-218: hover gives `y: -1`; tap gives `0.96`.
  - L124-131: celebrate gives scale 0.3 with a bounce tween.
  - L144-147: collapse 0.42.
  - L170-176: fade-switch 0.32 with standard ease.
  - L183-187: progress 1.1.
  - Add a test for `getFillDelay`.
- `tests/e2e/shared/mobile-motion-consistency.spec.ts`: L56-58 `140ms` becomes `220ms`; delete L60-63 (page-enter).

**Parity:**
- [ ] Matches the prototype when content enters 14px low at .985 scale over .55s, with items 55ms apart (cap .55s), on web and in the Android app alike.
- [ ] Matches when cards scale to .975 on press and lift 1px only on mouse hover.

---

### F4 · Surfaces: shimmer, bloom, glass, hidden scrollbars, focus, brand font

**`app/globals.css` new utilities** (in `@layer utilities`, following the file's convention). Keyframes and animation tokens go at the top level.
```css
  .rise { animation: rise 0.55s var(--ease-spring) both; animation-delay: calc(var(--i, 0) * 55ms); }

  .skeleton-shimmer, [data-loading="true"] .sk { position: relative; overflow: hidden; color: transparent !important;
    background: var(--color-surface-2) !important; border-color: transparent !important; box-shadow: none !important; }
  [data-loading="true"] .sk * { visibility: hidden; }
  .skeleton-shimmer::after, [data-loading="true"] .sk::after { content: ""; position: absolute; inset: 0; transform: translateX(-100%);
    background: linear-gradient(100deg, transparent 20%, color-mix(in srgb, var(--color-surface) 70%, transparent) 50%, transparent 80%);
    animation: shimmer 1.1s linear infinite; }

  .app-bloom { position: absolute; inset: -20%; z-index: -1; pointer-events: none;
    background: radial-gradient(40% 30% at 15% 10%, var(--bloom-a), transparent 70%),
                radial-gradient(35% 30% at 90% 25%, var(--bloom-c), transparent 70%),
                radial-gradient(40% 35% at 60% 95%, var(--bloom-b), transparent 70%);
    translate: 0 clamp(-140px, calc(var(--shell-scroll, 0) * -0.18px), 0px); /* depth L22; S4 sets --shell-scroll */
    animation: drift 18s ease-in-out infinite alternate; }

  .glass-bar { background: color-mix(in srgb, var(--color-background-light) 78%, transparent);
    backdrop-filter: blur(calc(14px + var(--shell-glass, 0) * 10px)) saturate(1.4);
    -webkit-backdrop-filter: blur(calc(14px + var(--shell-glass, 0) * 10px)) saturate(1.4); }
  .glass-dock { background: color-mix(in srgb, var(--color-surface) 82%, transparent); border: 1px solid var(--color-border);
    box-shadow: var(--shadow-lift); backdrop-filter: blur(18px) saturate(1.6); -webkit-backdrop-filter: blur(18px) saturate(1.6); }

  .native-scroll, .native-scroll * { scrollbar-width: none; -ms-overflow-style: none; }
  .native-scroll::-webkit-scrollbar, .native-scroll *::-webkit-scrollbar { width: 0; height: 0; display: none; }

  .pb-dock { padding-bottom: calc(var(--dock-clearance) + var(--safe-area-inset-bottom)); }
  .focus-glow { transition: border-color .2s, box-shadow .2s; }
  .focus-glow:focus-within { border-color: var(--color-primary); box-shadow: 0 0 0 4px color-mix(in srgb, var(--color-primary) 18%, transparent); }

@theme static {
  --animate-pop: pop 0.7s var(--ease-bounce) both;
  --animate-bump: bump 0.55s var(--ease-bounce);
  @keyframes pop { from { transform: scale(0) rotate(-30deg); } }
  @keyframes bump { 40% { transform: scale(1.16); } }
}
@keyframes rise { from { opacity: 0; transform: translateY(14px) scale(0.985); } }
@keyframes shimmer { to { transform: translateX(100%); } }
@keyframes drift { to { transform: translate3d(3%, -2%, 0) scale(1.05); } }

/* Route view transitions. No effect until S2 sets view-transition-name: screen and S3 sets data-nav-dir. */
::view-transition-old(screen), ::view-transition-new(screen) { animation-duration: .42s; animation-timing-function: var(--ease-spring); }
html[data-nav-dir="fwd"]::view-transition-old(screen)  { animation-name: vt-out-left; }
html[data-nav-dir="fwd"]::view-transition-new(screen)  { animation-name: vt-in-right; }
html[data-nav-dir="back"]::view-transition-old(screen) { animation-name: vt-out-right; }
html[data-nav-dir="back"]::view-transition-new(screen) { animation-name: vt-in-left; }
html[dir="rtl"][data-nav-dir="fwd"]::view-transition-old(screen)  { animation-name: vt-out-right; }
html[dir="rtl"][data-nav-dir="fwd"]::view-transition-new(screen)  { animation-name: vt-in-left; }
html[dir="rtl"][data-nav-dir="back"]::view-transition-old(screen) { animation-name: vt-out-left; }
html[dir="rtl"][data-nav-dir="back"]::view-transition-new(screen) { animation-name: vt-in-right; }
@keyframes vt-out-left  { to   { opacity: 0; transform: translateX(-12%); } }
@keyframes vt-in-right  { from { opacity: 0; transform: translateX(16%); } }
@keyframes vt-out-right { to   { opacity: 0; transform: translateX(12%); } }
@keyframes vt-in-left   { from { opacity: 0; transform: translateX(-16%); } }
```

**Base controls (L552-568) become:**
```css
  :where(button, a, [role="button"], [role="tab"], [role="switch"], label) { -webkit-tap-highlight-color: transparent; touch-action: manipulation; -webkit-user-select: none; user-select: none; }
  :where(.prose, [contenteditable="true"]) :where(a, label) { -webkit-user-select: text; user-select: text; }
  :where(input, textarea, select) { min-width: 0; -webkit-tap-highlight-color: transparent; touch-action: manipulation; }
  :focus-visible { outline: 2px solid var(--color-primary); outline-offset: 2px; }
```

**Backdrop (L509-550):**
- `body::before` gets the three `.app-bloom` gradients, static (no animation).
- Delete the dark `body::before` override (L538-543); the bloom vars flip by themselves.
- Delete `body::after` and the grid veil (L525-532, L545-550).

**`components/ui/skeleton.tsx`:**
- L13, L21, L37: replace `bg-border/80 dark:bg-border/50 motion-safe:animate-pulse motion-reduce:animate-none` with `skeleton-shimmer`.
- L50, L74: `rounded-[24px] border-border` becomes `rounded-card border-border`.
- Keep `role="status"` and `aria-busy`.

**`components/layout/app-shell.tsx`:**
- L79-85: replace the three blur divs with `<div className="app-bloom" aria-hidden />` inside the existing wrapper. Radial gradients are cheaper than `blur-3xl` on mobile GPUs.
- Add `native-scroll text-body` to the learner roots only (L88 when not admin, and L125). Admin and expert keep their scrollbars.

**`app/layout.tsx` L24-28:** `Fraunces({ subsets: ['latin'], variable: '--font-display', display: 'swap', axes: ['opsz'] })`. Brand text uses `font-brand`, and `font-optical-sizing: auto` is the default.

**Glass recipes** (applied by S2, P4 and the players):
- Top bar: `.glass-bar`.
- Dock: `.glass-dock`.
- Exam header: canvas 84% with `blur(14px)`.
- Exam footer: surface 88% with `blur(14px)`.

**Tests (CI):** none new. Update any test asserting `animate-pulse` on `Skeleton`.

**Parity:**
- [ ] Matches the prototype when placeholders are surface-2 blocks with a 100° sweep every 1.1s (static with reduced motion).
- [ ] Matches when three blooms (violet top-left, blue top-right, green bottom) drift over 18s and no grid veil shows.
- [ ] Matches when no scrollbar shows on learner or auth surfaces at any width, and `/admin` still shows them.
- [ ] Matches when the focus ring is a 2px violet outline with 2px offset.
- [ ] Matches when brand headlines render in Fraunces with the `opsz` axis present in the font request.

---

### F5 · Safe-area and viewport hygiene

**Changes.** Raw `env(safe-area-inset-*)` ignores the Android inset bridge (`runtime.ts` L90-115). Replace each one with `var(--safe-area-inset-*)`, keeping the `max()`/`calc()` shape. For example, `pb-[max(0.5rem,env(safe-area-inset-bottom))]` becomes `pb-[max(0.5rem,var(--safe-area-inset-bottom))]`.

Learner and shared files (20 occurrences):
- `components/ui/modal.tsx` L289, L307, L467
- `components/ui/alert.tsx` L96
- `components/shell/StaleBuildGuard.tsx` L97, `ShellControls.tsx` L62, `ForcedUpdateOverlay.tsx` L63
- `components/marketing/app-download-promo.tsx` L106
- `components/domain/writing/WritingReadingWindowOverlay.tsx` L206, L268; `SubmitBar.tsx` L43
- `components/domain/speaking/SpeakingConsentBanner.tsx` L154
- `components/domain/readiness-forecast-simulator.tsx` L42
- `components/domain/listening/NotePanel.tsx` L162
- `components/cart/CartDrawer.tsx` L83
- `app/speaking/task/[id]/page.tsx` L1015, L1080, L1116
- `app/onboarding/page.tsx` L127
- `components/auth/auth-screen-shell.module.scss` L1190 (`env(safe-area-inset-top, 1.25rem)` becomes `var(--safe-area-inset-top)`)

Viewport height: `min-h-screen` / `h-screen` become `min-h-[var(--app-viewport-height,100dvh)]` / `h-[…]` in:
- `components/layout/app-shell.tsx` L45
- `components/layout/sidebar.tsx` L362
- `components/auth/auth-guard.tsx` L184
- `app/error.tsx` L18, `app/practice/error.tsx` L18, `app/onboarding/error.tsx` L18
- `app/not-found.tsx` L5, `app/support/page.tsx` L9

Admin and expert follow-up, left to their owners and excluded by the test:
- `app/admin/writing/{scenarios,mistakes,lessons,drills,canon}/page.tsx`
- `app/admin/private-speaking/page.tsx` L854, `app/expert/private-speaking/page.tsx` L725
- `components/admin/ui/{drawer,dialog,alert-dialog}.tsx`
- `components/domain/listening/admin/PartANotesEditor.tsx` L167

**Tests (CI):** new `tests/lint/no-raw-safe-area-env.test.ts`. It walks `app/`, `components/` and `lib/` (excluding `app/admin`, `app/expert`, `components/admin` and `components/domain/**/admin`) and fails on `env(safe-area-inset` anywhere except `app/globals.css`.

**Parity:**
- [ ] Matches the prototype when, on Android edge-to-edge, the onboarding footer, speaking task bars, writing submit bar and modals clear the gesture bar exactly as on iOS.
- [ ] Matches when error and 404 pages fill the visual viewport with the keyboard closed and open.

---

### F6 · Cross-tab session refresh and central 401 retry

**`lib/auth-storage.ts`:** add
```ts
export function adoptVolatileSession(session: AuthSession, persistence: AuthPersistence): void {
  volatileSessionRecord = { persistence, session }; // memory only: no storage write, cookie or broadcast
}
```

**`lib/auth-client.ts`** (replaces `refreshSessionDeduped` at L330-345):
```ts
const AUTH_LOCK = 'oet-auth-refresh';
const authChannel = typeof window !== 'undefined' && 'BroadcastChannel' in window ? new BroadcastChannel('oet-auth') : null;
authChannel?.addEventListener('message', ({ data }) => {
  if (data?.type === 'session') adoptVolatileSession(data.session, data.persistence);           // another tab rotated
  if (data?.type === 'signed-out') { clearStoredSession(); redirectToSignInAfterSessionLoss(); } // no re-broadcast
});

function refreshSessionDeduped(): Promise<AuthSession> {
  if (inflightRefresh) return inflightRefresh;
  const before = loadStoredSessionRecord()?.session ?? null;
  const run = async () => {
    const latest = loadStoredSessionRecord();
    // Another tab refreshed while we waited for the lock: reuse it instead of presenting a rotated token (family burn, AuthService.cs L418-448).
    if (latest && latest.session !== before && latest.session.accessToken
        && !isExpiredOrCloseToExpiry(latest.session.accessTokenExpiresAt)) return latest.session;
    const session = await refreshSessionInternal(latest?.session.refreshToken);
    authChannel?.postMessage({ type: 'session', session, persistence: latest?.persistence ?? 'local' });
    return session;
  };
  // ponytail: without navigator.locks (iOS < 15.4) this falls back to per-tab dedupe, i.e. today's behaviour.
  const promise = (navigator.locks ? navigator.locks.request(AUTH_LOCK, run) : run())
    .finally(() => { if (inflightRefresh === promise) inflightRefresh = null; });
  inflightRefresh = promise;
  return promise;
}

export async function refreshAfterUnauthorized(): Promise<boolean> {
  try {
    const session = await refreshSessionDeduped();
    saveStoredSession(session, loadStoredSessionRecord()?.persistence ?? 'local');
    return true;
  } catch (error) {
    if (!isTransientRefreshFailure(error)) { clearStoredSession(); redirectToSignInAfterSessionLoss(); }
    return false;
  }
}
```
- The callers `ensureFreshSession` (about L379) and `reissueSessionAfterVerification` (about L441) drop the token argument. The forced re-issue after verification still works, because `before === latest` makes it refresh.
- `signOut()` (L648): after `clearStoredSession()`, call `authChannel?.postMessage({ type: 'signed-out' })`.
- On web, the refresh token is the shared httpOnly `oet_rt` cookie. `navigator.locks` alone stops the burn; BroadcastChannel saves the extra rotation and signs other tabs out together.

**`lib/api/client.ts` `apiRequest`:** add `skipAuthRetry?: boolean` to the options. Before building the `ApiError` for `!response.ok`:
```ts
if (response.status === 401 && !options?.skipAuthRetry && loadStoredSession() && await refreshAfterUnauthorized()) {
  return apiRequest<T>(path, init, { ...options, skipAuthRetry: true }); // one retry; auth rejected it before the handler ran
}
```
With no stored session (public pages), the 401 is thrown as today.

**Tests (CI):**
- `lib/__tests__/auth-client.test.ts`:
  - (a) Two concurrent `ensureFreshSession()` calls, with a serial `navigator.locks` mock and the broadcast handler invoked, send exactly one `/v1/auth/refresh`.
  - (b) `signOut` posts `signed-out`.
- New `lib/api/__tests__/client-401.test.ts`:
  - A 401 refreshes, then retries once with the new bearer.
  - A second 401 does not loop.
  - With no session, there is no refresh.

**Parity / acceptance:**
- [ ] Two tabs with an expired access token both load the dashboard, only one `/v1/auth/refresh` is sent, and neither tab is signed out.
- [ ] Signing out in one tab sends the other to `/sign-in`.

---

### F7 · Native chrome follows the app theme; Android back closes overlays

**`lib/mobile/runtime.ts`:**
- Replace `getPreferredColorScheme()` (L52-58) with `const getAppliedColorScheme = () => document.documentElement.classList.contains('dark') ? 'dark' : 'light';`.
- Delete the inline `style.colorScheme` writes (L133, L186, L207). They override `:root.dark { color-scheme: dark }`.
- Replace the `prefers-color-scheme` listener (L204-211) with:
  ```ts
  let lastScheme = getAppliedColorScheme();
  const themeObserver = new MutationObserver(() => {
    const s = getAppliedColorScheme();
    if (s !== lastScheme) { lastScheme = s; document.documentElement.dataset.colorScheme = s; void syncNativeChrome(); }
  });
  themeObserver.observe(document.documentElement, { attributes: true, attributeFilter: ['class'] });
  cleanup.push(() => themeObserver.disconnect());
  ```
  next-themes `enableSystem` already flips `.dark` when the OS changes, so the observer covers both the in-app toggle and the OS. The colours stay `#07111d` / `#f7f5ef`.
- Back button (L288-296). The first line becomes `if (closeTopOverlay()) return;`. Then:
  - If `canGoBack && history.length > 1`: `runRouteTransition('back', () => history.back())` (until S3 lands, plain `history.back()`).
  - Else, if `getLearnerShellMode(location.pathname)` is non-null and the path is not `/`: `location.replace('/')`. This is the Android tab-app convention (Home before exit), and it lands together with S1.
  - Else `exitApp()`.

**New `lib/mobile/overlay-stack.ts`:**
```ts
const stack: Array<() => void> = [];
export function pushOverlay(close: () => void): () => void {
  stack.push(close);
  return () => { const i = stack.lastIndexOf(close); if (i !== -1) stack.splice(i, 1); };
}
/** Android back: close the top registered overlay, else Escape any open aria-modal (Radix and vaul listen for it). */
export function closeTopOverlay(): boolean {
  const close = stack.at(-1);
  if (close) { close(); return true; }
  if (!document.querySelector('[aria-modal="true"]')) return false;
  (document.activeElement ?? document.body).dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
  return true;
}
```
Register it in:
- `components/ui/modal.tsx` `Modal` and `Drawer` open effects (L245-265, L402-419): `const pop = pushOverlay(() => onCloseRef.current());`, with `pop()` in the cleanup.
- `components/domain/ai-assistant/AiAssistantPanel.tsx`: `useEffect(() => pushOverlay(onClose), [])`.

Exam pages later register their "Leave the test?" guard the same way.

**`components/ui/theme-toggle.tsx`:** export the crossfade helper used by this toggle, the temporary More tile (S2) and the future Settings segmented control (System/Light/Dark, ns L518-542, L621-627):
```ts
export function switchTheme(setTheme: (t: string) => void, next: 'system' | 'light' | 'dark', reduced: boolean) {
  if (reduced || !document.startViewTransition) return setTheme(next);
  document.startViewTransition(() => flushSync(() => setTheme(next))); // default root crossfade, like ns L626
}
```
Keep `disableTransitionOnChange` (theme-provider.tsx L11). `defaultTheme` stays `"light"` until Q1 is answered.

**Tests (CI):**
- `lib/__tests__/mobile-runtime.test.ts`:
  - Adding `.dark` calls `setStyle({ style: Style.Light })` and `setBackgroundColor({ color: '#07111d' })`.
  - Back with a registered overlay closes it and does not navigate.
- New `lib/__tests__/overlay-stack.test.ts`: LIFO order, removal, and `false` when nothing is open.

**Parity:**
- [ ] Matches the prototype when choosing Light on a dark-OS Android phone gives dark status-bar icons on `#f7f5ef` and light native controls, and Dark gives the reverse on `#07111d`.
- [ ] Matches when theme changes crossfade (instantly with reduced motion).
- [ ] Matches when Android back with any modal, drawer or AI panel open closes it first.

---

### P1 · Feedback core: cues, haptics and sound settings

**New `lib/feedback/cue.ts`.** A plain module with browser guards; it never throws.
```ts
export type Cue = 'tap' | 'select' | 'swipe' | 'success' | 'error' | 'chime' | 'levelup';
export function cue(type: Cue): void;
export function setSoundEnabled(on: boolean): void;    // default false
export function setSoundSuppressed(on: boolean): void; // Speaking/Listening call this while the mic records
```

Cue map (index L1087-1102, verbatim tones and vibration; native mapping is D15):

| cue | tones (Hz / s) | web `navigator.vibrate` | native `@capacitor/haptics` |
|---|---|---|---|
| tap | 660/.04 | 8 | impact LIGHT |
| select | 740/.05 | 10 | impact LIGHT |
| swipe | 520/.05, 640/.05 | 12 | impact MEDIUM |
| success | 660/.08, 880/.14 | [12,40,18] | notification SUCCESS |
| error | 300/.14 | [30,40,30] | notification ERROR |
| chime | 880/.1, 1320/.28 | 20 | impact MEDIUM |
| levelup | 523/.09, 659/.09, 784/.09, 1047/.24 | [15,30,15,30,40] | notification SUCCESS |

Sound engine:
- One lazy `AudioContext`; `resume()` it when suspended.
- Sine oscillator. Gain goes `0.0001 → 0.12` in 10ms, then `→ 0.0001` at `d`. Stop at `t+d+.02`. The next tone starts at `t += d*.85`.
- On first use, set `navigator.audioSession.type = 'ambient'` when it exists (Safari 17+), so cues mix with the learner's music and respect the silent switch.

**`lib/mobile/haptics.ts`:**
- Add `let enabled = true; export function setHapticsEnabled(on: boolean)`.
- `runHapticAction` (L17) returns early when `!enabled`. This one line gates all 26 existing call sites.
- Add `export function triggerCueHaptic(type: Cue)` holding the vibrate table and native map above. Import `Cue` type-only, so there is no runtime cycle.

**`contexts/accessibility-context.tsx`:**
- `AccessibilityPreferences` (L19-31) gains `soundEffects: boolean` (default false) and `haptics: boolean`. Coerce haptics with `source.haptics !== false`, so it is on by default.
- `applyToDocument` (L63-74) calls `setSoundEnabled(prefs.soundEffects); setHapticsEnabled(prefs.haptics)`. The localStorage mirror applies them before first paint.

**`app/settings/[section]/page.tsx`:**
- `FieldConfig` gains `defaultValue?: boolean`.
- `fieldValue` for a toggle (L585-589) becomes `rawValue === undefined ? Boolean(field.defaultValue) : Boolean(rawValue)`. Without this, the default-on haptics toggle would read Off.
- Add after `reduceMotion` (L372-381):
  - `soundEffects`: "Sound effects", "Soft sounds for answers, streaks and results", `Volume2`.
  - `haptics`: "Haptics", "Gentle vibrations, in the installed app", `Vibrate`, `defaultValue: true`.
- No backend change: `MergeJsonSection` (`LearnerService.cs` L8435) stores any key in `AccessibilityJson`.

**Where cues fire.** Consumers call these; *auto* means the primitive fires it itself.

| Event | Cue |
|---|---|
| Tab or nav tap, opening More | tap |
| Segmented change *(auto)*, switch flip *(auto)*, answer select, radio change | select |
| Long-press opens *(auto)* / swipe first arms *(auto)* / swipe commits *(auto)* | select / tap / swipe |
| Action-sheet row *(auto)*, snackbar Undo *(auto)*, level-up close *(auto)* | tap |
| Task done, daily goal closed, mark all read, retry succeeded, auth win | success |
| Retry failed, invalid submit, rejected code | error |
| Result reveal: pass gives chime, otherwise tap (pass test from `lib/scoring.ts`) | chime / tap |
| Level-up opens *(auto)* | levelup |

**Tests (CI):** `lib/feedback/__tests__/cue.test.ts`:
- With haptics off, `navigator.vibrate` is not called.
- With sound off, no `AudioContext` is constructed.
- When suppressed, no sound plays.

**Parity:**
- [ ] Matches the prototype when the tones and vibration patterns equal the table.
- [ ] Matches when sound is off and haptics on by default, both toggles apply immediately and persist across reloads, and native builds use Capacitor haptics.

---

### P2 · Learner toast and undo snackbar

**New `components/ui/toast.tsx`.** `'use client'`, about 90 lines, a single-slot store via `useSyncExternalStore`.
```ts
export function notify(text: string, opts?: { icon?: LucideIcon; cue?: Cue }): void;
export function notifyUndo(text: string, onUndo: () => void | Promise<void>, opts?: { icon?: LucideIcon; durationMs?: number }): void;
export function dismissUndo(): void;
export function FeedbackLayer(): JSX.Element; // mounted once in app/providers.tsx after <Toaster /> (L142), inside AccessibilityProvider
```
Sonner is not used for learners: its fixed 356px width, internal 600px breakpoint and stacking model conflict with a content-width single slot and a snackbar above the tab bar. The admin `<Toaster/>` stays as it is.

**Status toast** (index L176-177, L743-747):
- Position: `fixed left-1/2 top-[calc(14px+var(--safe-area-inset-top))] z-(--z-toast)`.
- Box: `w-max max-w-[calc(100%-32px)] flex gap-2 bg-navy text-background-light px-4 py-2.5 rounded-icon text-sm font-bold text-center` (ink on canvas; flips in dark). The text wraps.
- Icon: `Check`, 16px, by default.
- Motion: from `{ x: '-50%', y: '-140%' }` to `{ x: '-50%', y: 0 }`, `{ duration: .45, ease: standard }`.
- Single slot: a new `notify` replaces the text and restarts the timer.
- Duration: D10.

**Undo snackbar** (gestures L61-70, L145-167; ns L113-122):
- Placement on phones: `fixed left-4 right-[84px] bottom-[calc(var(--bottom-nav-height)+14px+var(--safe-area-inset-bottom))] z-(--z-snackbar)`. The right inset clears the FAB.
- Placement at `desk:`: `desk:left-auto desk:right-6 desk:bottom-6 desk:w-[380px]`.
- Box: `min-h-14 rounded-row bg-navy text-background-light shadow-(--shadow-lift) pl-3.5 pr-1.5 py-1.5 text-sm font-bold leading-[1.35] overflow-hidden flex items-center gap-2.5`. Icon 18px at `opacity-80`.
- Undo button: `min-h-11 px-3.5 rounded-[13px] bg-[color-mix(in_srgb,var(--color-background-light)_14%,transparent)] hover:bg-[color-mix(in_srgb,var(--color-background-light)_24%,transparent)] text-lavender font-extrabold text-sm`, `RotateCcw` 16px, `active:scale-[.94]` over .2s spring.
- Drain bar: `absolute inset-x-0 bottom-0 h-[3px] bg-primary origin-left`, animating scaleX 1→0 linearly over the duration. It pauses (`animation-play-state`) with the timer while the snackbar is hovered or focused (D9).
- Enter: opacity 0, y 24, scale .96 → none over .5s spring (opacity .25s).
- Duration 5000ms. `usePathname()` changes call `dismissUndo()`.
- Undo: hide, `cue('tap')`, then `await onUndo()`.
- Server undo rule: await the original request's promise before calling the inverse endpoint.
- Accessibility: one `role="status" aria-live="polite"` region is always mounted, and its text is set after mount (gestures L162).

**Migration in this commit.** `toast` and `toast.success` become `notify(...)`; `toast.error(t)` becomes `notify(t, { icon: AlertCircle, cue: 'error' })`. Files:
- `app/listening/dictation/page.tsx`
- `app/listening/pronunciation/page.tsx`, `app/listening/pronunciation/review/page.tsx`
- `app/reading/vocab/{page,lists/page,review/page}.tsx`
- `app/recalls/{favourites,words}/page.tsx`
- `components/mobile/mobile-runtime-bridge.tsx` L133-145

The legacy `Toast` in `alert.tsx` stays for admin and expert; learner screens move to `notify` as they are rebuilt.

**Tests (CI):** `components/ui/__tests__/toast.test.tsx`:
- A second `notify` replaces the first.
- Undo calls its handler once and hides the snackbar.

**Parity:**
- [ ] Matches the prototype when the toast drops from 14px below the safe area over 450ms spring as an ink pill with a check, wraps within the screen minus 32px, replaces any current toast and is never under the notch.
- [ ] Matches when the snackbar rises 14px above the tab bar, its violet bar drains over 5s, Undo restores, and leaving the page dismisses it. At 1280 it sits bottom-right at 380px.

---

### P3 · Button and card press, on-primary sweep, pills and tiles

**`components/ui/button.tsx`:**
- Base (L73): `rounded-lg font-medium` becomes `rounded-control [font-weight:var(--btn-weight,800)]`.
- `primary` (L32): `bg-primary text-on-primary shadow-(--shadow-cta) hover:bg-primary-dark`. Drop `dark:bg-violet-700 dark:hover:bg-violet-600`. Contrast: dark at rest 7.2:1, dark hover 4.6:1, light hover 7.1:1.
- New variant `soft` (the prototype `.btn.ghost`): `bg-surface-2 text-navy`. The existing transparent `ghost` stays.
- Sizes (L43-45):
  - `lg`: `min-h-12 px-[18px] text-body`
  - `md`: `min-h-11 px-4 text-sm`
  - `sm`: unchanged
- Motion (L130-131): remove `whileHover` (the prototype has no hover scale, and scaling blurs text). `whileTap={{ scale: .96 }}` with `transition={{ duration: .2, ease: motionTokens.ease.standard }}`.
- Export `iconButtonClassName = 'grid size-10 place-items-center rounded-icon border border-border bg-surface transition-transform duration-[180ms] ease-spring active:scale-[.92]'`. It is reused by sheet close, the top bar and the focus header.

**`components/ui/card.tsx` L30-35:**
- Base: `rounded-card border border-border bg-surface text-navy shadow-(--shadow-card)`.
- `hoverable` (the prototype `.press`): `pressable hover:shadow-(--shadow-lift) hover:border-border-hover`. Tailwind v4 `hover:` is already gated on `(hover: hover)`.
- Export `cardPressClassName` with that same string, for task, paper and action rows.

**Admin scope.** Add to `.admin-compact-theme` (globals.css L329): `--radius-control: 0.5rem; --radius-card: 1rem; --btn-weight: 500;`. Admin buttons and cards stay pixel-identical, because the radius utilities read the vars at runtime. `/expert` has no scope class (Q2).

**On-primary sweep** (mechanical codemod over non-admin files):
- `bg-primary … text-white` (236 pairs in 135 files) becomes `text-on-primary`.
- Solid status fills with white text get the same swap: `bg-danger` (10), `bg-info` (12), `bg-warning` (10), `bg-success` (2).

Without this, dark fills with white text drop to about 2.5:1 after F1. Ship P3 soon after F1.

**New `components/ui/pill.tsx`:** `Tone = 'violet' | 'green' | 'amber' | 'blue' | 'red'`.
- `Pill` (index L164-167): `inline-flex items-center gap-1.5 rounded-full px-2.5 py-1 text-micro font-extrabold whitespace-nowrap`, icon 14px.
- `IconTile` (L168-169): `size-11 rounded-tile` with a 20px icon; `size={36}` gives `size-9 rounded-seg` with an 18px icon (`.ns-tile`). Both `grid place-items-center flex-none`.
- Tone pairs (background / text, with D2 ink):
  - violet: `bg-lavender text-primary`
  - green: `bg-success-soft text-success-ink`
  - amber: `bg-warning-soft text-warning-ink`
  - blue: `bg-info-soft text-info-ink`
  - red: `bg-danger-soft text-danger-ink`
- Tile icons use the tone colour (`text-success` etc.); only text uses ink.

Use direct imports; do not add new components to `components/ui/index.ts`.

**Tests (CI):** update any Button or Card class-snapshot tests CI flags.

**Parity:**
- [ ] Matches the prototype when primary `lg` is 48px with 16px radius, weight 800 and a violet glow, scales to .96 on press with no hover scale, and dark primary is `#a78bfa` with `#12091f` text.
- [ ] Matches when cards are radius 24 with the card shadow, and hoverable cards lift 1px with shadow-lift and the violet-tinted border on mouse hover only.
- [ ] Matches when pills are 12px/800 with 4×10 padding on soft fills, and tiles are 44px/15 (36px/12).
- [ ] Matches when `/admin` buttons and cards are unchanged.

---

### P4 · Bottom sheet and action sheet

**New `components/ui/bottom-sheet.tsx`:**
```ts
export interface BottomSheetProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;                 // visible h2 plus Dialog.Title
  description?: string;          // sr-only Dialog.Description
  children: React.ReactNode;
  footer?: React.ReactNode;
  level?: 'sheet' | 'action';    // sheet: scrim --z-overlay, content --z-modal; action: --z-action-scrim, --z-drawer
  className?: string;
}
```
Structure: Radix `Dialog.Root` (focus trap, Escape, `aria-modal`, return focus) → `AnimatePresence` → `Dialog.Portal forceMount` → overlay as `motion.div` → content as `motion.div`.

Values (index L336-348):
- **Scrim:** `fixed inset-0 bg-scrim`. Opacity 0→1 over .3s. While dragging, `useTransform(y, [0, 400], [1, 0])` with no transition.
- **Content:** `native-scroll fixed inset-x-0 bottom-0 flex max-h-[calc(var(--app-viewport-height,100dvh)*0.86)] flex-col rounded-t-sheet bg-surface px-4 pt-2 pb-[calc(20px+var(--safe-area-inset-bottom))] shadow-(--shadow-sheet) outline-none`.
- **At `desk:`:** `desk:inset-x-auto desk:right-6 desk:bottom-6 desk:w-[420px] desk:rounded-[28px] desk:pb-5`, keeping the scrim.
- **Motion:** `initial={{ y: '105%' }} animate={{ y: 0 }} exit={{ y: '105%' }} transition={{ duration: reduced ? 0 : .5, ease: [.22, 1, .36, 1] }}`, where `reduced = useReducedMotionConfig()`.
- **Grab handle** (`data-grab`): `mx-auto mt-1.5 mb-3.5 h-[5px] w-11 shrink-0 rounded-full bg-border`.
- **Header:** `mb-3 flex items-center justify-between`. Title `text-h2`. Close button: `iconButtonClassName` with `aria-label="Close"` and `X` 20px. It is the first focusable element, so Radix focuses it.
- **Body:** `min-h-0 overflow-y-auto overscroll-contain [touch-action:pan-y]` (D11). Only the handle and header use `touch-action: none`.
- **Drag:**
  - `drag="y"`, `dragListener={false}`, `dragControls`, `dragConstraints={{ top: 0, bottom: 0 }}`, `dragElastic={{ top: 0, bottom: 1 }}`.
  - The drag starts on `pointerdown` in the handle or header, unless the target is inside `button, a` and not inside `[data-grab]` (index L1033).
  - `onDragEnd`: close if `info.offset.y > 120 || info.velocity.y > 600`.
- **While open:** set `data-sheet-open` on the content, and run `useEffect(() => open ? pushOverlay(() => onOpenChange(false)) : undefined, [open])`.
- **Stacking:** an action sheet stacks above an open sheet (prototype z 10/11 over 8/9).

**New `components/ui/action-sheet.tsx`:**
```ts
export interface ActionSheetAction { label: string; icon: LucideIcon; tone?: Tone; danger?: boolean; afterClose?: boolean; onSelect: () => void }
export interface ActionSheetProps { open: boolean; onOpenChange: (o: boolean) => void; title: string; actions: ActionSheetAction[] }
```
Values (index L1056-1070):
- `<BottomSheet level="action">` with a `grid gap-2` list.
- Row: `button` with `flex w-full items-center gap-3 rounded-list border border-border bg-surface px-3.5 py-3 text-left font-bold rise` plus `cardPressClassName`, and `style={{ animationDuration: '.45s', animationDelay: \`${i*40+60}ms\` }}`.
- Icon: `<IconTile tone>`. When `danger`: `text-danger-ink` and tile tone red.
- Select: `onOpenChange(false)`, then `cue('tap')`, then `afterClose ? setTimeout(onSelect, isMotionReduced() ? 0 : 240) : onSelect()`. The 240ms matches the prototype's `later()` for list-mutating actions.

**First consumer.** `components/ui/mobile-filter-sheet.tsx` L105: `<Drawer …>` becomes `<BottomSheet open onOpenChange title="Filters">`. It floats bottom-right at `desk:`, as in the prototype.

**Tests (CI):** `components/ui/__tests__/bottom-sheet.test.tsx` covers open, Escape, focus return, and overlay-stack registration and removal.

**Parity:**
- [ ] Matches the prototype when the sheet rises over 500ms on the spring curve with 30px top corners, a 44×5 grab bar and the `rgb(7 11 22/.45)` scrim.
- [ ] Matches when a drag over 120px or a flick closes it, the scrim fades with the drag, and Escape, scrim tap and Android back close it, with focus returning to the trigger.
- [ ] Matches when at 1280 it is a 420px panel with radius 28, 24px from the bottom-right.
- [ ] Matches when action rows (44px tile, radius 20) rise in at `i*40+60ms`, danger rows are red, a tap closes the sheet first, and list-mutating actions run 240ms later.

---

### P5 · Segmented control, switch, progress, count-up; tabs pill fix

**New `components/ui/segmented.tsx`** (index L172-175; ns L52-56; illustrations L646-662):
```ts
interface SegmentedProps<T extends string> {
  options: { value: T; label: ReactNode; badge?: ReactNode }[]; value: T; onChange: (v: T) => void;
  'aria-label': string; panelIdPrefix?: string; size?: 'md' | 'lg'; fit?: 'equal' | 'content'; className?: string;
}
```
- Track: `relative isolate grid grid-flow-col auto-cols-fr rounded-control bg-surface-2 p-1`. With `fit="content"`: `auto-cols-auto min-w-max` inside `overflow-x-auto native-scroll rounded-control`.
- Button: `rounded-seg px-1.5 py-[9px] text-label text-muted min-h-10` (`lg` uses `min-h-11`), with a 200ms colour transition. Selected: `text-navy`.
- Knob: `absolute inset-y-1 rounded-seg bg-surface shadow-(--shadow-card) -z-10`, animated with `layoutId` inside `<LayoutGroup id={useId()}>` and `transition={{ duration: .45, ease: standard }}`.
- Accessibility: `role` tablist/tab, `aria-selected`, `aria-controls`, roving `tabIndex`, Arrow, Home and End keys.
- On change: `cue('select')`, then scroll the option into view with `inline: 'nearest'`.

**`components/ui/tabs.tsx` L83:** derive the `layoutId` from `useId()` instead of `'default'`. This fixes the pill jumping between instances.

**New `components/ui/switch.tsx`** (ns L148-153):
- Props: `checked`, `onCheckedChange`, `disabled`, and `label` or `aria-labelledby`, plus `aria-describedby`.
- Element: `role="switch"`.
- Track: `w-[52px] h-8 p-[3px] rounded-full`. Off: `bg-[color-mix(in_srgb,var(--color-muted)_40%,var(--color-surface-2))]`. On: `bg-primary`. 300ms colour transition.
- Thumb: `size-[26px] rounded-full bg-surface shadow-(--shadow-card) transition-transform duration-[450ms] ease-bounce`. On: `translate-x-5 bg-on-primary`. Pressed: `scale-[.88]`, combined with the translate.
- On flip: `cue('select')`.
- The Settings phase moves `components/settings/notification-switch.tsx` onto it.

**`ProgressBar` (`components/ui/progress.tsx` L25-52):**
- Track: `bg-surface-2` with no inner shadow. `sm` is `h-2`; `md` is `h-2.5`.
- Fill: `color="primary"` becomes `bg-linear-90 from-primary to-info`. Other colours are unchanged.
- Motion: `{ duration: 1.1, ease: standard, delay: delayMs / 1000 }`, starting once in view (`useInView(ref, { once: true, amount: .3 })`).
- New prop `delayMs`. Consumers stagger it with `getFillDelay`.
- Reduced motion: `initial={false}`.

**`CircularProgress` (L65-91).** Backwards compatible, with new props:
- `tone?: 'violet' | 'green'`
- `durationMs` (default 1400)
- `marker?: number` (0..1)
- `glow?: boolean`
- `children?: ReactNode` (replaces the hard-coded `{value}%` at L82-84)
- `trackClassName`

Rendering:
- Track: `text-surface-2`. The green track is `color-mix(in srgb, var(--color-success) 16%, var(--color-surface-2))`.
- Value: `motion.circle` from `strokeDashoffset: C` to `C*(1-v/100)` over `durationMs` with the spring ease, once in view. No animation with reduced motion.
- Gradient id: `useId().replace(/[^\w-]/g, '')`.
  - violet: `var(--color-primary) → var(--color-info)` (D3)
  - green: `var(--color-success) → color-mix(in srgb, var(--color-success) 40%, var(--color-info))` (motivation L430)
- Marker: a line from `r-10` to `r+10` at angle `marker*2π`, `stroke: var(--color-navy)`, width 3 (index L310, L993-995). Consumers pass `OET_SCALED_PASS_B / OET_SCALED_MAX` or `getWritingPassThreshold(country)` from `lib/scoring.ts`. Never a literal.
- Glow: `drop-shadow(0 0 9px color-mix(in srgb, var(--color-success) 60%, transparent))`, transitioning over .6s.
- Consumer geometries:
  - Home: 96px, stroke 9, 1400ms; label 24/800 plus a 12px muted caption (D1).
  - Goal: 108px, stroke 11, 1200ms.
  - Results: 210px, stroke 14 (r94 in a 220 viewBox), 1800ms; label `text-display` plus 13px muted.

**New `components/ui/count-up.tsx`** (index L755-763; motivation L286-297):
```ts
interface CountUpProps { value: number; from?: number; durationMs?: number /*1200*/; delayMs?: number; format?: (n: number) => string; className?: string }
```
- Animation: `animate(from, value, { duration, ease: [0.33,1,0.68,1], onUpdate })` from `motion/react`.
- SSR renders the final value. The client resets to `from` in `useLayoutEffect` before paint and animates once in view, so there is no flash and no-JS still shows the number.
- When `value` changes, it animates from the previous value.
- Accessibility: digits are `aria-hidden` and `tabular-nums`, plus `<span className="sr-only">{format(value)}</span>`.
- Reduced motion (`useReducedMotionConfig()`): shows the final value at once.
- Durations: stats 1200, results 1700, XP 800, minutes and percent 900.

**Tests (CI):** the existing `components/ui/__tests__/progress.test.tsx` must still pass (aria label and name unchanged). Add `count-up.test.tsx`: reduced motion renders the final value, and the screen-reader text equals the final value.

**Parity:**
- [ ] Matches the prototype when the segmented knob slides and resizes over 450ms spring, Arrow, Home and End move the selection, and two controls on one page never share a knob.
- [ ] Matches when the switch track turns violet and the 26px thumb travels 20px with a .45s bounce, squishing to .88 while pressed.
- [ ] Matches when bars fill from 0 over 1.1s spring with a 120ms stagger from 200ms, in a violet→blue gradient on a surface-2 track.
- [ ] Matches when rings fill over 1.4, 1.2 or 1.8s with a navy pass mark from `lib/scoring.ts`.
- [ ] Matches when count-ups ease out-cubic from 0, screen readers hear only the final value, and reduced motion shows the final value at once.

---

### P6 · Illustrated empty, error and offline states

**New `components/ui/illustration.tsx` plus `components/ui/illustration.css`** (a global CSS import is allowed in the App Router):
```ts
export type IllustrationName = 'empty-results' | 'all-done' | 'offline' | 'error' | 'no-notifications' | 'search-empty' | 'locked' | 'loading';
export function Illustration(p: { name: IllustrationName; size?: number /*160*/; title?: string; open?: boolean; className?: string }): JSX.Element;
```
- Frame: `viewBox="0 0 160 128"`, width `size`, height `round(size*.8)`, `role="img"` with `<title>`. Disc `circle 80,62 r50` filled with `--il-soft`. Floor shadow `ellipse 80,117 28×4` (none for `loading`).
- Port every ART entry's markup 1:1 as JSX (illustrations L193-273). Copy the CSS from L14-76 verbatim. At the top of `illustration.css`, scope a token alias block to `.il`:
  ```css
  .il { --violet: var(--color-primary); --lavender: var(--color-lavender); --green: var(--color-success); --green-soft: var(--color-success-soft);
        --amber: var(--color-warning); --amber-soft: var(--color-warning-soft); --blue: var(--color-info); --blue-soft: var(--color-info-soft);
        --red: var(--color-danger); --surface: var(--color-surface); --surface-2: var(--color-surface-2); --ink: var(--color-navy);
        --muted: var(--color-muted); --line: var(--color-border); --spring: var(--ease-spring); --bounce: var(--ease-bounce); }
  ```
  Also change `html.reduce-motion` to `html.a11y-reduce-motion`.
- Tones: empty-results violet, all-done green, offline amber, error red, no-notifications blue, search-empty blue, locked violet, loading violet.
- Animations:
  - float 4s, shade 4s, twinkle 2.8s
  - draw .8s (delay .35s), pop .6s bounce
  - ripple 2.6s, blink 2.4s, pulse 2s
  - dash rotate 14s, arc rotate 1.1s
  - beat 1.8s, stick .5s (delay .85s)
  - rock 3.2s, zz 3.2s, scan 3.6s
- Reduced motion: the base state is the resting pose, so the picture stands still.
- `open` lifts the locked shackle with `translateY(-6px) rotate(-16deg)` over .55s bounce.

**`EmptyState` (`components/ui/empty-error.tsx` L9-41).** Backwards compatible.
- New props: `illustration?: IllustrationName`, `illustrationSize?` (156), `card?` (true), `children?`. `action` becomes `{ label; onClick?; href? }`.
- Layout (`.il-es` L80-97): `grid justify-items-center content-start text-center gap-2 min-w-0 px-[18px] pt-[22px] pb-5`.
- Card mode (replaces the dashed L27): `rounded-card border border-border shadow-(--shadow-card) bg-[linear-gradient(180deg,color-mix(in_srgb,var(--color-surface-2)_75%,var(--color-surface)),var(--color-surface)_58%)]`.
- Inline mode (`card={false}`): `px-1 pt-4 pb-2`.
- Entry: `il-in` .55s spring (opacity 0, y 8), staggered 0 / .06 / .12 / .18s. The art uses `il-artin` (y 10, scale .92).
- Title: `h3 text-lg font-extrabold text-balance [overflow-wrap:anywhere]` with `tabIndex={-1}` as the focus target.
- Body: `max-w-[36ch] text-[0.90625rem] text-muted text-pretty` (14.5px).
- Action: primary Button `mt-2 min-w-[min(220px,100%)]`. An `href` renders a `Link`.
- Without an illustration, `icon` still works, inside an `IconTile`.

**`ErrorState` (L43-72):**
- Default visuals: illustration `error` at 140px on the same gradient card (replaces the red box at L60). Keep `role="alert"`.
- New props: `reference?: string`, `onHelp?: () => void`, `retrying?: boolean`.
- Reference chip (illustrations L172-176), shown only when `reference` is set (Q6):
  - Chip: `flex flex-wrap items-center justify-center gap-x-2.5 gap-y-1 rounded-control border border-dashed border-[color-mix(in_srgb,var(--color-muted)_35%,var(--color-border))] bg-surface-2 py-1 pr-1 pl-3.5`.
  - "Reference" label: 12px/800, `.08em`, uppercase, muted.
  - Code: 15px/800, `.06em`, `tabular-nums`.
  - Copy button: `size-11 rounded-seg bg-surface active:scale-[.9]`. It copies to the clipboard and calls `notify('Reference copied')`; on failure, `notify('Reference: …')`.
- Actions: `flex gap-2.5 w-full max-w-[400px] mt-2`, each `flex-1`.
  - `soft` "Get help", when `onHelp` is set.
  - `primary` "Try again" (replaces "Retry this page" at L69). While retrying: a spinner plus "Retrying", `aria-busy`, and focus kept.
- Failed retry: `cue('error')` plus a shake on the art (`0 → -6 → 5 → -3 → 0` px, 420ms ease-out, illustrations L549).

**`components/state/async-state-wrapper.tsx`:** the default empty state at L70 becomes `<EmptyState illustration="empty-results" title="Nothing here yet" />`. `ErrorState` (L63) inherits the new look, so 64 pages upgrade with no call-site edits.

**New `hooks/use-online.ts`:** `useSyncExternalStore` over the `online`/`offline` events, with a server snapshot of `true`.

**New `components/ui/offline-banner.tsx`:** `OfflineBanner({ onRetry })` (illustrations L150-168, L517-537).
- Banner: `flex items-center gap-3 py-3 pr-3 pl-3.5 bg-warning-soft border-b border-[color-mix(in_srgb,var(--color-warning)_25%,var(--color-border))]`, with .4s colour transitions.
- Icon box: `size-9 rounded-seg text-warning bg-[color-mix(in_srgb,var(--color-warning)_16%,var(--color-surface))]` with `WifiOff`.
- Text: "You're offline" (14.5px bold) / "Saved papers still work. Others need internet." (13px muted).
- Button: `min-h-11 min-w-[76px] px-3.5 rounded-icon border border-[color-mix(in_srgb,var(--color-warning)_35%,var(--color-border))] bg-surface font-extrabold text-sm active:scale-[.95]`.
- Retry: "Reconnecting…" / "Checking your connection." with a busy spinner for at least 1.2s.
- Success: turns green ("Back online" / "Everything is available again."), the icon pops over .5s bounce, `cue('success')`, and it auto-hides after 2s.
- Placement: S2 mounts it above `main` in the chrome.

**Tests (CI):** update `empty-error` and `async-state-wrapper` tests for the new default copy.

**Parity:**
- [ ] Matches the prototype when all 8 drawings render with the prototype geometry and tones in both themes, drift gently, and stand still with reduced motion.
- [ ] Matches when an empty state shows the illustration, an 18/800 balanced title, a 14.5px muted body of 36ch or less, and one 220px or wider primary on the gradient card, with children rising in at a 60ms stagger.
- [ ] Matches when an error state shows the error art, "Try again" (spinner and "Retrying" while busy), optional "Get help", and a shake plus error cue on a failed retry.
- [ ] Matches when the offline banner reads "You're offline / Saved papers still work. Others need internet." and turns green with a pop on recovery.

---

### P7 · Gestures on the study plan and notification centre

**New `hooks/use-long-press.ts`** (index L1134-1164):
```ts
export function useLongPress<T extends HTMLElement>(onLongPress: (target: T) => void,
  opts?: { delayMs?: number /*480*/; moveTolerancePx?: number /*8*/; disabled?: boolean }):
  { onPointerDown; onPointerMove; onPointerUp; onPointerCancel; onContextMenu; onClickCapture;
    style: { WebkitTouchCallout: 'none'; WebkitUserSelect: 'none'; userSelect: 'none' } };
```
- Starts on the primary button only, with a 480ms timer.
- Cancels when `Math.hypot` of the movement exceeds 8px, on up or cancel, and on any `scroll`. A document capture listener exists only while pending.
- Skipped when `target.closest('[data-swipe]')` matches.
- When it fires:
  1. `cue('select')`.
  2. Unless `isMotionReduced()`: `el.animate([{transform:'scale(.96)'},{transform:'scale(1.02)'},{transform:'none'}], {duration:320, easing:'cubic-bezier(.34,1.56,.64,1)'})`.
  3. Call the handler.
  4. Swallow only the next trusted click.
- `contextmenu`: `preventDefault`. Ignore it within 900ms of a fired long-press (Android double-fire). Otherwise `cue('select')` and call the handler. This gives right-click and Menu key / Shift+F10 access.
- Never attach it to text learners select or highlight (passages, case notes).

**New `hooks/use-swipe.ts`** (index L1105-1133; gestures L83-98):
```ts
export function useSwipe<T extends HTMLElement>(opts: { thresholdPx?: number /*72*/; maxPx?: number /*160*/; disabled?: boolean;
  onLeft?: () => void; onRight?: () => void; onMove?: (dx: number, armed: boolean) => void; onEnd?: (dx: number) => void }): RefCallback<T>;
export function swipeOffset(dx: number, threshold = 72, max = 160): number; // sign * (mag < th ? mag : th + (min(max, mag) - th) * .35)
```
- Sets `touch-action: pan-y`.
- Axis lock: horizontal when `|dx|>10 && |dx|>|dy|*1.3`; then `setPointerCapture` and `transition:none`. If `|dy|>10` comes first, it is a scroll and the swipe aborts.
- Writes `style.transform` imperatively, with no React render per frame.
- `data-swipe` is `left`/`right` past the threshold, otherwise `left-hint`/`right-hint`. This is the contract that pull-to-refresh, long-press and tilt read.
- `cue('tap')` the first time it arms.
- Release:
  - Set `transition: transform .4s var(--ease-spring)`, clear the transform and delete `data-swipe`.
  - If `|dx| ≥ th`: `cue('swipe')`, then `onLeft` or `onRight`.
  - If `|dx|>10`: swallow the click for 350ms.
  - After 450ms, clear the inline transition (gestures L304).

**New `components/ui/swipe-row.tsx`:**
```ts
type SwipeAction = { label: string; icon: LucideIcon; tone: 'green' | 'amber' | 'violet' | 'red'; onCommit: () => void };
interface SwipeRowProps { right?: SwipeAction; left?: SwipeAction; radius?: 18 | 20; disabled?: boolean; children: ReactElement; className?: string }
```
- `div.relative.isolate` holds a reveal layer plus the child, which gets the swipe ref.
- Reveal layer: `absolute inset-0 -z-10 rounded-row flex items-center justify-between px-5 text-meta font-extrabold tracking-[.01em] pointer-events-none opacity-0 transition-[opacity,background-color,color] duration-200`. It is visible while dragging, and only the dragged side's label shows.
- Tones (gestures L42-53; ns L72-81), idle → armed:
  - green: `bg-success-soft text-success-ink` → `bg-success text-surface`
  - amber: `bg-warning-soft text-warning-ink` → `bg-warning text-surface`
  - violet: `bg-lavender text-primary` → `bg-primary text-on-primary`
  - red: `bg-danger-soft text-danger-ink` → `bg-danger text-surface`
- Label: `opacity: var(--p); transform: translateX(calc((1 - var(--p)) * ±12px))`, where `--p = min(1, |dx|/72)`.
- Icon 20px. When armed: `scale(1.25) rotate(-6deg)` over .35s bounce.
- `lib/motion.ts` adds:
  - `swipeRowExit = { x: '-108%', opacity: 0, height: 0, marginBottom: 0 }`, with x and opacity `{ duration: .28, ease: accelerate }` and height/marginBottom `{ delay: .28, duration: .32, ease: standard }`.
  - `swipeRowEnter`: initial `{ opacity: 0, x: -24, height: 0 }` → `{ opacity: 1, x: 0, height: 'auto' }` over .64s spring.
  - Lists wrap rows in `<AnimatePresence initial={false}>`.

**New `components/ui/gesture-hint.tsx`:** `GestureHint({ hintKey, text, anchorRef, delayMs, peekRef? })` (gestures L55-59, L100-143, L238-248).
- Pill: `bg-navy text-background-light text-meta font-extrabold leading-[1.3] rounded-full py-1.5 pl-1.5 pr-3.5 shadow-(--shadow-lift)`, at `z-(--z-hint)`.
- Hand: a 28px circle `bg-primary text-on-primary` with `ArrowLeftRight` 16px swaying over 1.6s (0 → -3px at 30% → 3px at 65%).
- Enter: `translate(-50%,8px) scale(.92)` → none over .5s bounce.
- Hides after 3.8s, on scroll after the first 500ms, or on the first drag.
- Shows once per `localStorage['oet.hint.<key>']` (try/catch), phones only.
- Delays: Home 1700, Practice 900, Reading 700.
- Peek on the first row: 2400ms with keyframes `0 → 64px (20%, linear) → hold (36%) → 0 (50%) → -64 (70%, linear) → hold (86%) → 0`; the reveal side flips at 1200ms. No peek with reduced motion.

**Consumers in this commit:**
- **Study plan** `app/study-plan/page.tsx`: task cards (L111-180) in `SwipeRow` with radius 18.
  - Right (green "Done", `Check`): `handleMarkComplete` (L81), `cue('success')`, then `notifyUndo('Marked done', handleUndo)` (undo via `/reset`, L93).
  - Left (amber "Tomorrow", `Moon`): `updateStudyPlanTask(id, { dueDate: tomorrow })`; undo restores the original `dueDate`.
  - Long-press `ActionSheet`, titled with the task title:
    - Start now (`Play`, `handleStart` L103)
    - Snooze to tomorrow (`Moon`, amber, `afterClose`)
    - Change time (`Clock`, blue), only if the plan has a time field
    - Remove from today (`X`, danger, `/skip`, undo via `/reset`, `afterClose`)
  - When all tasks are done: `notify("Today's plan complete.")`. Say "Streak saved" only if streak data confirms it.
  - `GestureHint` "Swipe right to tick, left to snooze" with a peek.
  - Desktop rows also show visible buttons.
- **Notification centre** `components/layout/notification-center.tsx`:
  - Swipe right (violet "Mark read") calls `markNotificationRead` (`lib/notifications-api.ts` L72).
  - Long-press offers "Mark as read" and "Notification settings".
  - Swipe-left dismiss and mark-unread wait for Q4.

**Tests (CI):**
- `hooks/__tests__/use-swipe.test.ts`: `swipeOffset(50)=50`, `(100)=81.8`, `(400)=102.8`, and the sign is kept.
- `hooks/__tests__/use-long-press.test.tsx` (fake timers): fires at 480ms; cancels on a move over 8px; swallows exactly one click; ignores `contextmenu` within 900ms.

**Parity:**
- [ ] Matches the prototype when a row tracks the finger 1:1 to 72px, then rubber-bands at .35 to a 160px cap.
- [ ] Matches when the reveal fades in by distance and solidifies when armed, the icon pops to 1.25× with a tap haptic, release springs back over .4s, and committed rows fly out in 280ms then collapse in 320ms. Vertical scrolling is never blocked.
- [ ] Matches when a 480ms hold gives a select haptic and the .96→1.02→1 pop, opens the action sheet, and does not also tap. Right-click and the Menu key open the same sheet.
- [ ] Matches when the hint shows once per gesture on phones, peeks the first row, and hides on scroll or drag.

---

### P8 · Confetti and level-up overlay (blocked on Q5)

**Dependency.** Add `canvas-confetti@1.9.3` (the version the prototype pins, index L3) and dev `@types/canvas-confetti@1.9.0`. CI runs `pnpm install --frozen-lockfile` (`qa-smoke.yml` L157/L203/L274), so `pnpm-lock.yaml` must change in the same commit (see Q5). The CSP already allows `worker-src 'self' blob:` (`proxy.ts` L115).

**New `lib/feedback/celebrate.ts`** (index L748-754):
```ts
export type BurstPreset = 'taskDone' | 'planComplete' | 'goalComplete' | 'resultPass' | 'levelUp' | 'markAllRead' | 'allDone' | 'accountCreated';
export async function burst(el: Element | null, preset?: BurstPreset | Partial<import('canvas-confetti').Options>): Promise<void>;
```
- Defaults: `particleCount 40, spread 60, startVelocity 28, scalar .8, ticks 120, colors motionTokens.celebrate.colors, disableForReducedMotion: true`. The origin is the element's centre divided by `innerWidth`/`innerHeight`.
- Returns early when `isMotionReduced()`.
- Lazy import: `const { default: confetti } = await import('canvas-confetti')`.
- The default canvas `zIndex: 100` sits above the toast (80) and the celebration layer (90).

| Preset | count / spread / velocity / scalar | When | Source |
|---|---|---|---|
| taskDone | 26 / 50 / 28 / .8 | on tick | index L846 |
| planComplete | 90 / 90 / 28 / .8 | 300ms after the last tick | index L846, gestures L311 |
| goalComplete | 70 / 80 / 30 / .8 | 950ms, after the ring closes | motivation L471-477 |
| resultPass | 140 / 100 / 38 / 1 | 1500ms, with the grade `animate-pop` | index L998 |
| levelUp | 160 / 120 / 42 / 1 | 700ms after the overlay opens | motivation L399 |
| markAllRead | 24 / 55 / 20 / .8 | on success | ns L491 |
| allDone | 110 / 90 / 34 / .8 | 480ms | illustrations L628 |
| accountCreated | 110 / 100 / 34 / .8 | created pane, 380ms | auth-a L969 |

**New `components/ui/level-up-overlay.tsx`** (motivation L218-245, L369-421):
```ts
interface LevelUpOverlayProps { open: boolean; level: number; xpToNext?: number; perks?: ReactNode; onClose: () => void }
```
- Root: portal, `fixed inset-0 z-(--z-celebration) grid place-items-center px-4 py-6 text-center overflow-hidden`.
- Background, over `color-mix(canvas 88%, transparent)`:
  - `radial-gradient(55% 40% at 50% 34%, mix(primary 26%), transparent 70%)`
  - `radial-gradient(50% 35% at 10% 95%, mix(info 16%), …)`
  - `radial-gradient(45% 35% at 95% 85%, mix(success 14%), …)`
  - `backdrop-blur-[18px] backdrop-saturate-[1.3]`; opacity .35s.
- Body: `max-w-[340px] grid justify-items-center gap-2.5`.
- Rays: 380px, `repeating-conic-gradient(from 0deg, mix(primary 20%) 0 7deg, transparent 7deg 22.5deg)` with a radial mask. Opacity .8s (delay .3s). Spin 30s linear.
- Hex badge, 132px:
  - Outer polygon `60,8 105,34 105,86 60,112 15,86 15,34`: primary→info gradient, stroke 12, round join.
  - Inner polygon `60,20 95,40 95,80 60,100 25,80 25,40`: stroke on-primary at 45%, width 2.
  - Number: `font-display` 50px/700, `fill: var(--color-on-primary)`.
  - `drop-shadow(0 14px 22px mix(primary 45%))`.
  - Entry: 1s spring with .1s delay; `0% {opacity:0; scale .2; rotate -150deg} 65% {opacity:1; scale 1.1; rotate 10deg} 100% none`.
- Text:
  - `text-eyebrow` "Level up".
  - Heading `font-display` 46px/700, line-height 1.05, `-.02em`.
  - Body 15px muted, `max-w-[30ch]`: "You reached Level N. X XP to Level N+1."
  - Continue: primary, `min-w-[220px] mt-2.5`.
- Child stagger: `mv-up` .6s spring, delay `k*70+450ms`, from y 14 and opacity 0.
- Behaviour:
  - `role=dialog aria-modal`, labelled and described. Focus goes to Continue and is trapped there. Escape closes.
  - Opening: `cue('levelup')`, then `burst(hex, 'levelUp')` at 700ms if still open.
  - Closing: `cue('tap')`, focus is restored, and it unmounts after 360ms.
  - Android back closes it (`pushOverlay`).
- The level comes from `GET /v1/gamification/xp` (server `ComputeLevel`). Never compute it on the client. The Motivation phase wires the trigger.

**Consumer in this commit:** the notification-centre mark-all-read (`notification-center.tsx` L398) gets `cue('success')` and `burst(el, 'markAllRead')`. The study plan gains `burst(check, 'taskDone')` and `burst(null, 'planComplete')`.

**Parity:**
- [ ] Matches the prototype when bursts start at the triggering element with the preset counts and colours `#7c3aed #2563eb #10b981 #f59e0b`, and none fire with reduced motion (OS or in-app).
- [ ] Matches when the level-up overlay fades in over 350ms, the hex spins in over 1s, the rays rotate, text staggers from 450ms, confetti fires at 700ms, Continue has focus, and Escape or back closes it.
- [ ] Matches when goal and level pills bump to 1.16 over .55s bounce (`animate-bump`), and the result grade pops from scale 0 and -30° (`animate-pop`).

---

### S1 · Route policy and nav data (no UI change)

**`components/layout/learner-dashboard-route-policy.ts`:**
```ts
export type LearnerShellMode = 'full' | 'focus';

// Roots that use LearnerDashboardShell but are missing from LEARNER_WORKSPACE_ROUTE_ROOTS (from walking app/).
// Kept separate so breadcrumb behaviour (shouldShowLearnerBreadcrumbs) does not change.
const LEARNER_CHROME_EXTRA_ROOTS = [
  '/practice', '/notifications', '/classes', '/materials', '/subscriptions', '/community', '/vocabulary', '/me',
  '/pronunciation', '/private-speaking', '/marketplace', '/escalations', '/tutoring', '/test-day',
  '/score-calculator', '/review', '/remediation', '/predictions', '/peer-review', '/next-actions',
  '/learning-paths', '/leaderboard', '/ielts-guide', '/freeze', '/feedback-guide', '/exam-guide',
  '/exam-booking', '/ai-usage', '/affiliate',
] as const;

// Pages that own the full screen: no top bar, tab bar, sidebar or AI button.
export const LEARNER_FOCUS_PAGE_PATHS = [
  // distractionFree today
  'app/onboarding/page.tsx', 'app/listening/player/[id]/page.tsx', 'app/speaking/task/[id]/page.tsx',
  'app/writing/feedback/page.tsx', 'app/writing/mocks/session/[id]/page.tsx', 'app/writing/paper/session/[id]/page.tsx',
  'app/writing/practice/session/[scenarioId]/page.tsx', 'app/writing/submissions/[id]/revise/page.tsx',
  // shell-less today
  'app/listening/mocks/[sessionId]/page.tsx', 'app/speaking/exam/page.tsx', 'app/speaking/exam/[id]/page.tsx',
  'app/speaking/sessions/[id]/page.tsx', 'app/speaking/sessions/[id]/prep/page.tsx', 'app/speaking/sessions/[id]/live-tutor/page.tsx',
  'app/speaking/mocks/page.tsx', 'app/listening/lessons/page.tsx', 'app/listening/lessons/[slug]/page.tsx',
  'app/listening/stats/page.tsx', 'app/billing/payment-return/page.tsx', 'app/marketplace/packages/[id]/page.tsx',
] as const;

/** null = chrome not mounted (prototype "bare"): auth, admin, expert, sponsor, tutor, public, logged-out. */
export function getLearnerShellMode(pathname: string | null | undefined): LearnerShellMode | null;
```
- Matching reuses `appPagePathToRoutePattern` and `matchesRoutePattern`.
- Add `'app/practice/page.tsx'` and `'app/notifications/page.tsx'` to `INCLUDED_LEARNER_DASHBOARD_PAGE_PATHS`.
- `mocks/player/[id]` and the Reading and Listening paper players stay `full` in Phase 1. Each exam-player phase moves its route into the focus list when it ships its own exam header with an exit.

**`components/layout/sidebar.tsx`:**
- Add `matchPrefixes?: string[]` to `NavItem`, and make `isActive` (L160-165) check it.
- Replace `learnerMobileNavItems` (L150-158):
```ts
export const learnerTabItems: NavItem[] = [
  { href: '/', label: 'Home', icon: <House />, matchPrefixes: ['/dashboard'] },
  { href: '/practice', label: 'Practice', icon: <Layers />, matchPrefixes: ['/practice', '/listening', '/reading', '/writing', '/speaking'] },
  { href: '/mocks', label: 'Mocks', icon: <ClipboardCheck />, matchPrefix: '/mocks', moduleKey: 'Mocks' },
  { href: '/progress', label: 'Progress', icon: <TrendingUp />, matchPrefixes: ['/progress', '/goals', '/readiness', '/achievements', '/submissions'] },
];
export const learnerMobileNavItems = learnerTabItems; // LearnerTabBar appends the More button
export const learnerSidebarSecondaryItems: NavItem[] = [
  { href: '/recalls', label: 'Recalls', icon: <RotateCcw />, matchPrefix: '/recalls', moduleKey: 'Recalls' },
  { href: '/videos', label: 'Videos', icon: <Video />, matchPrefix: '/videos', featureFlag: 'video_library', moduleKey: 'VideoLibrary' },
  { href: '/materials', label: 'Materials', icon: <Folder />, matchPrefix: '/materials', moduleKey: 'MaterialsLibrary' },
];
export const LEARNER_TAB_ORDER = ['/', '/practice', '/mocks', '/progress'] as const;
```
- Mocks is module-gated and fails closed when a plan has an empty module list (`hooks/use-enabled-modules.ts` L61-63).
- `/practice` already exists (`app/practice/page.tsx`, a 7-mode grid). In Phase 1 the Practice tab links to it unchanged. The Practice phase rebuilds it to the prototype (segmented `?skill=`, search, full exam, Parts, Papers) and folds Interleaved and Quick session in as cards.

**Tests (CI):** new `components/layout/__tests__/learner-chrome-coverage.test.ts`. It walks `app/**/page.tsx`, skipping `admin`, `expert`, `sponsor`, `tutor`, `(auth)` and `api`, and asserts:
1. Every page whose source contains `LearnerDashboardShell` or `workspaceRole="learner"` has a non-null mode.
2. Every page under a chrome root with no `AppShell`, `LearnerDashboardShell`, `redirect(` or `export { default }` has mode `'focus'`.
3. Every page passing `distractionFree` has mode `'focus'`.

**Parity:** none (no UI). Acceptance: the coverage test passes in `qa-smoke.yml`.

---

### S2 · Persistent `LearnerChrome`

**Architecture.**
- `app/providers.tsx` L125-128: `<AuthenticatedNotificationCenter>{children}</AuthenticatedNotificationCenter>` becomes `<AuthenticatedNotificationCenter><LearnerChrome>{children}</LearnerChrome></AuthenticatedNotificationCenter>`. That gives the chrome Auth, Query, Theme, notification state, `AiAssistantProvider` and Accessibility.
- Active when `useAuth().isAuthenticated && getLearnerShellMode(pathname) !== null`. Otherwise it renders `children` untouched and provides `null` context.
- When active, it stamps `html[data-shell-mode="full"|"focus"]` (removed on unmount) and renders, in order:
  1. skip link
  2. `LearnerTopBar` or `FocusHeader`
  3. `LearnerSideNav`
  4. `OfflineBanner` (only while offline)
  5. `<main id="main-content">{children}</main>`
  6. `LearnerTabBar`
  7. `AiCompanionFab`
  8. `LearnerMoreSheet`
- `children` and any `loading.tsx` skeleton render inside the persistent `main`, so the chrome never unmounts between learner routes.
- `AppShell`: when `useLearnerChrome()` is non-null, it never renders its own chrome, whatever `workspaceRole` is. It renders `AuthGuard > <div className={className}><EmailVerificationBanner/>{children}</div>`.
  - It registers `{ title: pageTitle, subtitle, backHref, focus: distractionFree }` in `useLayoutEffect` (destructure `backHref` and `subtitle`, which are dropped today).
  - It portals `navActions` (3 pages use it) into the chrome's actions slot.
  - With a null chrome on a learner workspace (logged out, unit tests), it renders content only.
  - Delete the learner branch (L122-172), `ScrollReset` (L16-23) and the learner `shellBackdrop`.
  - Admin, expert and sponsor branches are unchanged.
  - Never render a second `id="main-content"`.

**New `components/layout/learner-chrome.tsx`** (`'use client'`):
```ts
export interface LearnerChromePage { title?: string; subtitle?: string; backHref?: string; focus?: boolean; focusHeader?: boolean }
export interface LearnerChromeValue {
  mode: LearnerShellMode;
  registerPage(page: LearnerChromePage): () => void;   // AppShell, in useLayoutEffect
  actionsSlot: HTMLElement | null;                     // navActions portal target
  scrollRef: React.RefObject<HTMLElement | null>;      // the persistent <main>
  openMore(): void;
}
export function LearnerChrome({ children }: { children: React.ReactNode }): React.ReactNode;
export function useLearnerChrome(): LearnerChromeValue | null;
```
- Root: `<div data-learner-chrome data-mode={mode} className="group/chrome native-scroll text-body relative isolate grid h-[var(--app-viewport-height,100dvh)] grid-rows-[auto_1fr] overflow-hidden bg-background-light text-navy desk:grid-cols-[252px_1fr] data-[mode=focus]:desk:grid-cols-1">` with `<div className="app-bloom" aria-hidden />` as its first child.
- Main: `<main id="main-content" tabIndex={-1} ref={scrollRef} className="relative min-h-0 overflow-y-auto overscroll-contain [view-transition-name:screen]">`.
- On a pathname change (`useLayoutEffect`): `scrollRef.current?.scrollTo({ top: 0, behavior: 'instant' })`.
- A passive scroll listener with a rAF guard sets `topbar.dataset.scrolled = String(top > 4)`. There is no React state, so no re-renders while scrolling. S4 extends it.
- Title fallback: the registered title, else the active tab's label.

**Layout grid** (index L84, L113-128):
- Phone: rows `auto 1fr`. The tab bar and AI button float over `main`.
- `desk:`: columns `252px 1fr`, with the sidebar spanning both rows. The tab bar and AI button are hidden. Focus mode is one column.
- `components/layout/learner-workspace-container.tsx` L17 becomes `w-full max-w-content mx-auto px-4 pt-1 pb-dock desk:px-7 desk:pt-2 desk:pb-10 group-data-[mode=focus]/chrome:pb-8`:
  - phone: `4px 16px calc(110px + safe)`
  - desk: `8px 28px 40px`, capped at 1180px
  - focus: bottom 32px

**New `components/layout/learner-top-bar.tsx`.** Exports `LearnerTopBar` and `FocusHeader`.

`LearnerTopBar({ title, backHref, onOpenMore, actionsSlotRef })` (index L86-95):
- Container: `glass-bar sticky top-0 z-(--z-chrome) flex items-center gap-2.5 border-b border-transparent px-4 pb-2.5 pt-[calc(12px+var(--safe-area-inset-top))] transition-[border-color] duration-200 data-[scrolled=true]:border-border desk:px-7 desk:pt-4 desk:pb-3`.
- Phone: brand, spacer, actions slot, bell, avatar. When `backHref` is set (D12), a back icon button plus the title replace the brand.
- Brand: "OET" in `font-brand` 700, 22px, violet, `-.01em`, followed by `<small>` "with Dr Ahmed Hesham" in Manrope 700, 12px, muted, `.02em`. Hidden at `desk:`. It replaces the PNG logo.
- Title: `text-title`, hidden on phones and shown at `desk:`.
- At `desk:`: title, `GlobalSearch`, streak badges (D14), actions slot, bell, avatar.
- Icon buttons use `iconButtonClassName` (40×40, radius 14, 1px border, surface, `.92` press over 180ms).
- Bell: `<NotificationCenter triggerVariant="dot" mobileHref="/notifications" triggerClassName={iconButtonClassName} />`. The dot is 8×8 at `top-[7px] right-2`, `bg-danger`, with `box-shadow: 0 0 0 2px var(--color-surface)`. The count goes in `aria-label`.
- Avatar: 40×40, `rounded-icon`, `bg-linear-135 from-primary to-info`, white 800 14px initials from `useAuth().user.displayName` (`UserAvatar` when `avatarUrl` is set). It has `aria-haspopup="dialog"`, opens More, and carries `data-tour="learner-help-launcher"` (targeted by `lib/onboarding/tours/learner-dashboard-tour.ts` L51).

`FocusHeader({ title, subtitle, backHref })` (prototype `.examhead`):
- `sticky top-0 z-(--z-chrome) grid grid-cols-[40px_1fr_40px] items-center gap-2.5 border-b border-border bg-[color-mix(in_srgb,var(--color-background-light)_84%,transparent)] px-4 pb-3 pt-[calc(12px+var(--safe-area-inset-top))] backdrop-blur-[14px]`.
- Left: back icon button with `aria-label="Leave"`; it goes to `backHref` or `router.back()`.
- Centre: title 14px/800, subtitle 12px/700 muted.
- Right: actions slot or a 40px spacer.
- Pages register `focusHeader: false` when they draw their own exam header.

**New `components/layout/learner-tab-bar.tsx`:** `LearnerTabBar({ onOpenMore, moreOpen })` (index L99-106).
- `<nav aria-label="Primary" className="glass-dock fixed inset-x-3 bottom-[calc(12px+var(--safe-area-inset-bottom))] z-(--z-tabbar) isolate grid rounded-dock p-1.5 keyboard-hide-bottom-nav desk:hidden group-data-[mode=focus]/chrome:hidden" style={{ gridTemplateColumns: \`repeat(${n},1fr)\` }}>`, where n is the visible tabs plus More.
- Tab: `relative flex min-h-[52px] flex-col items-center justify-center gap-0.5 rounded-list pt-[7px] pb-1.5 text-micro font-bold text-muted transition-colors duration-200 aria-[current=page]:text-primary` (12px, D1).
  - Icon 20px, stroke 2, `transition-transform duration-[350ms] ease-bounce`.
  - Active icon: `translateY(-1px) scale(1.12)`. Pressed icon: `scale(.85)`.
- Pill: `absolute top-1.5 bottom-1.5 start-1.5 -z-10 rounded-list bg-lavender transition-transform duration-[450ms] ease-spring`, `width: calc((100% - 12px)/n)`, `transform: translateX(${idx * 100 * (rtl ? -1 : 1)}%)`. When no tab matches, `opacity-0` with no transition.
- Tabs are `Link`s with `aria-current`, `prefetch={false}` (house convention), `onPointerDown={() => router.prefetch(href)}`, and `triggerImpactHaptic` replaced by `cue('tap')`.
- More: a `button` with `aria-haspopup="dialog"`, `aria-expanded` and `data-tour="tab-more"`. Practice carries `data-tour="tab-practice"`.
- The total height is 66px (6 + 52 + 6 + 2 for the border), so the stack is 78px plus the safe area.

**New `components/layout/learner-side-nav.tsx`:** `LearnerSideNav({ onOpenMore })` (index L113-120).
- `<aside aria-label="Main navigation" data-tour="workspace-nav" className="hidden desk:flex desk:row-span-2 flex-col gap-1 border-r border-border bg-[color-mix(in_srgb,var(--color-surface)_60%,transparent)] py-[18px] pr-3.5 pl-[calc(14px+var(--safe-area-inset-left))] group-data-[mode=focus]/chrome:hidden">`.
- Brand lockup with padding `4px 10px 16px`.
- Link: `flex items-center gap-3 rounded-icon px-3 py-2.5 font-bold text-muted transition-colors duration-200 hover:bg-surface-2 hover:text-navy aria-[current=page]:bg-lavender aria-[current=page]:text-primary`.
- Order: `learnerTabItems`, a separator (`h-px bg-border mx-2 my-2.5`), `learnerSidebarSecondaryItems`, then a More button. Each is gated exactly like `Sidebar` (L329-349).

**New `components/layout/learner-more-sheet.tsx`:** `LearnerMoreSheet({ open, onOpenChange })` renders `<BottomSheet title="More">` (index L336-348).
- Grid: `grid grid-cols-3 gap-2.5`.
- Item: `rise flex flex-col items-center gap-2 rounded-list border border-border bg-background-light px-1.5 py-3.5 text-center text-caption font-extrabold` with `style={{ animationDuration: '.5s', animationDelay: \`${i*35+80}ms\` }}` and an `IconTile`.
- Item links close the sheet, then navigate (forward transition after S3).
- Sign out sits below the grid: `Button variant="soft"`, block, `min-h-12 mt-3.5 text-danger-ink`. It calls `useAuth().signOut()`, then `router.push('/sign-in')` (as `sidebar.tsx` L351-354).

| # | Label | Icon | Tone | Target | Gate |
|---|---|---|---|---|---|
| 1 | Recalls | RotateCcw | violet | `/recalls` | module `Recalls` |
| 2 | Videos | Video | blue | `/videos` | flag `video_library`, module `VideoLibrary` |
| 3 | Materials | Folder | amber | `/materials` | module `MaterialsLibrary` |
| 4 | Grammar | PenLine | green | `/grammar` | **Q3** |
| 5 | Live classes | Users | violet | `/classes` | **Q3** |
| 6 | AI companion | Sparkle | blue | `/companion` | flag `ai_learning_companion` and `canAccessAiAssistant(role)` |
| 7 | Billing | CreditCard | amber | `/billing` | none |
| 8 | Settings | Settings | green | `/settings` | none |
| 9 | Help | CircleHelp | violet | `/support` | none |
| 10 | Goals | Flame | amber | `/goals` | none |
| 11 | Notifications | Bell | blue | `/notifications` | none; shows the unread dot |
| 12 | History | History | violet | `/submissions` | none (was in the sidebar) |
| 13 | Plans | Sparkles | blue | `/subscriptions` | none (`/billing` has no link to it) |
| 14 | Take the tour | Compass | blue | opens `HelpCenterDrawer` | none (replaces ProfileMenu "Help & guided tours") |
| 15 | Theme (temporary) | SunMoon | green | cycles light → dark → system via `switchTheme` | Remove when Settings ships Appearance. Settings has no theme control today, and the prototype keeps theme in Settings. |

**New `components/layout/ai-companion-fab.tsx`:** `AiCompanionFab({ hidden })` (index L107-109).
- Gated by `useFeatureFlagMap(['ai_learning_companion'])` and `canAccessAiAssistant`.
- Renders `<AiAssistantWidget role launcherLabel="Ask the AI companion" hidden={hidden} launcherClassName="fixed right-[18px] bottom-[calc(96px+var(--safe-area-inset-bottom))] z-(--z-fab) grid size-[52px] place-items-center rounded-row bg-primary text-on-primary shadow-(--shadow-lift) transition-[transform,opacity] duration-300 ease-bounce active:scale-90 desk:hidden" />` with `data-ai-fab` and `data-tour="ai-fab"`.
- The chrome passes `hidden={mode !== 'full'}`.
- `components/domain/ai-assistant/AiAssistantWidget.tsx`: add optional `launcherClassName`, `launcherLabel` and `hidden` (sets `data-hidden` and closes the panel). The defaults keep the admin button byte-identical.
- `components/providers/companion-mount.tsx`: return `null` for learners. The admin widget is unchanged.

**`app/globals.css` additions:**
```css
html[data-shell-mode="full"] { --bottom-nav-height: 78px; }
html[data-shell-mode="focus"] { --bottom-nav-height: 0px; }
@media (min-width: 56.25rem) { html[data-shell-mode] { --bottom-nav-height: 0px; } }
body:has([data-sheet-open]) [data-ai-fab], html[data-keyboard-visible="true"] [data-ai-fab], [data-ai-fab][data-hidden] {
  transform: scale(.4); opacity: 0; pointer-events: none; }
html[data-shell-mode] body::before { display: none; } /* the chrome renders its own drifting .app-bloom */
```
`:root { --bottom-nav-height: 4.75rem }` stays, so expert, sponsor and non-learner `BottomNav` padding (`app-shell.tsx` L207, `auth-guard.tsx` L80, `private-speaking/page.tsx` L835) is unchanged. Keep `.keyboard-hide-bottom-nav` (L260-269).

**Other files:**
- `components/layout/learner-dashboard-shell.tsx`:
  - Drop the `navItems`, `mobileNavItems` and `mobileMenuSections` plumbing (L25-29, L36-38).
  - Wrap `LearnerBreadcrumbs` in `<div className="hidden desk:block">`. The prototype shows no breadcrumbs on phones.
- `components/layout/notification-center.tsx`:
  - Export `NotificationCenterContent` (L275).
  - Add a `'page'` variant: no `max-h`, no close button.
  - Add props `mobileHref?: string` (below `md`, render a `Link` instead of the Drawer at L684-697) and `triggerVariant?: 'pill' | 'dot'`.
- New `app/notifications/page.tsx`: `<LearnerDashboardShell pageTitle="Notifications" backHref="/"><NotificationCenterContent variant="page" /></LearnerDashboardShell>`. The Notifications phase redesigns the content.
- `tests/e2e/learner/oet-sample-test-alignment.spec.ts` L42-58: the sidebar items at 1280 become `['Home','Practice','Mocks','Progress','Recalls','Videos','Materials']` plus a More button. `hiddenFromLearner` stays valid for the sidebar.
- Tests to update in this commit:
  - `components/layout/__tests__/learner-dashboard-shell.test.tsx` (L22-30)
  - `learner-workspace-container.test.tsx`
  - `feature-flag-nav.test.tsx` (the learner mobile-menu cases go)
- New tests:
  - `learner-chrome.test.tsx`: renders null chrome when logged out; a single `main#main-content`; the pill index for `/goals` maps to Progress.

**Parity:**
- [ ] Top bar (phone): matches the prototype when it is 62px plus the safe area, with brand left and bell and avatar right, and its bottom border appears after 4px of scroll.
- [ ] Tab bar: matches when it floats 12px from the left, right and bottom edges (plus the safe area), is 66px tall with radius 26, has 12px/700 labels, and the lavender pill slides in 450ms spring on every tab change with no remount flash.
- [ ] Pill: matches when it is hidden on Recalls, Settings and Notifications, Progress stays lit on `/goals`, and with the Mocks module off the bar shows 4 columns and the pill width follows.
- [ ] Keyboard: matches when the tab bar and AI button hide while the Capacitor keyboard is open.
- [ ] AI button: matches when it is 52px with radius 18, 96px plus the safe area from the bottom and 18px from the right, shrinks to .4 and fades when a sheet opens, in focus mode and on auth, and is absent at 1280.
- [ ] More sheet: matches when it behaves as in P4, items stagger 35ms after 80ms, and every item from the old hamburger menu and ProfileMenu is reachable.
- [ ] Loading boundaries: match when a `loading.tsx` skeleton shows inside the persistent `main` and the chrome never disappears.
- [ ] Focus mode: matches when no top bar, tab bar, sidebar or AI button shows on the 20 focus routes, and AppShell pages show the exam-style header.
- [ ] Bare mode: matches when `/sign-in`, `/register` and the other `(auth)` routes render with no learner chrome.
- [ ] Desktop at 1280: matches when the 252px sidebar shows the brand, Home, Practice, Mocks, Progress, a separator, Recalls, Videos, Materials and More with lavender/violet active states, the top bar shows the 17px title, and content is capped at 1180px with 28px gutters.
- [ ] Content: matches when phones have 16px gutters and 110px plus the safe area at the bottom (focus: 32px), with no horizontal scroll at 360px.
- [ ] Dark: matches when every chrome surface uses the F1 dark values.

---

### S3 · Directional route transitions

**New `lib/navigation/view-transition.ts`:**
```ts
export type NavDirection = 'fwd' | 'back';
export function inferDirection(from: string, to: string): NavDirection; // LEARNER_TAB_ORDER index, else deeper path = fwd
export function runRouteTransition(dir: NavDirection, navigate: () => void): void;
export function resolveRouteTransition(): void; // called by LearnerChrome's useLayoutEffect([pathname])
```
`runRouteTransition`:
- If `isMotionReduced()`, or there is no `document.startViewTransition`, or the target equals the current path: call `navigate()` directly.
- Otherwise:
  1. Set `document.documentElement.dataset.navDir = dir`.
  2. Run `const vt = document.startViewTransition(() => new Promise(r => { pending = r; navigate(); }))`.
  3. If the route has not committed within 450ms, call `vt.skipTransition()` and resolve. A slow server round trip then never freezes the page.

**New `components/ui/transition-link.tsx`:** `TransitionLink(props: LinkProps & AnchorProps & { direction?: NavDirection })`. It is `next/link` plus an `onClick` that, for unmodified left clicks without `target`, calls `preventDefault()` and then `runRouteTransition`. There is no global click interception.

**Wire it into:**
- tab bar, side nav and More items (`fwd` or inferred)
- top-bar back, `FocusHeader` back and the bell link
- the Android back button in `runtime.ts` (`'back'`)

The CSS shipped in F4.

**Parity:**
- [ ] Matches the prototype when a forward navigation slides the old screen 12% left and brings the new one in from 16% right over 420ms spring, mirrored for back and for RTL.
- [ ] Matches when reduced motion or an unsupported WebView (iOS before 18) gives an instant swap.
- [ ] Matches when scroll resets to the top on every navigation.

---

### S4 · Top-bar frost, bloom parallax, pull to refresh; remove dead learner nav

**Frost and parallax** (depth L21-28, L190-201). Extend the chrome's scroll listener:
- `topbar.style.setProperty('--shell-glass', String(Math.round(Math.min(1, top / 160) * 40) / 40))`.
- `root.style.setProperty('--shell-scroll', isMotionReduced() ? '0' : String(Math.min(800, Math.round(top))))`.

Top bar pseudo-elements (`z-index: -1; pointer-events: none`):
- `::before`: canvas at opacity `var(--shell-glass) * .45`.
- `::after`: `box-shadow: var(--shadow-lift)` at opacity `var(--shell-glass)`.

Frost still applies with reduced motion; only parallax switches off.

**New `components/layout/pull-to-refresh.tsx`:** `PullToRefresh({ onRefresh, children, disabled? }: { onRefresh: () => Promise<unknown>; children: React.ReactNode; disabled?: boolean })` (index L185-188, L849-882).
- Attaches a non-passive `touchmove` listener to `useLearnerChrome().scrollRef`. Touch only.
- Starts only at `scrollTop === 0`, when not busy, and not inside `[data-swipe]`. Ignored while `dy ≤ 6`; after that, `preventDefault`.
- Pull: `d = min(90, dy*.5)`; the wrapper takes `translateY(d)` with no transition.
- Indicator: `absolute left-1/2 top-1.5 z-[2] -ml-[19px] size-[38px] rounded-full bg-surface border border-border shadow-(--shadow-card)`, with a violet icon. It starts at `opacity:0; translateY(-50px)`. During the pull: `opacity: min(1, d/50)` and `translateY(d-44px) rotate(d*4deg)`.
- Release: the wrapper transitions `transform .45s spring`.
  - If `d > 60`: the content goes to `translateY(54px)` and the indicator spins (`.8s linear infinite`) at `translateY(6px)` for at least 800ms, until `onRefresh` settles.
  - Then the content resets, a `key` bump replays entries, and it calls `notify('Up to date')` and `cue('tap')`.
  - Otherwise it snaps back.
- The click that ends a pull is swallowed for 400ms.
- `data-refreshing` on the wrapper lets the screen show `data-loading` skeletons.
- The Home phase wraps Home's content in it.

**Cleanup:**
- `components/layout/top-nav.tsx`: delete the learner-only `showBrand` branch, `ProfileMenu`, `LearnerStreakBadges` usage and the sidebar toggle (L68-186, L348-380, L396-423).
- `components/layout/sidebar.tsx`: delete the learner `NavRail` and `hideBrand` path. `BottomNav` stays for non-learner roles.
- Update `top-nav.test.tsx` (the learner `showBrand` cases go) and `sidebar-route-matching.test.tsx`.

**Parity:**
- [ ] Matches the prototype when the top bar's blur ramps from 14 to 24px and its shadow fades in over the first 160px of scroll.
- [ ] Matches when the bloom parallaxes up to -140px and stays still with reduced motion.
- [ ] Matches when pull to refresh engages only at the top, the indicator follows with rotation, it triggers past 60px, spins until the data returns, content replays its entry with "Up to date", and a pull never triggers a card tap.

---

### S5 · 12px type floor

**Changes:**
- Fix the remaining sub-12px uses in chrome that survived S4: `sidebar.tsx` L222/L529 if still present, and `top-nav.tsx` L125, L429, L468, L502 if still present.
- New `lib/__tests__/type-floor.test.ts`. It reads learner and auth `.tsx` files with `fs` (excluding `app/admin`, `components/admin`, `components/domain/admin`, `app/expert` and `components/domain/expert`). It fails if the count of `text-[(9|10|10.5|11|11.5)px]` exceeds the committed baseline (402 at spec time, re-baselined to the post-S4 count in this commit). The floor can then only improve.

**Parity:**
- [ ] Matches the prototype (D1) when no learner chrome text renders below 12px.

---

### Aurora auth track (A1-A7)

**Contract:** `prototype/mod/auth-a.js`. Bare `Lnnn` in this track means auth-a.js.

**A0. Architecture shared by A1-A7.**

`app/(auth)/layout.tsx` becomes one persistent shell:
```tsx
'use client';
// Grows per increment: A1 '/sign-in'; A2 '/register','/register/success'; A3 '/verify-email';
// A4 '/forgot-password','/forgot-password/verify','/reset-password','/reset-password/success';
// A5 '/mfa/challenge','/mfa/recovery','/device/verify' plus the '/auth/callback/' prefix.
const AURORA = new Set(['/sign-in']);
const AURORA_PREFIXES: string[] = []; // A5: ['/auth/callback/']
export default function AuthLayout({ children }: { children: ReactNode }) {
  const p = usePathname() ?? '';
  return AURORA.has(p) || AURORA_PREFIXES.some((x) => p.startsWith(x))
    ? <AuroraShell><StaleBuildGuard />{children}</AuroraShell>
    : <MotionPage initial={false}><StaleBuildGuard />{children}</MotionPage>; // privacy, terms, account-deletion, mfa/setup
}
```
- Next keeps a layout mounted across sibling routes. The aurora, monitor, cluster, carousel, sheet, tabs knob and steps therefore survive every route and `?step=` change.
- Wrap the `useSearchParams` part in `<Suspense>`.

**Every pane is a URL.** Hardware Back then works, and SSR paints the right geometry. The shell reads `pathname` and `?step` and looks up a static `PANES` table for `mode`, `back`, `tab`, step `n` and the initial `ecg` state. Every back and tab href keeps `next` via `appendAuthNextParam` (`lib/auth/routes.ts` L56-68).

| Pane (L779-795) | Route | mode | back ("Back to …") | tab | Real API |
|---|---|---|---|---|---|
| welcome | `/sign-in` with no `step`/`email`/`reason`/`externalError`/`package` and `next` absent or `/`; or `?step=welcome` | welcome | none | none | providers from catalog |
| login | `/sign-in?step=login` (default when any of those params is present) | form | `/sign-in?step=welcome` "the start" | login | `useAuth().signIn` |
| locked | `/sign-in?step=locked` (end time in `sessionStorage['oet.auth.lockUntil']`) | form | none | none | HTTP 429 `rate_limited` |
| quick | `/sign-in?step=quick` (native only, A7) | form | none | none | `lib/mobile/biometric-auth.ts` |
| mfa | `/mfa/challenge`; `/mfa/recovery` is the same pane, starting in recovery | form | `/sign-in?step=login` "log in" | none | `completeMfaChallenge` / `completeRecoveryChallenge` |
| signup1/2/3 | `/register?step=1\|2\|3` (default 1) | slim | 1 → welcome "the start"; 2 → `?step=1` "About you"; 3 → `?step=2` "Your exam" | signup (step 1 only) | `useAuth().signUp` |
| created | `/register/success` | form, ecg `ok` | none | none | `useAuth().user` |
| verify | `/verify-email` (moved into `(auth)`, URL unchanged) | form | none | none | `sendEmailVerificationOtp` / `verifyEmailOtp` |
| forgot | `/forgot-password` | form | `/sign-in?step=login` "log in" | none | `requestPasswordReset` + reCAPTCHA |
| forgotcheck | `/forgot-password/verify` (default `step=check`) | form | `/forgot-password` "Reset password" | none | stored challenge |
| forgotcode | `/forgot-password/verify?step=code` | form | `?step=check` "Check your email" | none | local 6-digit check |
| forgotnew | `/forgot-password/verify?step=new` | form | `?step=code` "Enter your code" | none | `resetPassword` |
| forgotdone | `/reset-password/success` | form, ecg `ok` | none | none | none |
| device verify (D19) | `/device/verify` | form | `/sign-in?step=login` "log in" | none | existing device challenge |
| callback (D19) | `/auth/callback/[provider]` | form | none | none | `exchangeExternalAuth` |
| (legacy) | `/reset-password` | 10-line redirect to `/forgot-password/verify?step=code` | | | |

**New files (A1):**
- `components/auth/aurora/aurora.css`: a global stylesheet, imported once by `aurora-shell.tsx`. Keep the `aa-` prefix so the port stays verbatim and `animationstart` checks against `aa-af`/`aa-afx` keep working (CSS modules would hash them).
- `components/auth/aurora/aurora-shell.tsx`:
  - `AuroraShell({ children })` renders the root, sky, monitor, cluster, hello, carousel, then the sheet (grab, steps, scroll → column → ECG, offline banner, bar with back and tabs, stage with `children`), and two live regions.
  - `useAurora(): AuroraApi`:
  ```ts
  interface AuroraApi {
    go(href: string, o?: { dir?: 1 | -1; focus?: string }): void; // pane exit (170ms), then router.push(href, { scroll: false })
    ecgError(): void;  // 'err' for 1000ms then 'idle'; repeat calls restart the timer (L820-821)
    ecgOk(): void;
    win(o: { href: string; title?: string; announce: string; btn?: HTMLButtonElement | null }): void; // §A0 win
    cheer(): void;     // badge hop (L918-922)
    say(msg: string): void; shout(msg: string): void; // polite / assertive; clear, then set after 60ms (L807)
    reduced: boolean;  // useReducedMotionConfig()
    offline: boolean;  // useOnline() (P6)
  }
  ```
- `components/auth/aurora/aurora-fields.tsx`: presentational primitives that forward refs and spread native props, so `register()` works:
  - `AuroraHead({ id, title, sub?, icon?, center?, ping? })` renders `h2#aa-h-{id}` with `tabIndex=-1`.
  - `AuroraField({ id, label, lead?, pre?, post?, error?, hint?, describedBy?, ...input })` always sets `placeholder` (`' '` when there is no hint).
  - `AuroraPasswordField({ meter?: boolean, ... })`.
  - `AuroraOtp({ id, label, value, onChange, error?, disabled?, autoFocus? })` is a drop-in for `OtpCodeInput`'s props.
  - `AuroraSwitch({ id, checked, onChange, label: ReactNode, error? })`.
  - `AuroraSubmit({ state: 'idle'|'busy'|'done', label, icon?, net?: boolean })` is disabled when `offline && net`.
  - `ProfessionTiles`, `ChoiceChips({ legend, options, value, onChange, error })`, `PhoneField({ country, onCountry, local, onLocal, error })`.
- `components/auth/aurora/social-row.tsx`: `SocialRow({ providers, nextHref, label })`. The SVGs are copied verbatim from L531-533. Brand colours are the only literal colours allowed (L530).
- `components/auth/aurora/validation.ts`: pure message functions `emailMsg`, `newPwMsg`, `confirmMsg`, `otpMsg`, `recoveryMsg` (L826-853), plus `validation.test.ts`.
- `lib/auth/password-policy.ts`: `PASSWORD_MIN_LENGTH = 10` (mirrors `PasswordPolicyOptions.cs` L12) and `passwordChecks(pw): [len>=10, mixedCase, digit, symbol]`.

**Port rules: `aurora.css` = auth-a L53-L508 verbatim, with these substitutions:**
- (a) **Token aliases** at the top, so the verbatim CSS keeps the prototype names and flips with `.dark`:
  ```css
  .aa-root { --canvas: var(--color-background-light); --surface: var(--color-surface); --surface-2: var(--color-surface-2);
    --ink: var(--color-navy); --muted: var(--color-muted); --line: var(--color-border); --violet: var(--color-primary);
    --violet-deep: var(--color-primary-dark); --lavender: var(--color-lavender); --on-violet: var(--color-on-primary);
    --green: var(--color-success); --amber: var(--color-warning); --red: var(--color-danger); --blue: var(--color-info);
    --shadow: var(--shadow-card); --spring: var(--ease-spring); --bounce: var(--ease-bounce); --font-brand: var(--font-display); }
  ```
- (b) **Dark.** Replace L72-73 (`:root[data-theme="dark"]` and the `prefers-color-scheme` block) with `:root.dark .aa-root { …DARK… }`, using the values below.
- (c) **Reduced motion.** `html.reduce-motion` (L132-133) becomes `html.a11y-reduce-motion`. Keep the `@media (prefers-reduced-motion: reduce)` block (L134-137).
- (d) **Root.** `.aa-root { height: var(--aa-h,640px) …}` (L53) becomes `position:fixed; inset:0 0 auto; height:var(--app-viewport-height,100dvh); overflow:hidden; overflow:clip; container:aa / size; isolation:isolate;`. This drops the JS `fit()` and `ResizeObserver` (L1387-1389). Add the class `native-scroll` to the root (F4).
- (e) **Desktop.** `@container app (min-width: 900px)` (L325, L482) becomes `@media (min-width: 56.25rem)`.
- (f) **Safe area** (D17):
  - L77 becomes `--aa-top: calc(168px + var(--safe-area-inset-top)); --aa-cy: calc(34px + var(--safe-area-inset-top));`.
  - L78 becomes `--aa-top: calc(104px + var(--safe-area-inset-top)); --aa-cy: calc(44px + var(--safe-area-inset-top));`.
  - `.aa-scroll` (L203) gets `padding: 0 18px calc(28px + var(--safe-area-inset-bottom));`.
- (g) **Mode names.** `aa-welcome|aa-form|aa-slim|aa-done` become `data-aa-mode="welcome|form|slim|done"` on the root.
- (h) **Shared prototype styles** (`.field`, `.input`, `.btn`, `.seg`, index L159-175, L326-331), `aa-`-scoped:
  - `.field`: grid, gap 6, label 13/800.
  - `.input`: flex, gap 8, `1.5px solid var(--line)`, radius 16, surface, padding `0 14px`, min-height 50, focus ring `0 0 0 4px color-mix(in srgb,var(--violet) 18%,transparent)`, input text 16px.
  - `.btn`: radius 16, min-height 48, padding `0 18px`, 800/15px, `:active` scale .96 over .2s spring. `.btn.primary`: violet with on-violet and the CTA shadow. `.btn.ghost`: surface-2 with ink.
  - `.seg`: surface-2, radius 16, padding 4. Buttons 13.5/800 muted (selected ink), min-height 40 (44 in the auth bar, L229). Knob: 4px insets, radius 12, surface, card shadow, `transform .45s spring, width .45s spring`.
- (i) **Delete** L451-466 (`.aa-pbtn`, `.aa-pop`, `.aa-pchip`, `.aa-hints`).
- (j) **Fonts.** Brand via the alias; body uses `var(--font-sans)`.
- (k) **Autofill.** Keep the `aa-af`/`aa-afx` keyframes (L276-282) unchanged.
- (l) **Sizes.** px font sizes become rem (D4). Geometry stays px.

**Aurora-local tokens, light** (L54-71), on `.aa-root`:
- Text and glass: `--aa-on: rgb(255 255 255)`, `--aa-on-2: rgb(255 255 255/.9)`, `--aa-glass: rgb(255 255 255/.15)`, `--aa-glass-line: rgb(255 255 255/.36)`, `--aa-shade: color-mix(var(--ink) 50%, transparent)`.
- Sky: `--aa-sky-top` violet-deep 82% in ink; `--aa-sky-mid` violet-deep; `--aa-sky-low` violet 55% in blue.
- Blobs: `--aa-b1` lavender 30%, `--aa-b2` blue 80%, `--aa-b3` green 34%, `--aa-b4` violet 85%.
- Ribbons: `--aa-r1` green 40%, `--aa-r2` blue 55%.
- Flash and stars: `--aa-flash-c` lavender 45%, `--aa-star-o: 0`.
- Status: `--aa-red-ink` red 72% in ink; `--aa-ok` green 72% in ink.
- Heartbeat: `--aa-ecg-o: .38`, `--aa-ecg-hot: .75`, `--aa-ecg-glow` aa-on 55%, `--aa-warn` amber 60% in red, `--aa-gl: 16%`.

**Dark** (`:root.dark .aa-root`, L40-48):
- `--aa-shade` canvas 80%.
- Sky: `--aa-sky-top` canvas; `--aa-sky-mid` surface 78% in violet-deep; `--aa-sky-low` canvas 72% in blue.
- Blobs: `--aa-b1` violet 40%, `--aa-b2` blue 34%, `--aa-b3` green 26%, `--aa-b4` violet-deep 42%.
- Ribbons: `--aa-r1` green 34%, `--aa-r2` violet 32%.
- `--aa-flash-c` violet 30%, `--aa-star-o: .85`.
- Glass: `--aa-glass: rgb(255 255 255/.08)`, `--aa-glass-line: rgb(255 255 255/.2)`.
- Status: `--aa-red-ink` red 80% in ink; `--aa-ok` green 80% in ink.
- Heartbeat: `--aa-ecg-o: .5`, `--aa-ecg-hot: .9`, `--aa-ecg-glow` aa-on 75%, `--aa-gl: 32%`.

**Geometry per mode (phone):**

| Mode | `--aa-top` | `--aa-cy` | `--aa-cs` | Other |
|---|---|---|---|---|
| welcome | `clamp(300px,54cqh,480px)` | `top*.31` | 1 | `--aa-bk:1`, `--aa-my:54px` |
| form | `clamp(200px,33cqh,300px)` | `top*.5` | 1 | |
| slim | `168px + inset` | `34px + inset` | .5 | `--aa-bk:0`, `--aa-my:72px` |
| `.aa-x` (welcome/form) | `104px + inset` | `44px + inset` | .52 | `--aa-bk:0` |
| done | `calc(100cqh + 40px)` | `42cqh` | 1.12 | `--aa-bscale:1.3` |

- Sheet scroller height: `max(0px, calc(100cqh - var(--aa-top) - 38px))`.
- Roots 740px tall or less: badge ring `--aa-sy:.5`; slide h3 19px; slide p 13.5px with line-height 1.4.
- 690px tall or less: the monitor is hidden in welcome unless the sheet is expanded (L470-479).
- 1099px wide or less: badge spread 1.

**Desktop (≥900px, L482-508):**
- All modes: `--aa-top:0; --aa-cx:27.5cqw; --aa-cy:33cqh; --aa-cs:1.15; --aa-spread:1.2`. Done: `cx 50cqw, cy 40cqh, cs 1.4, spread 1.9`.
- Sheet: `left:55%`, radius `34px 0 0 34px`, `box-shadow:-30px 0 70px -40px var(--aa-shade)`. Intro: `translate3d(14%,0,0)` with opacity 0. Done: `translate3d(105%,0,0)`. No grab handle.
- Scroll padding `36px clamp(28px,5cqw,72px) 40px`. Column `max-width:420px; margin:auto`.
- Static steps: `width:min(420px,calc(100% - 56px)); margin:36px auto 0`.
- Carousel: `right:45%`, `translateY(57cqh)`, height 33cqh, visible except in done. The slide icon tile shows; h3 26px, p 16px.
- Badges show their labels (glass padding `12px 16px 12px 12px`). Hello sits at `cy+128px` with a 28px title.

**Aurora layers (L82-107, verbatim):**
- Sky: `linear-gradient(165deg, sky-top, sky-mid 45%, sky-low)`, with a `::after` scrim `linear-gradient(180deg, transparent 30%, sky-top 42%)`.
- Blob container: `inset:-20%`, `translate3d(px*-12px, py*-9px, 0) scale(var(--aa-bscale))`, `1.4s spring`.
- Blobs (`ease-in-out infinite alternate`, keyframes `aa-flow1..4`, L94-97):
  - b1: 48% / 2%, 78cqmin, 19s
  - b2: 2% / 14%, 92cqmin, 23s
  - b3: 34% / 30%, 80cqmin, 27s
  - b4: 8% / 46%, 110cqmin, 31s
- Ribbons:
  - First: `left:-30%; width:160%; top:16%; height:24cqmin; border-radius:50%; filter:blur(22px); opacity:.75`; `linear-gradient(90deg, transparent 6%, r1 32%, r2 58%, transparent 92%)`; `aa-sway` 17s.
  - Second: top 28%, height 16cqmin, opacity .55, 23s, `alternate-reverse`.
- Stars: the 10 radial dots (L100-104) at opacity `--aa-star-o`, `aa-twinkle` 5s down to `star-o*.45`.
- Flash: `radial-gradient(60% 45% at 50% 42%, flash-c, transparent 70%)`, opacity 0→1 over 1.1s in done.
- Parallax (L1354-1368):
  - Desktop: `pointermove` maps to `--aa-px/--aa-py` in -1..1.
  - Phones: `deviceorientation` maps `gamma/25` and `(beta-40)/25`, clamped. One rAF handle.
  - Never call `DeviceOrientationEvent.requestPermission`.
  - Reset to 0 under reduced motion and on unmount.
- Pause every `aa-` animation while `html[data-keyboard-visible="true"]` or `document.hidden`. `will-change` goes on blobs only.

**Heartbeat monitor (L109-137).** Build the path once at module level, so SSR and client agree:
```ts
let MON = 'M-1100 40';
for (let c = -880; c <= 880; c += 220)
  MON += `H${c-64}Q${c-52} 30 ${c-40} 40H${c-12}L${c-7} 44L${c} 24L${c+6} 47L${c+11} 40H${c+30}Q${c+50} 28 ${c+70} 40`;
MON += 'H1100';
```
- Three layers, `aa-mon-l aa-mon-{base|hot|head}`, each `<svg width="100%" height="64"><svg x="50%" overflow="visible"><path d={MON}/></svg></svg>`.
- `.aa-mon`:
  - Size: `width: calc(var(--aa-cx)*2/var(--aa-cs))`, height 64, `transform-origin: 50% 40px`.
  - Transform: `translate3d(calc(var(--aa-cx) - 50%), calc(var(--aa-cy) + var(--aa-my)*var(--aa-cs) - 40px), 0) scale(var(--aa-cs))`.
  - Transitions: transform and width `.9s spring`, opacity `.9s ease .35s`.
  - Look: `drop-shadow(0 0 3px var(--aa-ecg-glow))`, with an edge mask `90deg transparent → ink 9% → ink 91% → transparent`.
- Sweep: mask-size `300% 100%`, repeat-x, `aa-sweep 4.6s linear infinite`, position `102.5%` → `18%`.
  - base: 1.6px, opacity `--aa-ecg-o`, stops `ink 66.7%, transparent 67%, transparent 68.4%, ink 69.6%`
  - hot: 1.8px, opacity `--aa-ecg-hot`, stops `transparent 46%, ink/30% 58%, ink 66.4%, transparent 66.7%`
  - head: 3px, stops `transparent 65.7%, ink 66.5%, transparent 66.75%`
- Reduced motion: hide hot and head. Base gets `mask:none; animation:none`, leaving one still, full trace. It is never a flatline.

**Sheet ECG accent (L205-218, L546-549, L813-821):**
```ts
const ECG_BEAT = 'M0 11H114Q126 5 138 11H162L167 13L176 1L185 16L190 11H208Q226 3 244 11H360';
const ECG_WOB  = 'M0 11H102Q109 7 116 11L122 9L128 14L134 11H152L158 13L165 4L172 15L177 11L183 7L189 14L194 11H210Q218 7 226 11L232 9L238 13L244 11H360';
const ECG_OK   = 'M0 11H164L174 16L192 1';
```
- Markup: `<svg class="aa-ecg" viewBox="0 0 360 18" data-aa-ecg>`. A base path `M0 11H360` (line colour, 1px, dash `2 5`) plus three `pathLength="1"` paths with `stroke-dasharray: 1 2`:
  - beat: violet, 2px, dashoffset 1→0 over 1.2s spring
  - wob: `--aa-warn`, 2px, .5s ease-out
  - ok: `--aa-ok`, 2.6px, .8s spring with .1s delay
- States:
  - `idle` draws the beat.
  - `err`: the beat drops to opacity .18 and the wobble draws. It reverts to idle after 1000ms; a repeat restarts the timer.
  - `ok`: the beat fades and the check draws.
- Every pane change resets to idle (off, force a reflow, idle). Created and forgotdone start in `ok`.

**Brand cluster, badges, hello (L139-168, L695-701):**
- Lockup: `<h1 aria-label="OET with Dr Ahmed Hesham">`.
  - "OET" in Fraunces 700, 56px, line-height .95, `-.02em`, one span per letter with `--aa-i`.
  - Tagline "with Dr Ahmed Hesham": 13.5px/800, `.06em`, `--aa-on-2`, `text-shadow: 0 2px 18px var(--aa-shade)`.
  - Cluster: `translate3d(calc(cx - 50%), calc(cy - 50%), 0) scale(cs)`, .9s spring. The tagline fades out in slim and `.aa-x`.
- Intro:
  - Letters: `aa-letter .9s bounce`, delay `i*90+160ms`, from `opacity:0; translateY(26px) rotate(-8deg) scale(.8)`.
  - Tagline: `aa-fade .8s spring .55s`.
  - Badges: `aa-pop .8s bounce`, delay `i*110+480ms`.
- Badges (lucide, stroke 2, 22px):

  | Icon | Label | x, y | depth | bob | delay | tilt |
  |---|---|---|---|---|---|---|
  | Headphones | Listening | -128, -36 | 14 | 5.6s | -1s | 5deg |
  | BookOpen | Reading | 122, -46 | 22 | 6.4s | -3s | -4deg |
  | PenLine | Writing | -112, 46 | 18 | 7s | -2s | -5deg |
  | Mic | Speaking | 128, 34 | 26 | 5.9s | -4s | 4deg |

- Badge transform: `translate3d(calc(-50% + bx*spread), calc(-50% + by*spread*sy), 0) scale(calc(.3 + .7*bk))`, opacity `bk`.
- Bob: `translateY(-5px) rotate(-r)` → `translateY(6px) rotate(r)`.
- Glass: padding 12, radius 18, 1px `--aa-glass-line`, `backdrop-filter: blur(12px) saturate(1.5)`, shadow `0 14px 30px -16px shade, inset 0 1px 0 glass-line`.
- Hello: "You're in" or "Welcome back, {first}" at 22/800, then "Opening your Home" at 14.5/700. It sits at `translate3d(0, cy+92px, 0)` and shows in done after .3s.
- `cheer()`: each glass animates `[none, translateY(-16px) scale(1.14) rotate(-8deg), none]` over 700ms, delay `i*90`, bounce.

**Welcome carousel (L170-191, L1064-1097):**
- Slides, verbatim:
  1. `Layers`. "All four sub-tests in one place" / "Practise Listening, Reading, Writing and Speaking, then sit full mocks under real exam timing."
  2. `Sparkle`. "Feedback that shows what to fix" / "AI feedback on your Writing and Speaking, plus expert tutor reviews when you want a closer look."
  3. `Users`. "Learn with Dr Ahmed Hesham" / "Live classes, video lessons and recall vocabulary, with progress tracking towards Grade B in every sub-test."
- Position: `translate3d(0, top*.44, 0)`, height `top*.56 - 34px`, rows `minmax(0,1fr) auto`.
- Track: `translate3d(-100%*i)` over .65s spring.
- Slide: padding `0 28px`; h3 21/800, line-height 1.2; p max 36ch, 14.5/600, line-height 1.45.
- Dots:
  - 44×44 hit area; 8×8 dot at aa-on 55%.
  - Current dot: 28px wide at 32%, with an `::after` fill `scaleX(0→1)` over 6s linear while auto. It pauses on hover or focus.
  - A 44px play/pause button, hidden under reduced motion.
- Auto-advance: every 6000ms on a 250ms ticker, only when auto is on, not held, `!document.hidden` and visible. It stops for good on any carousel pointerdown (except the play button), a dot click, a swipe (72px, `touch-action: pan-y`) or arrow keys. Never with reduced motion.
- Accessibility:
  - `<section aria-roledescription="carousel" aria-label="What you get">`.
  - Slides: `role=group aria-roledescription=slide aria-label="n of 3"`; inactive slides get `inert` and `aria-hidden`.
  - The track is `aria-live` `off` while auto, `polite` otherwise.

**Sheet, handle, bar, steps, panes (L193-240, L365-383, L926-959, L1040-1062):**
- Sheet:
  - `z-index:3`, flex column, surface, radius `30px 30px 0 0`, shadow `0 -20px 50px -24px var(--aa-shade)`.
  - `translate3d(0, var(--aa-top), 0)` over .8s spring. Done uses `.75s cubic-bezier(.5,0,.2,1)`.
  - The intro (`translate3d(0, calc(100cqh + 30px), 0)`, no transition) runs only on client-side entry, for example after sign-out. A cold document load server-renders the settled state, so first paint never waits for JS.
- Grab handle:
  - A 44px button with `margin-bottom:-6px`. `::before` is 44×5 in line colour; on hover, 52px and violet 40% in line.
  - Disabled in slim.
  - Drag: `dy>0` moves `dy*.5`; `dy<0` moves `max(dy,-260)`. On release with `|dy|>6`: `dy<-50` expands and `dy>50` collapses.
  - A click toggles, unless it comes within 400ms of a drag.
  - `aria-label` "Expand the form" / "Shrink the form", plus `aria-expanded`.
  - `.aa-x` is applied automatically while the native keyboard is open in welcome or form mode (D20). The handle drag plays `cue('swipe')`.
- Bar (min-height 44, gap 10, mb 10):
  - Back: 44×44, radius 14, line border, `.92` press, `ChevronLeft`, labelled "Back to {name}".
  - Tabs: `seg` with `role=tablist aria-label="Log in or create an account"`, tabs "Log in" / "Create account". Arrow, Home and End keys; only the selected tab is `tabIndex=0`. The knob is placed without transition the first time, then animates.
  - Tab clicks: `go('/sign-in?step=login' | '/register?step=1', { dir: ±1, focus: tabId })`.
- Steps (slim):
  - Absolute, `left/right:16px`, `bottom: calc(100% + 16px)`, 3 columns.
  - Node: 31px with a 2px border. Connector: 3px at top 14px, fill `scaleX` over .6s spring (delay .1s). The current node scales 1.12; done nodes show a check.
  - Labels 12.5/800, max 13ch: "About you", "Your exam", "Secure your account". Screen-reader suffix ", done" / ", current step"; `aria-current="step"`; the list is labelled "Create account progress".
- Pane:
  - Grid, gap 14, each child `min-width:0`.
  - Head icon tile: 52px, radius 17, lavender with a 26px violet icon, popping in with `.7s bounce .08s`. Ping dot: 14px red with a 3px surface ring.
  - h2: 24/800, `-.02em`, line-height 1.15, `text-wrap: balance`. Sub: 14.5px muted, line-height 1.45, with emphasised parts in ink/800 and `word-break: break-all`.
- Pane transition:
  - Out (in `go()`, before `router.push`): 170ms ease-in to `opacity:0; translateX(-26*dir px)`.
  - In (on mount, keyed by `pathname + step`): 480ms, delay 70ms, `cubic-bezier(.22,1,.36,1)`, from `opacity:0; translateX(30*dir px)`.
  - Reduced motion: instant.
  - Afterwards: `scroll.scrollTop = 0`, then focus the pane's h2 (`preventScroll`) unless `o.focus` is given.
  - Browser or hardware Back plays the enter animation only.

**Controls:**
- **Floating-label field** (L257-282):
  - Box min-height 58. Input height 55, padding `19px 0 3px`, 16px text.
  - Label: absolute, `top:50%; translateY(-50%)`, 15.5/600, line-height 1.25, muted, ellipsis.
  - Floated (focus, value or autofill): `translateY(calc(-50% - 13px)) scale(.8)`, 800, `max-width:125%`, violet while focused. Transition `transform .3s spring, color .2s`.
  - The placeholder is transparent unless the field is focused and empty.
  - Focus: violet border, `box-shadow: 0 0 0 4px color-mix(violet var(--aa-gl)), 0 12px 28px -14px color-mix(violet 65%)`. The 18px lead icon goes muted → violet.
  - Bad: red border, the same glow in red (50% on the drop shadow), label and icon in `--aa-red-ink`.
  - Autofill: `aa-af` adds `.aa-has`; `aa-afx` with an empty value, or `focusout` with an empty value, removes it. Use `-webkit-text-fill-color: var(--ink)` and an inset `0 0 0 40px var(--surface)`.
- **Error line:** `<p id="{id}-err">` 13/700, line-height 1.35, `--aa-red-ink`, `CircleAlert` 16px, hidden when empty. The input gets `aria-invalid` and `aria-describedby` (hint ids plus the error id).
- **Hint:** 12.5px muted, line-height 1.4.
- **Password peek:** 44×44, `margin-right:-10px`, radius 12, `Eye`/`EyeOff` 20px, `aria-pressed`, `aria-controls`, labelled "Show password".
- **Submit** (L306-320): `aa-big`, min-height 52, 16px.
  - busy: the label fades to opacity 0 / scale .9; a 20px spinner (2.5px border at `currentColor` 30%, top border `currentColor`, .7s linear).
  - done: background `--aa-ok`, text surface, shadow `0 10px 22px -12px --aa-ok`; a 22px check (stroke 3) draws its dash of 24 in .4s with .1s delay.
  - Disabled but idle: opacity .5.
- **Link button:** min-height 44, padding `0 4px`, violet 14/800, radius 10.
- **Or-divider:** 12.5/800, `.08em`, uppercase, 1px line rules.
- **Social row** (L321-339):
  - Grid `repeat(N, minmax(0,1fr))` with N from the catalog (D18), gap 8.
  - Button: min-height 48, radius 14, 1.5px line, background `color-mix(surface 90%, lavender)`, shadow `0 1px 2px rgb(15 23 42/.06), 0 8px 18px -12px rgb(15 23 42/.28)`, padding `0 4px`, gap 6, 12.5/800, `-.01em`. At ≥900px: padding `0 8px`, gap 8, 13.5px.
  - Icon 20px. Active `scale(.85) rotate(-6deg)`; hover `translateY(-1px) scale(1.1)`.
  - Enter: `aa-socin .55s spring` with delays .12 / .19 / .26s.
  - Busy: an 18px spinner replaces the logo.
  - Labels "Google", "Facebook", "LinkedIn"; `aria-label="Continue with {Name}"`.
- **Switch** (L296-304): a 54×44 `role=switch` with `aria-checked`. Track 48×28, padding 3, `color-mix(muted 70%, surface-2)` → violet. 22px thumb moves `translateX(20px)` over .45s bounce to on-violet. Bad: `0 0 0 2px var(--red)` ring. Label 14/700.
- **Profession tiles** (L385-400):
  - 3 columns, gap 8. Tile: min-height 88, radius 16, 12.5/800.
  - Icon tile: 38px, radius 12, surface-2 with a violet icon. Checked: violet with on-violet, `scale(1.08) rotate(-6deg)`.
  - Tick: 20px violet, pops in. Checked tile: `color-mix(lavender 55%, surface)` with a violet border.
  - A real radio sits underneath (opacity 0, `inset:0`). Radio change plays `cue('select')`.
- **Country chips** (L401-407): min-height 44, padding `0 16px`, pill, 14/800. Checked: violet, with a check that pops.
- **Strength meter** (L409-423, L1195-1207):
  - 4 bars, 6px tall, gap 5. Colours: muted, red, amber, blue, green.
  - Labels: "Not set yet", "Weak", "Fair", "Good", "Strong", and "Very strong" when every check passes and length is at least `PASSWORD_MIN_LENGTH + 4`. Label colour: `color-mix(col 60%, ink)`.
  - Requirements in 2 columns: "10+ characters" (D5), "Upper & lower case", "A number", "A symbol". Each has a screen-reader " (done)" / " (not yet)".
- **OTP** (L341-352, L1126-1166):
  - Boxes `flex:1 1 0; width:0; max-width:54px; height:60px`, radius 16, 1.5px line, 24/800 tabular, violet caret. Gap `clamp(5px,2cqw,8px)`. Box 3 gets `margin-right:6px`.
  - Filled: border violet 55% in line, background lavender 45% in surface, `aa-tick .3s bounce`. Focus: 4px violet 18% ring. Bad: red borders.
  - Behaviour:
    - Focus selects the box.
    - A letter typed into a filled box is dropped.
    - A full 6-digit paste fills from box 0; a partial paste fills from the current box.
    - Autofill and long input are spread across the boxes.
    - Backspace on an empty box clears and focuses the previous one. Left and Right arrows move.
  - Box 0 has `autocomplete=one-time-code`; the rest are `off`. All are `inputmode=numeric pattern=[0-9]*`. Boxes 2-6 are labelled "Digit n of 6". The group label is "{label}, 6 digits".
- **Locked ring** (L354-362): 132px, r52, stroke 8, surface-2 track, violet value (round cap, .3s linear). Number 34/800, "seconds" 12/700 muted.
- **Big OK** (L425-430): 92px, radius 30, `--aa-ok`, shadow `0 18px 40px -18px aa-ok`. Pops in over .8s bounce; the 46px check draws over .6s with .35s delay.
- **Quick unlock** (L431-449):
  - Avatar: 68px, radius 24, `linear-gradient(135deg, sky-mid, sky-low)`, initials 22/800.
  - Scan tile: 120px, radius 38. A ping ring runs over 2.4s. A 3px scan line moves `translateY(16px→100px)` over .65s alternate.
  - Success: the tile turns `aa-ok` and the fingerprint becomes a check.
- **Offline banner** (L219-223): amber 14% on surface, border amber 40% in line, radius 16, 13.5px. Copy (L717): "**You're offline.** Logging in and sending codes need a connection, so those buttons are paused. What you've typed stays here."

**Behaviour (all A increments):**
1. **Validation only after submit** (L830-898). Each form has a `tried` flag.
   - Before `tried`: no errors. Remove every `required` attribute and add `noValidate`.
   - On a failed submit:
     - set every field error
     - `cue('error')`
     - shake the first bad `.field` (WAAPI `0,-9,8,-5,3,0` px over 440ms ease-out; skipped under reduced motion)
     - focus that field
     - `shout()` the single message, or "N things to fix. a. b."
   - After `tried`: re-validate on every input.
   - Register: `useForm({ resolver: zodResolver(signupPayloadSchema), mode: 'onSubmit' })`. Each Continue calls `trigger(stepFields)` and sets `tried[step]`; each field uses `register(name, { onChange: () => tried[step] && trigger(name) })`.
   - A rejected OTP clears as the user retypes (L1144).
2. **The screen never shifts on focus** (L750-777):
   - The root uses `overflow:clip`, and a `scroll` listener resets `scrollTop`/`scrollLeft` to 0.
   - On `focusin` of input, select or textarea, in the next rAF:
     - reset the root scroll;
     - `if (document.scrollingElement.scrollTop) scrollTo(0,0)`;
     - then `keepFieldVisible` scrolls only `.aa-scroll`. When the field is within 16px of the bottom, `scrollTop += r.bottom - sr.bottom + 28`; mirrored at the top.
   - While mounted: `html:has(.aa-root) { overflow: clip; overscroll-behavior: none }`, plus a window `scroll` listener that resets to 0.
3. **Keyboard.** Native: Capacitor `KeyboardResize.Body` shrinks the body; the root follows `--app-viewport-height`; `.aa-x` is applied automatically. iOS Safari on the web may still pan the visual viewport (risk R8).
4. **Offline.** `.aa-off` shows the banner. Every `net` button (log in, social, send/verify/resend code, update password, create account) is disabled with `aria-describedby` pointing at the banner. It announces "You're offline. Buttons that need a connection are paused." / "You're back online." Typed values are kept.
5. **Toasts and cues.** Use `notify` (P2) and `cue` (P1). "New code sent" uses `notify`.
6. **Win choreography** (L908-917). It is the success exit for sign-in, MFA, device, verify, social callback and quick unlock:
   - The button goes to `done`, the ECG to `ok`, and `cue('success')` plays.
   - Hello title: "Welcome back, {first word of displayName}", else "You're in". Verify uses "You're all set, {first}".
   - `say(announce + ' Opening your Home.')`.
   - `router.prefetch(href)` immediately.
   - At 420ms: `data-aa-mode="done"`. At 1750ms: `router.replace(href)`. With reduced motion: 0ms and 350ms.
   - `href = resolveAuthenticatedDestination(currentUser, next)` (or `resolvePostAuthDestination`, as today).
7. **Arrival-only redirects.**
   - `AuthPageGate` (`auth-page-gate.tsx` L18-40): `const decided = useRef(false)`. Redirect only on the first effect run where `!loading`. Skip on `step=quick`.
   - The same guard goes on the `isAuthenticated` and `!pendingMfaChallenge` / `!pendingDeviceChallenge` redirects in `mfa/challenge` and `device/verify` page-contents (L14-28), and on the `user?.isEmailVerified` redirect in verify-email (L145-154). Otherwise they cut the 1.75s win short.

**Server error mapping:**

| Code | Shown |
|---|---|
| `invalid_credentials` | under password: "Email or password is incorrect." (D8) |
| `rate_limited` (429) | `go('?step=locked')`, 60s (AuthBruteforce window, `Program.cs` L462-472) |
| `email_already_registered` | back to step 1, email field: "An account with that email already exists." with an inline "Log in instead" link |
| `first_name_required`, `last_name_required`, `mobile_number_required` | step 1 field |
| `target_exam_date_*` | step 2 date field |
| `password_*` (`too_short`, `missing_case`, `missing_digit`, `missing_symbol`, `breached`, `equals_email`, `contains_email`) | password field, with the server message |
| `terms_required`, `privacy_required` | terms switch |
| `email_verification_required` | `go('/verify-email?next=')` |
| `subscription_expired` | keep `ExpiredSubscriptionModal` |
| desktop local-backend hint | keep the existing message (sign-in-form L182-189) |
| `auth_request_timeout` or network | "We couldn't reach the server. Check your connection and try again." |

**Validation copy** (L843-870), used by `validation.ts` and as the zod messages in `lib/auth/schemas.ts`:

| Rule | Message |
|---|---|
| First / last name empty | "Enter your first name" / "Enter your last name" (relax `min(2)` to `min(1)`) |
| Email | "Enter your email address" / "Enter an email like name@example.com" (`^[^\s@]+@[^\s@]+\.[^\s@]{2,}$`) |
| Mobile | "Enter your mobile number" / "Enter a mobile number using digits only" |
| Profession / country | "Choose your profession" / "Choose where you plan to work" |
| Exam date | "Choose your exam date" / "Pick a date from today onwards" |
| New password | "Create a password" / "Your password needs " + listJoin(missing: "at least 10 characters", "upper and lower case letters", "a number", "a symbol") |
| Confirm | "Type your password again" / "The passwords don't match" |
| Terms | "Please agree to the Terms of Use and Privacy Policy to continue" |
| OTP | "Enter all 6 digits" |
| Login password | "Enter your password" |

---

#### A1 · Aurora shell and sign-in (welcome, login, locked)

**Files:**
- New: `components/auth/aurora/*` (above) and `lib/auth/password-policy.ts`.
- `app/(auth)/layout.tsx` (allowlist `/sign-in`).
- `components/auth/auth-page-gate.tsx` (arrival-only guard).
- `app/(auth)/sign-in/page-content.tsx`: picks the pane from `?step`; keeps the `package` deep-link resolution (L15-22).
- `components/auth/sign-in-form.tsx` is rewritten as `SignInPanes` (welcome, login, locked).
  - Keep: `signIn` routing (L144-195), reason/external messages (L45-76), the desktop hint, `ExpiredSubscriptionModal`, `method="post"` (L218-223).
  - Drop: `AuthScreenShell`, `AuthModeSwitch`, `PasswordField` and the lucide social icons.

**Panes:**
- **welcome:** "Your OET prep starts here" / "Practise, get feedback and track your way to Grade B in every sub-test."
  - Primary "Create free account" → `go('/register?step=1')`. It points at a not-yet-Aurora route until A2 and renders the old wizard; acceptable for one increment.
  - Ghost "I already have an account" → `go('/sign-in?step=login')`.
  - Divider "or continue with", then `SocialRow label="Sign up or log in with another account"`.
- **login:** "Welcome back" / "Log in to pick up where you left off."
  - Fields: Email (lead `Mail`, placeholder "you@example.com"), Password (lead `Lock`, peek).
  - Row: switch "Remember me" (default off; maps to `rememberMe`) and the link "Forgot password?" → `/forgot-password`.
  - Submit "Log in". Divider "or". `SocialRow label="Log in with another account"`.
  - Prefill the email from `?email`, else from `loadPasswordResetOtp()?.email`.
  - `?reason` or `?externalError` shows its message in an info box styled like the offline banner.
- **locked:** "Too many attempts" / "To keep your account safe, logging in is paused for a minute."
  - Countdown ring. "Try again" is disabled until 0, then `go('/sign-in?step=login', { focus: password })`.
  - Link "Reset password instead".

**Social sign-in** (unchanged contract): `buildExternalAuthStartHref(provider, next)` (`lib/auth-client.ts` L617) starts a full navigation. Providers come from `useSignupCatalog().externalAuthProviders`; when it is `[]`, there is no row.

**Tests (CI):**
- `components/auth/__tests__/sign-in-form.test.tsx` and `app/(auth)/sign-in/page.test.tsx`.
- New `aurora-fields.test.tsx` (floating label, OTP paste, switch aria) and `validation.test.ts`.
- `tests/static/frontend-heavy-imports.test.ts` L44-61: add `components/auth/aurora/*.tsx`.

**Parity:**
- [ ] Aurora: matches the prototype when the sky, 4 blobs, 2 ribbons and stars (dark only) animate with the L87-105 timings, and parallax moves blobs and badges by pointer or tilt.
- [ ] Monitor: matches when a P-QRS-T trace with beats 220px apart sweeps every 4.6s under the tagline, and reduced motion shows one still, full trace.
- [ ] Sheet ECG: matches when it redraws on every pane and wobbles amber-red for 1s on a wrong password.
- [ ] Lockup: matches when the "OET" letters drop in 90ms apart, the tagline fades at .55s and the badges pop at 480 + 110·i ms.
- [ ] Welcome: matches when the carousel shows (6s auto, pause, swipe, dots), with two CTAs and Google, Facebook and LinkedIn buttons with real logos and labels.
- [ ] Login: matches when the floating labels rise to the top edge on focus or fill with a violet glow, and the Remember me switch and Forgot link share a row.
- [ ] Validation: matches when nothing shows before the first submit; afterwards errors sit under fields, the first field shakes and is focused, one alert is announced, and errors update as you type.
- [ ] Locked: matches when a 429 shows the ring and Try again unlocks at 0.
- [ ] Win: matches when the button morphs to a green check, the sheet drops away (.75s), the aurora fills the screen with "Welcome back, {first}" / "Opening your Home", and Home opens at 1.75s (350ms with reduced motion).
- [ ] Handle: matches when a 50px drag up or down expands or collapses, a tap toggles, and the handle is hidden at 1280.
- [ ] Focus: matches when focusing a lower field scrolls only the sheet, nothing else moves, and no scrollbar shows.
- [ ] Desktop 1280: matches when the story panel sits left (lockup at 27.5cqw/33cqh, labelled badges, carousel at 57cqh) and the form panel sits right at 55% with a 34px radius and a 420px column.
- [ ] Dark: matches when the `.dark` class switches the night palette (stars visible, glass .08/.2) and no `prefers-color-scheme` rule exists in the code.
- [ ] Offline: matches when the amber banner shows, network buttons disable, and typed values remain.

---

#### A2 · Register 1-3 and created

**Files:**
- `components/auth/register/register-original-form.tsx` becomes `register-aurora-form.tsx`: 3 steps via `?step`. If the step is above 1 and an earlier step is invalid, `router.replace('?step=1')`. Keep `signUp`, the error mapping and attribution capture (L182-184, L191-214).
- `lib/auth/schemas.ts`: the messages above; password via `passwordChecks` (min 10); names min 1; `mobileNumber` and `examDate` stay required.
- `app/(auth)/register/success/page-content.tsx`: the created pane, with no query params and no timer. It reads `user` from context: no user → `/sign-in`; verified user → destination.
- Register keeps the session: use `useAuth().signUp(input)` and remove the `persistSession:false` call (commit b1c79ffe7 records no reason). Then `go('/register/success')`. This removes personal data from the URL (C8).
- Allowlist: add `/register` and `/register/success`.

**Panes:**
- **signup1:** "About you" / "Tell us who you are so your tutors know who they're helping."
  - First name / Last name (`aa-2col`, `minmax(0,1fr)` each), Email, Mobile number (required, D6).
  - Submit "Continue" with `ChevronRight`.
  - With `registrationToken` (social sign-up), the email is prefilled and read-only (the backend rejects a mismatch).
- **PhoneField** (L283-286, L1209-1220):
  - A visible "🇬🇧 +44" (15/800) with `ChevronDown` 14px and `border-right: 1px line`, under a native `<select>` at opacity 0 and 16px with `autocomplete=tel-country-code`.
  - Options: `COUNTRY_OPTIONS` (`lib/countries.ts`, 245 entries, priority first), shown as "{flag} {label} ({dial})".
  - Default: the `navigator.language` region when listed, else `'pk'` (L49).
  - Pasting or autofilling "+44 7700…" moves the longest matching dial code into the picker once a digit follows. If the current country already has that code (+1 US/CA), the selection stays.
  - Stored as `mobileNumber = dialCode + localDigits`. Local check: strip `[\s()-]` and require `^\d{6,14}$`.
  - This removes `react-select` from auth.
- **signup2:** "Your exam" / "We'll shape your practice around your profession and where you plan to work."
  - When the catalog has more than one exam type: `ChoiceChips legend="Your exam"`. Otherwise auto-select `examTypes[0]` (L129-136).
  - `ProfessionTiles legend="Your profession"`, filtered by exam type.
    - Icons: the prototype's 12 SVGs (L23-34), matched by a normalised id prefix (`replace(/[_\s]/g,'-')`): `dent`, `diet`, `medic`, `nurs`, `occupational`, `optom`, `pharm`, `physio`, `podia`, `radio`, `speech`, `vet`.
    - Fallback: the stethoscope (`aa-p-med`).
  - `ChoiceChips legend="Where do you plan to work?"` from `availableCountries` (backend, 10 options, D7). Nothing is preselected (L152-164).
  - Exam date: required, today or later (D6). `min` is today. Hint: "Not booked yet? Pick your best guess. You can change it later."
- **signup3:** "Secure your account" / "Pick a password you don't use anywhere else."
  - Password with meter, then Confirm.
  - Switch "I agree to the Terms of Use and Privacy Policy" (links to `/terms` and `/privacy` with `target="_blank" rel="noopener"`). It sets both `agreeToTerms` and `agreeToPrivacy` (Q9).
  - Switch "Email me study tips and course news" → `marketingOptIn`.
  - Submit "Create account".
- **created:** big OK; "Account created" / "Welcome aboard, {firstName}. One last step: confirm your email so your account stays secure."
  - Button "Verify my email" → `go('/verify-email')`.
  - At 380ms (0 with reduced motion): `cue('success')`, `burst(bigOk, 'accountCreated')` (after P8; until then the checklist marks the gap), `cheer()`.

**Delete in this commit:**
- `components/auth/country-code-select.tsx`, `lazy-country-code-select.tsx` and `country-code-select.test.tsx`.
- `tests/static/frontend-heavy-imports.test.ts` L14-28: the assertion becomes "the auth phone field imports no `react-select`".
- The `react-select` package stays in `package.json` until a CI lockfile job removes it.

**Tests (CI):**
- `app/(auth)/register/page.test.tsx`: the fixed country list renders as chips.
- `register/success/page.test.tsx`: no redirect timer.
- The static test.

**Parity:**
- [ ] Persistence: matches the prototype when Log in ⇄ Create account keeps the aurora mounted (no re-animation), the seg knob slides in .45s, and DevTools Network shows no document request.
- [ ] Step 1: matches when names sit side by side at 360px with no overflow, and pasting "+44 7700 900123" moves +44 into the picker.
- [ ] Step 2: matches when the profession tiles (3-up, 88px) show the prototype icons, the chips list the backend's 10 countries, and the exam date is required with its hint.
- [ ] Step 3: matches when the 4-bar meter and the 2×2 requirements tick live with the 10+ rule, and the Terms links open new tabs.
- [ ] Slim: matches when the lockup shrinks to half size with the tagline hidden, and the steps clear the status bar on notched and edge-to-edge phones.
- [ ] Created: matches when the big check pops, confetti bursts (110 particles), the badges hop, and "Verify my email" opens verify without the sheet re-entering.
- [ ] Back: matches when hardware Back walks register 3 → 2 → 1 → welcome.

---

#### A3 · Verify email inside the shell

**Files:**
- `git mv app/verify-email app/(auth)/verify-email`. The URL is unchanged; `auto-send-guard.ts` and its test move too.
- Allowlist: `/verify-email`.

**Pane:** icon `Mail`; "Verify your email" / "Enter the 6-digit code we sent to **{destinationHint || email}**."
- OTP label "6-digit code". Submit "Verify email".
- Resend: "Resend code in m:ss" during the existing 60s cooldown (L228; the server enforces it too), then "Resend code".
- Keep: challenge persistence in localStorage, `auto-send-guard`, `submitLockRef`, and auto-submit on the 6th digit (L260-317, L357-381).
- Drop "Change email": the backend has no pre-verification email change. With no session (privileged path), show "Back to log in".
- Success runs `win()` with "You're all set, {first}".

**Tests (CI):** the moved `page.test.tsx`. All 6 existing cases must hold: one send, survives a WebView kill, no silent rotate, resend, auto-submit on the 6th digit, duplicate-submit lock.

**Parity:**
- [ ] Matches the prototype when the resend countdown shows m:ss, the 6th digit auto-verifies, and success runs the win exit.

---

#### A4 · Forgot-password flow

**Files:**
- `app/(auth)/forgot-password/page-content.tsx` and `forgot-password/verify/page-content.tsx`: forgot, then check/code/new in one page. The code is kept in page state and never written to the URL (C9).
- `app/(auth)/reset-password/page-content.tsx` becomes a redirect to `/forgot-password/verify?step=code`. `lib/auth/routes.ts` `passwordCreate` stays `/reset-password` (now a shim).
- `app/(auth)/reset-password/success/page-content.tsx` becomes the forgotdone pane.
- Allowlist: the four routes.

**Panes:**
- **forgot:** icon `KeyRound`; "Reset your password" / "Enter the email you use for OET with Dr Ahmed Hesham and we'll send you a 6-digit code." When `firebaseOtp.smsEnabled`, add: "We'll text it if your mobile is on file."
  - Submit "Send code".
  - Keep `obtainFirebaseOtpRecaptchaToken` and `persistPasswordResetOtp`.
  - Then `go('/forgot-password/verify')` with no email in the URL; read it from `loadPasswordResetOtp()` and accept `?email` only from old links.
- **forgotcheck:** icon `Mail` with the ping dot, centred. "Check your email" ("Check your phone" for SMS) / "We sent a 6-digit code to **{hint}**. It can take a minute to arrive, so check your spam folder too."
  - Button "Enter the code" → `?step=code`.
- **forgotcode:** "Enter your code" / "Type the 6 digits from the email we sent to **{hint}**."
  - Submit "Continue" → `?step=new`.
  - "Resend code" calls `requestPasswordReset` again with a 60s cooldown.
- **forgotnew:** icon `Lock`; "Create a new password" / "You'll use it the next time you log in."
  - Fields with the meter; submit "Update password".
  - On `invalid_reset_token`: `router.replace('?step=code')`, clear the boxes, set the error "That code didn't work. Check the latest email and try again.", `ecgError()`, and keep the typed password.
  - `password_*` errors go under the field.
- **forgotdone:** big OK; "Password updated" / "You can now log in with your new password. We signed you out on your other devices." (`AuthService.cs` L567-575).
  - "Back to log in" → `go('/sign-in?step=login', { dir: -1, focus: password })`.
  - No 12s countdown.

**Tests (CI):** `forgot-password/verify/page.test.tsx` and `reset-password/success/page.test.tsx`.

**Parity:**
- [ ] Matches the prototype when forgot → check (ping) → code → new → done runs inside one sheet, the code never appears in the URL, a bad code returns to the code step with a wobble and the new password kept, and hardware Back walks new → code → check → forgot → login.

---

#### A5 · MFA, device verify, social callback

**Files:**
- `components/auth/mfa-challenge-form.tsx` and `app/(auth)/mfa/recovery/page-content.tsx` become one `MfaPane({ startInRecovery })`; recovery renders `<MfaPane startInRecovery />`.
- `device-challenge-form.tsx` and `device/verify/page-content.tsx`: presentational swap only. Keep the replacement selection, recaptcha and durable send claim.
- `auth/callback/[provider]/page-content.tsx`: the callback pane. Keep the fragment-token stripping (L40-67).
- Add the arrival-only guards.
- Allowlist: `/mfa/challenge`, `/mfa/recovery`, `/device/verify` and `/auth/callback/*`.

**Panes:**
- **mfa:** icon `ShieldCheck`; "Two-step verification" / "For extra security, confirm it's you. Signing in as **{pendingMfaChallenge.email}**."
  - OTP label "Code from your authenticator app".
  - Recovery mode: field "Recovery code" (lead `KeyRound`), placeholder "e.g. 3F9A2-C71B0-8D4E6-0A5F1", hint "You saved these when you turned on two-step verification. Each one works once."
  - Submit "Verify". Toggle link "Use a recovery code" / "Use your authenticator app instead".
  - Recovery validation: strip spaces and dashes, then require `^[0-9A-F]{10}$|^[0-9A-F]{20}$` (case-insensitive; `AuthenticatorTotp.cs` L51-55). Error: "Enter a recovery code like 3F9A2-C71B0-8D4E6-0A5F1". Send the code with spaces removed.
- **device:** "Verify this device" / "Choose a device to replace", with `AuroraOtp` and `AuroraSubmit`. The replacement radios use chip-style tiles.
- **callback:** "Signing you in with {Provider}", with a status line in the social-button spinner style.
  - `authenticated` → `win({ announce: 'Signed in with {Provider}.' })`.
  - `registration_required` → `go('/register?step=1&…')`.
  - Error → error line, `ecgError()`, and "Back to log in".

**Tests (CI):** `components/auth/device-challenge-form.test.tsx` and `auth/callback/[provider]/page.test.tsx`.

**Parity:**
- [ ] Matches the prototype when 6 OTP boxes accept paste, autofill and the number pad, "Use a recovery code" swaps in place, and success runs the win exit with no premature redirect.

---

#### A6 · Remove dead auth components

Delete:
- `auth-mode-switch.tsx`
- `register-form.tsx` with `__tests__/register-form.test.tsx`
- `register/register-{personal,enrollment,security}-step.tsx`, `register-step-progress.tsx`, `register-error-text.tsx`, `register/target-countries.ts`
- `password-field.tsx` and `themed-password-input.tsx`. Grep first; `mfa-setup-card.tsx` uses only `OtpCodeInput`, which stays.
- The sign-in, wizard and success classes in `auth-screen-shell.module.scss` that nothing references any more.

Update `tests/static/frontend-heavy-imports.test.ts` L44-61.

**Parity:** none. Acceptance: no import of a deleted path remains (CI build).

---

#### A7 · Biometric quick unlock (blocked on Q10)

**`lib/mobile/biometric-auth.ts`** fix (it has no callers today):
- `checkBiometry()` returns `{ isAvailable, biometryType: BiometryType }`.
- `authenticate({ reason: 'Unlock OET with Dr Ahmed Hesham', cancelTitle: 'Use password', allowDeviceCredential: true, iosFallbackTitle: 'Use passcode', androidTitle: 'Unlock OET', androidSubtitle: "Confirm it's you" })` returns `{ verified: true }`.
- On a `BiometryError`, return its `code`: `userCancel` is silent; `biometryLockout` shows "Too many tries. Use your password."
- Add `lib/mobile/biometric-auth.test.ts` with the plugin mocked.

**Quick pane:**
- Shown only when all of these hold: `isNativeMobilePlatform()`, `isBiometricAvailable()`, a stored session exists, and the Preferences flag `oet.auth.quickUnlock === '1'`.
- `mobile-runtime-bridge.tsx` routes a cold start to `/sign-in?step=quick` when they hold.
- Unlock: `authenticateWithBiometrics()` → scan animation (1500ms; 200ms with reduced motion) → `revalidateSessionSilent()` → `win({ announce: 'Unlocked.' })`.
- Avatar initials and "Welcome back, {first}" come from the stored `currentUser`; the email is the sub.
- "Use password instead": `signOut()`, then `go('/sign-in?step=login', { focus: password })` with the email prefilled.
- The opt-in control belongs to the Settings phase (Q10).

**Parity:**
- [ ] Matches the prototype when the scan line sweeps, the tile turns green with a check, and the win exit runs.
- [ ] Matches when "Use password instead" lands on login with the email prefilled.

---

## 3. Cross-cutting rules (apply to every increment)

1. **Dark mode is class-based.**
   - Prototype `:root[data-theme="dark"]` becomes `:root.dark`. Prototype "System" (no `data-theme`) is next-themes `system`, which adds `.dark` itself. The storage key is next-themes `theme`, not `oet-proto-theme`.
   - In SCSS modules, dark is `:global(.dark) .x`. In Tailwind it is `dark:`.
   - Never write `prefers-color-scheme` in app CSS or TS (frontend.instructions.md L35). The prototype's `@media (prefers-color-scheme: dark)` blocks are not ported.
   - Native status-bar colour follows the class (F7).
2. **Reduced motion has two sources, and both must work:** the OS setting and the in-app toggle (`html.a11y-reduce-motion` plus `MotionConfig reducedMotion="always"`).
   - React code reads `useReducedMotionConfig()`.
   - Non-React code reads `isMotionReduced()`.
   - CSS uses `html.a11y-reduce-motion` and `@media (prefers-reduced-motion: reduce)` (both allowed).
   - Every width, stroke, count-up, confetti, WAAPI and view-transition animation checks one of them.
   - Reduced motion means durations near zero, delays at 0, no confetti, no tilt or parallax, count-ups show the final value, route and theme changes are instant, the heartbeat is still, and the carousel does not auto-advance.
3. **Motion:**
   - Import only from `motion/react` (never `framer-motion`).
   - `--ease-spring` / `motionTokens.ease.standard` for everything except elements of 64px or less, which may use bounce.
   - Values from the F3 table, not invented ones.
4. **Tokens over literals:**
   - Colours come from F1 tokens. Literal hex is allowed only in brand logos (social SVGs) and the confetti palette.
   - Shadows use `shadow-(--shadow-*)`.
   - Radii use `rounded-{key,seg,icon,tile,control,row,list,card,dock,sheet}`.
   - z-index uses `z-(--z-*)`.
   - `bg-primary` text is `text-on-primary`.
   - Text on soft fills uses `text-*-ink`.
5. **360px fit:**
   - No horizontal page scroll at 360px on any learner or auth screen.
   - 16px side gutters.
   - Long emails and names wrap (`[overflow-wrap:anywhere]`, `min-w-0` on flex children).
   - OTP boxes shrink, and social labels ellipsise.
6. **Type:**
   - 12px floor on learner and auth.
   - Font sizes in rem (D4).
   - Inputs at 16px.
   - `tabular-nums` on numbers.
7. **Safe area and viewport:**
   - Use only `var(--safe-area-inset-*)`, never raw `env()` outside `app/globals.css` (F5 test).
   - Full-height surfaces use `var(--app-viewport-height,100dvh)`.
8. **Hidden scrollbars:** via `.native-scroll` on learner roots, the Aurora root and sheet content. Admin and expert keep scrollbars.
9. **Accessibility:**
   - Every gesture has a keyboard path: swipe actions are also in the long-press action sheet, `contextmenu` (Menu / Shift+F10) opens it, and desktop rows show visible buttons.
   - Sheets and overlays: focus trap, Escape, focus return, Android back via `pushOverlay`.
   - Live regions: one polite status region for toasts and snackbars; auth uses `say`/`shout`.
   - Touch targets are 44px or larger; 40px icon buttons get a 44px hit area through padding where they sit at a screen edge.
   - Count-ups expose only the final value to screen readers.
   - Never put `user-select:none` or long-press on passages, case notes or highlightable text.
10. **Domain invariants:**
    - Pass marks and pass tests come only from `lib/scoring.ts`.
    - Module and feature gates come from `useEnabledModules` / `isFeatureFlaggedItemVisible`.
    - Level and XP come from the server.
    - HTTP goes through `apiClient`; auth refresh goes through `lib/auth-client.ts`.
11. **Copy:** UK English, sentence case, no exclamation marks in system copy. Prototype strings are copied verbatim unless §1.5 lists a backend-driven change.
12. **Admin/expert isolation:**
    - Admin keeps its look via `.admin-compact-theme` variables (border, surface, background already; radius and weight added in P3).
    - Learner-only CSS keys off `html[data-shell-mode]`, `.native-scroll`, `[data-learner-chrome]` or `.aa-root`.
13. **Compute:** nothing is built, tested, linted or type-checked locally. A claim that something passes must quote the GitHub Actions workflow, run, job and step.

---

## 4. Open questions (consolidated)

| # | Question | Blocks | Default if unanswered |
|---|---|---|---|
| Q1 | **Default theme.** The prototype defaults to System; the app uses `defaultTheme="light"` (`theme-provider.tsx` L10). System turns dark on for every dark-OS user on every page, including admin, expert and screens not yet checked in dark. Which default ships? | F7 (one line) | Keep `light` |
| Q2 | **Shared tokens and primitives reach admin and expert.** Admin already scopes border, surface and background, and P3 scopes radius and weight. Admin still inherits on-primary, dark status tones, dark muted and lavender, and the slower `MotionSection`/`MotionItem` rise (7 admin and 4 expert files). `/expert` has no scope class, so it also takes the learner Button and Card look (16/24px radius, weight 800). Accept, or add an `.expert-scope` class that pins the old values? | F1, F3, P3 | Accept for admin; ask before P3 for expert |
| Q3 | **Grammar and Live classes.** The approved prototype's More sheet includes both, but they were hidden from candidates on 2026-05-27 ("sample-test alignment"; `learner-dashboard-shell.test.tsx` L40-46, `oet-sample-test-alignment.spec.ts` L55). Does the prototype override that directive (spec: More sheet only, never the sidebar), or should both tiles be dropped? | S2 | Drop both tiles |
| Q4 | **Notification dismiss and mark-unread.** Only `POST /v1/notifications/{id}/read` and `/read-all` exist (`lib/notifications-api.ts` L72-85). Add `DELETE /v1/notifications/{id}` and `POST /{id}/unread` in Phase 1, or ship swipe-right Mark read only? | P7 | Mark read only |
| Q5 | **Lockfile for `canvas-confetti@1.9.3`.** CI uses `--frozen-lockfile`. Is a resolution-only local `pnpm add canvas-confetti@1.9.3 @types/canvas-confetti@1.9.0 --lockfile-only --ignore-scripts` acceptable under the GitHub-Actions-only policy, or must a `workflow_dispatch` job produce the lockfile commit? | P8, A2 confetti | P8 waits |
| Q6 | **Error reference.** The prototype's error state shows a support reference (e.g. OET-7F3K-29), but API errors carry no correlation id (`ApiError`, `lib/api/client.ts` L130-146). Add a correlation id to API error responses in Phase 1, or hide the chip until later? | P6 | Chip hidden |
| Q7 | **Mobile number and exam date.** The prototype marks both "(optional)"; the backend requires both (`AuthService.cs` L112, L117-126). Keep them required, or relax the backend? | A2 | Required |
| Q8 | **Password policy.** Backend default is 10+ with mixed case, a digit and a symbol, and admins can change it at runtime ("passwordpolicy" settings). Does production override it? If so, should `/v1/auth/catalog/signup` expose the active policy so the meter is not hard-coded? | A2 | Hard-coded 10 |
| Q9 | **Consent.** One switch "I agree to the Terms of Use and Privacy Policy" sets both `agreeToTerms` and `agreeToPrivacy`. Is a combined switch legally acceptable? | A2 | Two switches with the same styling |
| Q10 | **Quick unlock.** Ship an opt-in biometric app lock on native cold start? Where does the user opt in: a Settings switch, or a one-time prompt after the first password sign-in? | A7 | A7 waits |

---

## 5. Parity review procedure (run after each increment's deploy is green)

There is no local dev server or preview environment, so parity is reviewed on production right after the increment's `Build & Deploy` and health checks pass. Keep increments small enough that a gap is fixed forward in the next commit; revert with a new commit, never by force-push.

1. **Set up.** Open the live app (`https://app.oetwithdrhesham.co.uk`) and the prototype (`docs/mobile-redesign/prototype/index.html` opened as a file, viewing only; or the live copy linked in the README) side by side.
2. **Matrix.** For every screen the increment touches, check:
   - widths 360×780, 390×844 and 1280×800
   - light and dark
   - reduced motion off, OS reduced motion on, and in-app toggle on (Settings → Accessibility)
   - RTL spot-check for S3
3. **Devices.** Increments touching F5, F7, S2, S4 or A* are also checked:
   - in the Android app (the Capacitor shell loads the live site): edge-to-edge insets, status-bar theme, back button, keyboard, haptics
   - on an iPhone with a notch (Safari or TestFlight): safe area, keyboard pan, view transitions on iOS 18+
4. **Measure, don't eyeball.** In DevTools, sample computed `background-color`, `border-color`, `box-shadow`, `border-radius`, `font-size`/`weight`/`letter-spacing`, transition and animation durations and easings, and compare with the values in the increment. Contrast-check text pairs (D2) with a tool. Check `Network` for no document request on in-app navigation (S2, A2).
5. **Walk the increment's parity checklist line by line.** Each line passes, or gets one of:
   - **gap**: fixed in a follow-up commit through the same ship loop;
   - **equal-or-better**: added to §1.5 of this file with a reason, in the same follow-up commit.
6. **Automated support (CI only).** Update or add Playwright checks in `qa-smoke.yml` where a value is cheap to assert, for example:
   - `mobile-motion-consistency.spec.ts` (press 220ms)
   - `oet-sample-test-alignment.spec.ts` (sidebar items)
   - a screenshot of `/` at 390 light and dark after S2
7. **Record.** Append the result to `.github/agent-state.local.md`: increment, SHA, matrix covered, lines passed, gaps and their follow-up SHAs. Then report 2-3 lines of what shipped.
8. **Phase exit.** Phase 1 is done when every increment's checklist passes or is documented in §1.5, Q-blocked items are either answered and shipped or explicitly deferred by the owner, and the README parity review (360/390/1280, light/dark, reduced motion) passes on Home, Practice tab root, More sheet, Notifications page, Settings and every Aurora pane.

---

## 6. Gaps found by review (completeness critic, 2026-10-11)

Method: `prototype/index.html` read in full; every `mod/*.js` read or skimmed for shell, token, primitive, gesture, feedback and auth behaviour; each item checked against §1-§5 above. Reading only; nothing was run. Each gap names the increment that absorbs it. Two new increments are proposed: **P9** (card tilt, after P3) and **S6** (tour parity, after S2).

| Increment | Gaps |
|---|---|
| Ship loop, Q5, P6, §5 | V1-V4 (AGENTS.md) |
| F2 | G13 |
| F4 + S4 | G9 |
| F7 + S3 | G2, G3, G4 |
| S2 | G1, G5, G6 |
| S6 (new) | G7 |
| P1 | G24, G25 |
| P2 + P4 | G17, G18, G19 |
| P3 | G8, G11, G12 |
| P5 | G15 |
| P6 | G14, G16 |
| P7 | G20, G21, G22, G23 |
| P8 | G26, G27, G28 |
| P9 (new) | G10 |
| A0-A5 | G29-G35 |
| §1.5 | D21-D28 |

### 6.1 AGENTS.md conflicts in this spec (fix before F1)

- **V1. §2.0 step 2 runs `pnpm run ship:gate` locally.** That script (`scripts/ship/pre-push-gate.mjs`) runs TypeScript `parseDiagnostics` on the dev machine, which is an ANALYZE/VERIFY workload. The 2026-09-11 compute directive "overrides every other instruction", including the 2026-08-24 Ship-It step that asks for the gate. **Fix:** remove step 2 from the ship loop and ask the owner to confirm. If the gate is still wanted, run `node scripts/ship/pre-push-gate.mjs` as the first step of `deploy.yml` on GitHub Actions.
- **V2. Q5 offers a local `pnpm add … --lockfile-only --ignore-scripts`.** That is dependency resolution on the dev machine, which §1's own compute policy and AGENTS.md forbid. **Fix:** delete that option. The only compliant path is a `workflow_dispatch` job, for example a new `.github/workflows/lockfile-update.yml`: checkout, `pnpm/action-setup`, `pnpm add canvas-confetti@1.9.3`, `pnpm add -D @types/canvas-confetti@1.9.0 --lockfile-only`, then commit `package.json` and `pnpm-lock.yaml`. The repo must be public for the run and made private again afterwards.
- **V3. The P6 OfflineBanner "Retry" never says how it checks the connection.** The obvious shortcut, a raw `fetch('/api/health')` from a component, bypasses `apiClient`. **Fix:** add `probeConnectivity(): Promise<boolean>` to `lib/api.ts`: an `apiClient` GET to an existing health endpoint with `skipAuthRetry: true` and a 4s timeout. `OfflineBanner` and the Aurora offline banner both call it. Parity: `components/ui/offline-banner.tsx` contains no `fetch(`.
- **V4. §5 step 1 opens `prototype/index.html` as a local file.** The prototype's JS then runs locally. This is low risk, but to remove any ambiguity, review parity against the live copy linked in the README.
- **Checked clean:**
  - No `prefers-color-scheme` in ported app CSS or TS. F7 and A0(b) remove both occurrences. `isMotionReduced()` reads only `prefers-reduced-motion`, which is allowed.
  - Motion imports come only from `motion/react`.
  - Pass marks come only from `lib/scoring.ts`: `OET_SCALED_PASS_B` (L100), `OET_SCALED_MAX` (L107) and `getWritingPassThreshold` (L400) exist.
  - HTTP goes through `apiClient` or `lib/auth-client.ts`.

### 6.2 Shell and navigation

- **G1. Overlays survive navigation (S2).**
  - Prototype: `go()` (index L793) closes the More sheet and the action sheet and cancels a pending long-press on every navigation.
  - The spec's `LearnerMoreSheet` is persistent, so browser Back/Forward, the bell link or a deep link leave it open.
  - **Fix:** in `LearnerChrome`'s pathname `useLayoutEffect`, call `setMoreOpen(false)`. `useLongPress` clears its timer on pathname change, which it reads from the chrome context.
  - Parity: matches when browser Back with More open closes the sheet and shows the previous route.
- **G2. A theme change after a forward navigation slides the screen (F7 + S3).**
  - Prototype: ns L626 sets `data-dir="ns-theme"` before the theme view transition, so the slide keyframes do not match.
  - The spec's slide rules key off `html[data-nav-dir]`. S3 sets it and never clears it, so `switchTheme` would play the forward slide.
  - **Fix:** `runRouteTransition` deletes `dataset.navDir` in `vt.finished.finally(...)`, and `switchTheme` deletes it before `startViewTransition`.
  - Parity: matches when switching theme right after a forward navigation is a pure crossfade.
- **G3. Shared-element "hero" transitions are missing (S3).**
  - Prototype: index L478 (Home Continue card) and L563 (Reading exam header title) both carry `view-transition-name: hero-reading`, so the card morphs into the header.
  - **Fix:**
    - `TransitionLink` gains `sharedName?: string`. On click, before `startViewTransition`, it sets `currentTarget.style.viewTransitionName = sharedName`.
    - The destination calls a new `useSharedTransitionName(name)` hook (`lib/navigation/view-transition.ts`). It sets the name on mount and clears it on `vt.finished`.
    - Add `html[data-nav-dir]::view-transition-group(*) { animation-duration: .42s; animation-timing-function: var(--ease-spring); }`.
    - Names must be unique in the document, or the browser skips the transition. That is why the source name is set only at click time.
  - Parity: matches when Continue morphs into the exam header over 420ms, and it is instant with reduced motion.
- **G4. Browser-UI Back has no transition (S3, optional, equal-or-better).**
  - Where `'navigation' in window`, listen to the `navigate` event. For `navigationType === 'traverse' && !event.hasUAVisualTransition`, run the `'back'`/`'fwd'` view transition chosen by `inferDirection`.
  - Skip it when the UA already animates (iOS edge swipe), so the screen never animates twice.
- **G5. Avatar initials fail contrast in dark (S2).**
  - index L95 uses `#fff` on the gradient. On dark `#a78bfa→#60a5fa` that is about 2.5:1 for 14px/800 text.
  - **Fix:** `text-on-primary` (`#ffffff` light, `#12091f` dark, about 7.6:1). Logged as D26.
  - Parity: matches when initials measure at least 4.5:1 in both themes.
- **G6. The bell dot does not animate (S2).**
  - Prototype: ns L39-40 and L251-256. The dot scales 0↔1 over .45s bounce when the unread count reaches or leaves 0. `aria-label` is "Notifications, N new" or "Notifications".
  - **Fix:** always render the dot with `transition-transform duration-[450ms] ease-bounce`, `scale-0` when unread is 0, and the same label strings.
  - Parity: matches when marking the last item read pops the dot out.
- **G7. Guided tour parity (new S6, after S2; keep driver.js, add no dependency).**
  - Prototype: tour.js is a six-step first-run spotlight covering Continue, Today's plan, the Practice tab, More, the AI button and the bell.
  - The spec routes "Take the tour" to `HelpCenterDrawer`, which costs an extra tap. The current theme also differs: `components/onboarding/tour.css` uses popover radius 16, and `lib/onboarding/tour-driver.ts` L71-73 uses overlay .6 and `stageRadius: 12`.
  - **Fix: `tour-driver.ts` options.**
    - `stagePadding: 6`, `overlayColor: '#11111a'`, `overlayOpacity: .58`.
    - `stageRadius`: target `border-top-left-radius + 6`, minimum 16 (tour L119). If driver.js cannot vary it per step, use 20 and log the difference in §1.5.
    - Buttons "Back" / "Next", and "Done" on the last step. `progressText: '{{current}} of {{total}}'`. `animate: !reduced`.
  - **Fix: `tour.css` (tour L14-60).**
    - Popover: radius 22, padding `12px 16px 14px`, width `min(340px, calc(100% - 32px))`, 1px `--color-border`, `shadow-(--shadow-lift)`, arrow 14px with radius 3.
    - Header: "Quick tour" tag (Compass 15px, 12/800, `.08em`, uppercase, violet), count 12/800 muted, and a 44px "Skip tour" button.
    - Title 18/800, `-.01em`, line-height 1.25, balanced. Body 14.5px / 1.5, muted.
    - Progress dots 7px; current dot violet at `scale(1.45)`; past dots violet 40% in line.
    - Buttons 44px, radius 14, 14.5px.
    - Popover entry: `opacity .2s` and `transform .5s var(--ease-bounce)` from `scale(.88)`.
    - Stage glide `.6s var(--ease-spring)`. On first show, the iris snaps open 48px wider, then closes in on the target.
    - Pulse ring: 2px violet, 2.2s spring, scale `1 + 24/size`. Hidden under reduced motion.
  - **Fix: steps** in `lib/onboarding/tours/learner-dashboard-tour.ts`. Use tour L68-81 copy verbatim, with these targets:
    - `learner-dashboard-continue`
    - `learner-dashboard-today`
    - `tab-practice` or `side-practice`
    - `tab-more` or `side-more`
    - `ai-fab` (phones only)
    - `notifications-bell`
    - Add `data-tour="notifications-bell"` to the bell and `side-*` attributes to `LearnerSideNav`.
  - **Fix: behaviour.**
    - Auto-start once, 1200ms after the first Home visit, unless a sheet, the level-up overlay or a refresh is showing.
    - Leaving `/` closes the tour silently and does not mark it done.
    - Done: `cue('success')`, `burst(nextBtn, { particleCount: 70, spread: 80, startVelocity: 30 })` and `notify('Tour done. Replay it from More')`. Skip: `notify('Tour skipped. Replay it from More')`.
    - A tap inside the highlight goes to Next. A tap on the dim shakes the popover over 380ms.
    - Swiping the popover left or right goes Next or Back.
    - Keys: Esc skips, → or Enter goes next, ← goes back, Tab is trapped.
    - The target scrolls into the area above the tab bar (`scroll-padding-bottom: var(--bottom-nav-height)` on `main`).
    - z-index `--z-tour`.
    - The More tile "Take the tour" starts the tour directly (going to `/` first). `HelpCenterDrawer` stays under Help.
  - Parity: matches when the spotlight irises in, glides .6s between the six targets, the bubble pops with an arrow, and Done fires confetti and the toast.
- **G8. No page-header or section primitive (P3).**
  - Prototype:
    - `.hello` (index L191): grid, gap 4, margin `6px 0 16px`, eyebrow plus `.h1` at 26px (32px at `desk:`, L231).
    - `.section` (L156-158): gap 12, `margin-top: 22px`.
    - `.section-head`: baseline, space-between, with a `.link` at 13.5/800 violet.
  - Screen phases will drift without a shared component.
  - **Fix:** if the existing `LearnerPageHero` maps one-to-one, restyle it rather than adding a second hero. Otherwise:
    - `components/ui/page-hello.tsx`: `PageHello({ eyebrow?, title, lead?, brand?: boolean })` renders `grid gap-1 mt-1.5 mb-4 rise`, with the title in `text-h1 desk:text-h1-lg text-balance`. `brand` swaps in `BrandHeadline` (G11).
    - `components/ui/section.tsx`: `Section({ title, action?: { label; href?; onClick? }, children })` renders `grid gap-3 mt-[22px]`; the head is `flex items-baseline justify-between gap-3`; the action is `text-label text-primary min-h-11`.
  - Parity: matches when h1 is 26px/800/-.02em at 390 and 32px at 1280.

### 6.3 Tokens, motion and surfaces

- **G9. Scroll variables restyle the whole page every frame (F4 + S4).**
  - Prototype: depth L11-12 register the vars with `@property … inherits: false`; L22 and L26 pull them in with `inherit`; L192-199 write only when the value changes.
  - S4 sets `--shell-scroll` on the chrome root. Because it inherits, it invalidates style for every descendant of `main` on each scroll frame.
  - **Fix:**
    ```css
    @property --shell-scroll { syntax: "<number>"; inherits: false; initial-value: 0; }
    @property --shell-glass  { syntax: "<number>"; inherits: false; initial-value: 0; }
    .glass-bar::before, .glass-bar::after { --shell-glass: inherit; }
    ```
    - Set `--shell-scroll` on the `.app-bloom` element and `--shell-glass` on the top bar.
    - Cache the last written values and skip unchanged writes.
  - Parity: matches when the DevTools Performance panel shows no style recalculation of `main`'s subtree while scrolling.
- **G10. Card tilt is missing (new P9; depth L53-188).**
  - The spec lists tilt only as a `data-swipe` reader and under the reduced-motion rule. No increment builds it.
  - **Fix:** `hooks/use-tilt.ts` exporting `useTilt<T extends HTMLElement>(opts?: { disabled?: boolean }): RefCallback<T>`.
  - **Spring:**
    - Stiffness 240, damping 21, `dt` clamped to .004-.032s.
    - State `[rotX, rotY, glow, scale, sheenX%, sheenY%]`; rest epsilons `[.02,.02,.004,.0004,.3,.3]`, with velocity at 4× each.
    - One shared rAF loop that sleeps when idle.
  - **Aim:**
    - `nx, ny ∈ [-1, 1]`.
    - `ax = -ny·base·min(1, 380/h)` and `ay = nx·base·min(1, 380/w)`, with the magnitude capped at `base`.
    - `base` is 5° for mouse and 3° for touch. Glow is 1 (mouse) or .6 (touch). Scale is 1.012 for mouse and 1 for touch.
  - **Paint:**
    - Use the individual `rotate: x y 0 Ndeg` and `scale` properties. `transform` belongs to `.pressable` and `.rise`.
    - Parent: `perspective: 900px`, with `perspective-origin` at the card centre.
    - Sheen `::before`: `radial-gradient(circle 190px at var(--tilt-mx) var(--tilt-my), color-mix(in srgb, var(--color-primary) 16%, transparent), transparent)`. It is `rgb(255 255 255 / .26)` on the violet feature card, with opacity = glow, `z-index: -1` and `border-radius: inherit`.
  - **Input:**
    - Mouse: follows while hovering, judged against the untilted rectangle.
    - Touch: press-tilt only while the finger is down; released on `pointercancel`.
  - **Off when:** reduced motion is on (either source), the element is inside `[data-swipe]`, the page scrolls, the window blurs, or the route changes.
  - **Consumers** (later phases): Home hero, Continue card, skill cards, Practice feature card, Results hero.
  - Parity: matches when a hovered card leans up to 5° toward the pointer with a moving violet sheen and springs flat with a slight overshoot, and nothing tilts with reduced motion.
- **G11. Brand headline moments are missing (P3; depth L30-50, L208-245).** The spec has the type token but no component.
  - **Fix:** `components/ui/brand-headline.tsx`, `BrandHeadline({ as = 'h1', children: string, size?: 'brand' | 'result' })`.
  - **Text:** `font-brand font-semibold tracking-[-.015em] leading-[1.12] text-brand desk:text-brand-lg [font-optical-sizing:auto] text-balance`. `result` is 24px.
  - **Mesh** on a `relative isolate` wrapper: `::before`/`::after` with `absolute inset-x-0 -inset-y-2.5 -z-10 rounded-full blur-[16px]`.
    - `::before`: violet 24% (40% 75% at 20% 50%) and blue 16% (34% 70% at 68% 34%). Drifts over 16s, alternating: (−7,3) → (5,−5) at scale 1.03 → (7,2) at scale .98.
    - `::after`: green 14% (36% 70% at 52% 78%) and violet 14% (30% 64% at 90% 58%). Drifts over 21s: (7,−3) at scale 1.02 → (−7,4) at scale .97.
    - Glow fades in over 1.1s (`::before`) and 1.4s with .15s delay (`::after`).
    - The ±7px drift keeps 360px phones free of horizontal scroll.
  - **Words:** one `inline-block` span per word, keeping real spaces. Each rises over `.85s var(--ease-spring)` from `translateY(.55em) rotate(4deg)` at opacity 0, `transform-origin: 0 100%`, delay `i·60 + 120ms`. It replays on every mount. `aria-label` carries the plain string and the word spans are `aria-hidden`.
  - **Reduced motion:** static.
  - **Consumers:** Home greeting, Results headline (24px), and the level-up heading (motivation L378).
  - Parity: matches when the Home headline renders in Fraunces with words rising 60ms apart over the slow glow.
- **G12. Button busy and done states are missing (P3).**
  - Prototype: index L333 has an 18px ring spinner (2.5px, `currentColor` at 40% with a solid top, .7s linear) that replaces the label at the same width. auth-a L309-318 adds a done check.
  - Today `button.tsx` L137-146 shows a 16px `Loader2` next to the label.
  - **Fix:**
    - `loading` hides the label (`opacity-0 scale-90`, width kept) and centres the 18px ring.
    - New `state?: 'idle' | 'busy' | 'done'`. `done` draws a 22px check (`stroke-dasharray: 24`, .4s, .1s delay) on `bg-success text-surface`.
    - Keep `aria-busy`. `AuroraSubmit` reuses this.
  - Parity: matches when a busy primary keeps its width and shows a centred 18px ring.
- **G13. Reduced motion removes press feedback (F2).**
  - globals.css L621/L635-638 and L708/L720-723 set `--pressable-active-scale: 1` and `.pressable:active { transform: none }`.
  - The prototype (index L350-353) keeps the end state and removes only the travel time.
  - **Fix:** delete those overrides. Durations already drop to .01ms.
  - Parity: matches when, with reduced motion, a pressed card shows .975 instantly.

### 6.4 Shared components and overlays

- **G14. No locked (entitlement) state (P6; illustrations L178-184, L590-607).**
  - **Fix:** `components/ui/locked-state.tsx`, `LockedState({ title, body, perks: string[], primary: { label; href }, secondary?: { label; onClick } })`, built on `EmptyState` (card mode) with the `locked` illustration at 140px.
    - Glow `::before`: `left: 50%; top: -100px; 340×260`, `radial-gradient(closest-side, color-mix(in srgb, var(--color-primary) 18%, transparent), transparent)`.
    - A violet `Pill` reading "Upgrade" with `Sparkle` 14px, above the title.
    - Perks: `grid gap-2 max-w-[320px] text-left`. Each perk is a bold 14.5px row with a 28px `rounded-key bg-success-soft text-success` tick (Check 16px).
    - Actions: `soft` "Not now" and `primary` "See plans". The primary sets `open` (the shackle lifts) and plays `cue('select')` before navigating to `/subscriptions`.
    - Copy and perks come from the product catalogue (`docs/OET_2026_MASTER_CATALOGUE_AI_CREDITS_ACCESS.md`). Never invent them.
  - Parity: matches when a gated module shows the art, the Upgrade pill, ticked perks and two buttons instead of a dead button.
- **G15. No search field or search-empty state (P5; index L235-236; illustrations L139-148, L479-513).**
  - **Fix: `components/ui/search-field.tsx`**, `SearchField({ value, onChange, placeholder, count?: string })`.
    - Box: `flex items-center gap-2.5 rounded-control border border-border bg-surface px-3.5 min-h-12 focus-glow`.
    - Muted Search icon at 20px.
    - Input: 16px, `enterKeyHint="search"`, `autoComplete="off"`, `spellCheck={false}`.
    - Clear button: 44px, `-mr-2.5 rounded-seg`, X at 18px, hidden when the field is empty, and it refocuses the input.
    - Live count: `role="status"` reading "6 papers", "No results" or "N results", linked through `aria-describedby`.
  - **Fix: `SearchEmpty({ query, suggestions, onPick, onClear })`**, which is `EmptyState card={false}` with `search-empty` at 128px.
    - Title: `No papers match "{q}"`.
    - Body: "Check the spelling, or search by topic or letter type instead."
    - A "Try" row of 44px pill chips: `border-border bg-surface text-primary text-label`, hover border violet 40%, `active:scale-95`, `cue('tap')`.
    - Action: "Clear search".
  - Parity: matches when an empty search shows the art, suggestion chips and Clear, and the count is announced.
- **G16. P6 polish.**
  - The empty and error title uses `text-h2` (18/800/-.01em). The spec's `text-lg` adds a 28px line height and no tracking.
  - `ErrorState` default body: "Your work is saved. Check your connection and try again." (illustrations L560).
  - When a state block swaps in place, for example from error to success: the card height animates over 460ms spring, the new view scales from .96 over 460ms bounce, and focus moves to the new title (illustrations L336-344).
  - Rows that need the network show a muted "Needs internet" pill at 60% opacity while offline, and turn green "Ready" on recovery (L162-168, L529).
- **G17. Consumers cannot see overlay state (F7 + P4).**
  - Prototype: listening L375/L696 pause audio and ignore arrow keys while a menu sheet is open; gestures L487 does the same for arrow keys.
  - **Fix:** `lib/mobile/overlay-stack.ts` adds:
    - `hasOpenOverlay(kind?: 'menu' | 'panel'): boolean`
    - `subscribeOverlays(cb): () => void`, ready for `useSyncExternalStore`
    - `pushOverlay(close, { kind = 'menu' })`
    - A Listening notes panel registers as `'panel'` and does not pause the audio.
  - Parity: matches when opening More during Listening playback holds the audio and the arrow keys stop changing questions.
- **G18. Toasts are hidden under an open sheet (P2 + P4).**
  - Radix Dialog sets `aria-hidden` on every sibling of the sheet portal and `pointer-events: none` on `body` until the content unmounts. With `forceMount` that is after the 500ms exit.
  - A toast or snackbar raised while a sheet is open or closing is therefore not announced, and Undo cannot be tapped. Examples: ActionSheet `afterClose` at 240ms, "Reference copied".
  - **Fix:**
    - The `FeedbackLayer` root gets an explicit `pointer-events: auto`.
    - `BottomSheet` renders a screen-reader-only `role="status"` mirror of the current toast text inside its content while open.
    - `FeedbackLayer` writes its own live text only while `hasOpenOverlay()` is false.
    - Add a test in `toast.test.tsx`: `notify()` while a `BottomSheet` is open is findable with `getByRole('status')` inside the dialog.
  - Parity: matches when VoiceOver reads "Moved to tomorrow" after Snooze, and Undo is tappable immediately.
- **G19. Chained action sheets and focus after removal (P2, P4, P7).**
  - Prototype:
    - gestures L276-278 opens a second action sheet ("When will you do it?") from an action, and index L1057 keeps the original return-focus target.
    - ns L393-413 moves focus to the neighbouring row, or the h1, when the focused row is removed.
    - ns L424-425 refocuses a row restored by a keyboard Undo.
  - **Fix:**
    - `ActionSheetAction.next?: { title; actions }` replaces the list in place: the rows re-run the stagger, there is no close and reopen, and the return target is unchanged.
    - `BottomSheet` gains `returnFocusFallback?: () => HTMLElement | null`. `onCloseAutoFocus` calls `preventDefault()` and uses the fallback when the trigger is disconnected or hidden.
    - `notifyUndo(text, onUndo: (ctx: { viaKeyboard: boolean }) => void | Promise<void>)`.
  - Parity: matches when "Change time" swaps the sheet content without closing it, and removing the focused row puts focus on its neighbour.

### 6.5 Gestures

- **G20. Swipe-row collapse geometry is wrong (P7; gestures L183-215).**
  - Prototype:
    - The fly-out continues from the dragged offset.
    - Then `height`, `min-height`, `padding-block` and `border-block-width` go to 0, and `margin-bottom` goes to minus the parent's row gap, so no gap jumps on removal.
    - `pointer-events: none` during the collapse.
    - Restore takes 640ms; at .45 of the way the full box is back, still offset −24px and transparent.
  - P7's `swipeRowExit` animates only `height` and `marginBottom` on the row. Three things break:
    - A row with padding or `min-h-*` cannot reach 0 (border-box).
    - The parent `gap` jumps by 8px on unmount.
    - `x` restarts from 0, because `useSwipe` clears the transform on release.
  - **Fix:**
    - An outer `motion.li` owns the collapse: `overflow-hidden`, height auto → 0, `marginBottom` → −gap (passed as a prop), .32s spring after .28s.
    - The inner row owns the fly-out: `custom={dx}`, exit `x: [dx, -1.08·width]`, opacity → 0, .28s with the accelerate curve.
    - On a committing release, `useSwipe` keeps the transform and passes `dx` to `onLeft(dx)` / `onRight(dx)`.
  - Parity: matches when a dismissed row leaves from under the finger and the rows below close up with no jump.
- **G21. Gesture-hint rules are missing (P7; gestures L18-23, L100-143).**
  - Prototype:
    - Never shown while a sheet, the tour, the level-up overlay or a refresh is visible.
    - Placed above or below the target, inside the visible area and at least 8px above the tab bar.
    - If it fits neither side it is not shown, and the seen flag is written only after it actually shows.
    - `role="status"`, `max-width: calc(100% - 32px)`, removed 400ms after hiding.
    - Any drag cancels a running demo.
    - Panel and card swipes use a nudge, not a peek: `translateX` 0 → −22px (at .4) → 5px (at .75) → 0 over 950ms spring.
  - **Fix:** `GestureHint` gains `placement: 'above' | 'below'` and `demo?: 'peek' | 'nudge'`, plus an internal `isBusy()` = `hasOpenOverlay() || document.querySelector('[data-tour-open],[data-celebration-open],[data-refreshing]')`.
  - Parity: matches when the hint never covers the tab bar or a sheet, and comes back next visit if it could not fit.
- **G22. Gesture ownership is undefined (P7, S4, P9).**
  - Prototype:
    - charts L594-596: chart scrubbing stops propagation and plays `cue('tap')` per point while touch-scrubbing.
    - gestures L439: no swipe starts inside inputs.
    - gestures L293: a row swipe blocks pull-to-refresh.
  - **Fix:** one contract. `useSwipe`, `useLongPress`, `PullToRefresh` and `useTilt` return early when the target is inside `[data-gesture="own"], input, textarea, select, [contenteditable="true"]`. Charts, carousels and sliders set `data-gesture="own"`.
  - Parity: matches when scrubbing a chart at the top of Progress never starts a pull, and dragging inside the search field never switches sub-test.
- **G23. Pull-to-refresh details (S4).**
  - An upward move cancels the pull (index L857).
  - After the spin, the screen holds its `data-loading` skeleton until the data returns, then replays its entry.
  - The prototype also allows a mouse drag (L865-866). The spec is touch-only, logged as D27.

### 6.6 Feedback: sound, haptics, celebration

- **G24. Settings rows are missing (P1; ns L557-562, L612-615, L639-644).**
  - **Fix:** add a "Play a test sound" action row (Play icon, green) right after Sound effects.
    - While sound is off: `aria-disabled`, with "Turn on sound effects to hear it". A tap gives `cue('error')` and a `notify` with the same text.
    - While sound is on: "The chime you hear when a result comes in". A tap plays `cue('chime')` and wobbles the tile (`scale(1.18) rotate(-8deg)`, 520ms bounce).
  - The Reduce motion description reads "Your device already asks for less motion" when the OS query matches, else "Fewer animations and no confetti".
  - Toggles play `cue('select')`.
  - Group headings: "Appearance" (Theme, Reduce motion) and "Sound and touch" (Sound effects, Play a test sound, Haptics).
- **G25. The cue map is incomplete (P1).**
  - Add these rows:

    | Event | Cue | Source |
    |---|---|---|
    | Bell tap | `tap` | index L1201 |
    | Auth `go()` | `tap` | auth-a L1001 |
    | Auth back | `tap` | L1009 |
    | Auth tab switch | `tap` | L1027 |
    | Password peek | `tap` | L1193 |
    | Social tap | `tap` | L1263 |
    | Auth switch flip | `tap` | L1187 |
    | MFA swap | `tap` | L1284 |
    | Carousel dot | `select` | L1070 |
    | Lock countdown reaches 0 | `chime` | L1112 |
    | Theme change | `select` | ns L623 |
    | Tour Next/Back | `tap` | tour L330 |
    | Tour Done | `success` | tour L339 |

  - The engine falls back to `window.webkitAudioContext` (index L1093) for older iOS WebViews.
- **G26. No fly-up reward chip (P8; motivation L308-330).**
  - **Fix:** `lib/feedback/fly-chip.ts`, `flyChip(src: Element, target: Element, text: string): Promise<void>`.
    - A `fixed` pill: `bg-primary text-on-primary rounded-full px-[11px] py-1.5 text-meta font-extrabold tabular-nums shadow-(--shadow-lift) z-(--z-celebration)`, `aria-hidden`.
    - WAAPI over 950ms `cubic-bezier(.45,0,.2,1)`: (x0, y0, scale .5, opacity 0) → (x0, y0−30, 1.12, opacity 1) at .22 → (midX+36, midY−30, 1) at .55 → (x1, y1, .5, opacity .15). The end point is clamped inside the viewport.
    - If the target is off-screen or motion is reduced, skip the flight and call `notify(text)`.
  - Consumer: XP awards, wired in the Motivation phase.
- **G27. No way to retrigger bump or pop from React (P8; motivation L257, ns L59-61).**
  - **Fix:** `lib/feedback/bump.ts`:
    - `bump(el)`: `el.animate([{transform:'none'},{transform:'scale(1.16)',offset:.4},{transform:'none'}], {duration:550, easing:'cubic-bezier(.34,1.56,.64,1)'})`.
    - `pop(el)`: 500ms bounce from `scale(.3)` at opacity 0.
    - Both are no-ops when `isMotionReduced()`.
  - Consumers: level pill, goal pill, notification filter counts.
- **G28. The level-up overlay does not close on navigation (P8; motivation L411-416).**
  - **Fix:** close it on pathname change, and silently when the tour starts.
  - Parity: matches when following a deep link while it is open leaves no overlay behind.

### 6.7 Aurora auth

- **G29. Pane transitions do not overlap (A0; auth-a L949-958).**
  - Prototype: the outgoing pane becomes `position: absolute; inset-inline: 0; top: 0; pointer-events: none` and fades out (170ms ease-in, −26·dir px) while the incoming pane starts at 70ms (480ms spring, +30·dir px).
  - A0 waits 170ms and then `router.push`es, so the stage is empty for the route commit time. That is a quality drop.
  - **Fix:**
    - `go()` clones the current pane node (`cloneNode(true)`, strips every `id`, sets `inert` and `aria-hidden`).
    - It appends the clone absolutely positioned in the stage and runs the 170ms exit on the clone with WAAPI, then removes it.
    - It calls `router.push` immediately. The new pane plays the 480ms/70ms entry on mount.
    - Prefetch every pane href when the shell mounts.
  - Parity: matches when a 60fps recording shows the old pane still fading while the new pane slides in, with no blank frame.
- **G30. The email is not shared across panes (A0; auth-a L799, L966, L992, L1289, L1309).**
  - Prototype:
    - Login prefills the email typed in sign-up or forgot.
    - Forgot prefills a valid email typed on login.
    - "Back to log in" refills it.
  - **Fix:**
    - `AuroraApi` gains `email: string` and `setEmail(v)`, held in the persistent shell's React state: memory only, never in the URL or storage.
    - Email fields call `setEmail` on blur when the value is valid.
    - Login, forgot and register step 1 use it as the default when empty.
  - Parity: matches when an email typed on Log in appears on "Forgot password?" with no email in the URL.
- **G31. Lock-out details (A1, A4; auth-a L1103-1113, L1244, L1317).**
  - At 0: `cue('chime')` and `say("You can try logging in again.")`.
  - Submitting while still locked opens the locked pane.
  - A successful password reset clears `sessionStorage['oet.auth.lockUntil']`.
  - The ring has `role="timer"` and `aria-label="Time until you can try again"`.
  - Optional backend improvement: `OnRejected` (`Program.cs` L322-328) adds `Retry-After` from the lease metadata, and the client uses it instead of a fixed 60s. The fixed-window limiter (L463) means the real wait is at most 60s.
- **G32. Server errors lack the prototype choreography (A1-A5; auth-a L1249-1254, L1170-1175).** Behaviour 1 covers only client-side validation.
  - Wrong password:
    - error under the password field
    - shake the whole form
    - `ecgError()`, `cue('error')`, `shout(msg)`
    - focus and select the password
  - Rejected code (verify, MFA, device, forgot code):
    - clear `tried` and set the group error
    - shake the OTP group
    - `ecgError()`, `cue('error')`, `shout(msg)`
    - empty all six boxes and focus box 1
  - **Fix:** `useAurora().reject({ field, message, clear?: 'otp' })`, used by every branch of the server error mapping table.
- **G33. Social buttons (A1; auth-a L1260-1268).**
  - Prototype:
    - Only one provider can be busy; the others ignore taps.
    - The busy button gets `aria-busy`.
    - `say('Connecting to {Provider}.')` and `cue('tap')`.
  - Sign-in is a full navigation. Pressing browser Back restores the page from bfcache with the spinner still showing.
  - **Fix:** keep the busy state in React and add `addEventListener('pageshow', e => e.persisted && setBusy(null))`.
  - Parity: matches when Back from the provider shows three idle buttons.
- **G34. Keyboard focus and roles (A1, A2; auth-a L285, L399-400, L407, L611, L634).**
  - Tiles and chips hide the real radio, so focus is drawn on the label: `input:focus-visible + label { outline: 2px solid var(--color-primary); outline-offset: 2px }`. Pressed state is `scale(.96)`. The group error border is red 55% in line.
  - `PhoneField` draws focus on `.aa-cc:focus-within` (2px violet, offset 2).
  - The Log in and Create account step 1 panes are `role="tabpanel"` with `aria-labelledby` set to the tab id; each tab has `aria-controls`.
  - Add a tabpanel and labelledby assertion to `aurora-fields.test.tsx`.
- **G35. Smaller Aurora values missing from A0:**
  - **Step colours (L366, L493-494):**
    - Phone: track on-colour 35%, fill on-colour, node text `--aa-sky-mid`, labels on-2, current label on-colour.
    - Desktop: line, violet, on-violet, muted, ink.
    - Connector: `right: calc(50% + 21px); width: calc(100% - 42px)`. Numbers 13/800. Check icon 15px, stroke 3.
    - The list fades in over .5s after .25s in slim.
  - **Meter (L413, L419-423):** bars fill with `scaleX` over .45s spring, colour over .3s. Requirement ticks are 18px circles (1.5px line) that fill with `--aa-ok`, scale to 1.1 and draw the check over .35s (.05s delay).
  - **Pane head (L237, L240-241):** the icon tile has `margin-bottom: 8px`. The h2 focus ring has a 4px offset and radius 6.
  - **Desktop (L483, L325):** at 900px and wider the tagline stays visible in every mode. Social labels reset to `letter-spacing: 0`.
  - **Parallax (L1362-1367):** mouse pointers only; `pointerleave` resets to 0.
  - **Win (L915):** `win()` collapses `.aa-x` before `done`.
  - **Submit:** `AuroraSubmit` sets `aria-busy="true"` while busy.
  - **Intro (L117):** the monitor is hidden (`opacity: 0`, no transition) during the client-side intro.
  - **MFA (L1279-1284, L622):** the swap clears errors and `tried` and focuses the recovery field or box 1. The recovery input uses `autocapitalize="characters"`.
  - **Carousel (L1095):** arrow keys move focus to the new current dot when a dot had focus.

### 6.8 Deviations to add to §1.5

| # | Prototype | Ships | Reason |
|---|---|---|---|
| D21 | Lock-out "paused for 30 seconds", 30s ring (auth-a L613, L1110) | "paused for a minute", 60s ring | `AuthBruteforce` fixed one-minute window (`Program.cs` L463) |
| D22 | Resend cooldown 30s (L965, L1120) | 60s, enforced by the server | Backend |
| D23 | Recovery code "7KQ2-M9XD", 8 characters (L622, L869) | "3F9A2-C71B0-8D4E6-0A5F1", 10 or 20 hex | `AuthenticatorTotp.cs` L51-55 |
| D24 | Verify pane "Change email" link (L664) | Dropped | No pre-verification email-change endpoint |
| D25 | forgotdone body "You can now log in with your new password." | Adds "We signed you out on your other devices." | `AuthService.cs` L567-575 |
| D26 | Avatar initials `#fff` (index L95) | `text-on-primary` | AA contrast in dark (G5) |
| D27 | Pull to refresh also by mouse drag (index L865-866) | Touch only | No desktop pull convention; protects text selection |
| D28 | More: 11 items in prototype order (Recalls … Help, Goals, Take the tour) | 15 items; the prototype's 11 first, in prototype order, then Notifications, History, Plans and the temporary Theme tile. The Theme tile cycles System → Light → Dark as in index L1040 | Keeps every existing destination reachable |

---

## Owner decisions (2026-10-11) — supersede the open questions above

| # | Decision |
|---|---|
| Q1 Theme default | **System (follow the device)** on learner and auth routes, exactly like the prototype. Admin keeps its own forced-light admin theme; expert/tutor routes keep light as default. |
| Q2 Expert look | **Expert/tutor pages adopt the new Button/Card look** (no expert scope class). Admin keeps its own design system. |
| Q3 Grammar + Live classes | **Show both** as tiles in the More sheet (overrides the 2026-05-27 hide; update the tests that asserted they are hidden). Not added to the sidebar main list unless the prototype shows them there. |
| Q4 Notifications | **Add backend endpoints** DELETE /v1/notifications/{id} (dismiss) and POST /v1/notifications/{id}/unread so swipe-left = dismiss (with Undo) and swipe-right = read/unread, exactly like the prototype. |
| Q5 Confetti | **No new dependency.** Implement a small built-in canvas confetti util (reduced-motion aware) with the prototype's colours/presets; avoids the lockfile change. |
| Q6 Support reference | Hide the reference chip until API errors carry a correlation id. |
| Q7 Mobile + exam date | **Keep both required** (backend unchanged); the Aurora sign-up marks them required. |
| Q8 Password policy | Read the active policy from the signup catalog if exposed; otherwise mirror the backend default. Server validation stays authoritative. |
| Q9 Consent | **One combined switch** ("I agree to the Terms of Use and Privacy Policy") that sets both agreeToTerms and agreeToPrivacy. |
| Q10 Quick unlock | Native app only: **offer once after the first password sign-in, plus a Settings switch** to turn it on/off. |

Process rulings:
- pnpm run ship:gate is NOT run locally: the 2026-09-11 "GitHub Actions is the only compute" directive overrides the older ship-it step. GitHub Actions (qa-smoke + Build & Deploy) is the gate.
- Parity reviews use the live prototype artifact (https://claude.ai/artifact/BhMr2LD5Epj2ukX6JJYj97) and the live site, not local execution of prototype/index.html.
- Phase 1 is built in a clean worktree from origin/main (the main checkout was 1,205 commits behind with other sessions' uncommitted work). Line references in this spec came from that older tree: **re-verify every file:line against the current code before editing.**
