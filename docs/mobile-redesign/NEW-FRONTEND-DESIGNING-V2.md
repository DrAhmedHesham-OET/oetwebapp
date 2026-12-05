# New Frontend Designing V2

The complete record of the learner app UI/UX redesign: what has been done, what was decided, and everything still to do.

> **STATUS: PAUSED and FROZEN on 2026-10-11 by the owner. No AI agent may work on this until the owner personally says so in chat (expected in a month or a few months). The freeze is enforced by a FROZEN section at the top of `AGENTS.md` on `main`.**
> Nothing in production has changed. No application code has been modified. The approved design, the audit, the full plan and every decision are saved here and in the linked files.

---

## 1. Where everything is

| What | Where |
|---|---|
| Approved prototype (live, clickable) | https://claude.ai/artifact/BhMr2LD5Epj2ukX6JJYj97 (version 7) |
| Prototype source | `docs/mobile-redesign/prototype/index.html` + `docs/mobile-redesign/prototype/mod/*.js` |
| Binding design contract | `docs/mobile-redesign/README.md` |
| Phase 1 implementation spec (27 increments + 35 review gaps + owner decisions) | `docs/mobile-redesign/PHASE-1-SPEC.md` |
| Audit checklist of the current live app (67 issues, 23 screenshots, status per issue) | https://claude.ai/artifact/Lwc4YDRYJdRCYokvkdToVF |
| Work branch | `feat/mobile-redesign-phase1` on GitHub (based on `origin/main` at `bd31467f2`). The local worktree `oet-redesign-wt` was removed by the ship tool's branch hygiene after the push; recreate a worktree from this branch when resuming. |
| Agent freeze notice | FROZEN section at the top of `AGENTS.md` (also loaded via CLAUDE.md and GEMINI.md), `.github/copilot-instructions.md` and `.github/instructions/frontend.instructions.md`, shipped to `main` in `b45748cf8` |
| Original plan file (Claude) | `C:\Users\Admin\.claude\plans\ethereal-hopping-sunrise.md` |
| Unused sign-in variants B and C (kept for reference, not in the artifact) | `D:\Projects\OET with Dr Hesham\Web App\.tmp-proto\mod\auth-b.js`, `auth-c.js` (local only, git-ignored) |

The prototype source was produced in `.tmp-proto/` (git-ignored) and copied into `docs/mobile-redesign/prototype/` on this branch.

---

## 2. The one rule (owner, 2026-10-11)

**The real app must match the prototype's UI/UX exactly or improve on it. It must never drop in quality.**

- It covers layout, tokens, type, spacing, copy tone, motion and timings, gestures, sound and haptic cues, empty/loading/error states, light and dark themes, 360px phone fit, hidden scrollbars and the Aurora sign-in.
- Screens the prototype does not show (most of the ~276 learner pages) must use the same system at the same quality bar.
- Every phase ends with a parity review: the live screen side by side with the prototype at 360px, 390px and 1280px, light and dark, reduced motion on and off. Every gap is fixed before the phase counts as done.
- Prototype-only shortcuts are not part of the contract: simulated microphone, demo data, demo controls, "Prototype" chips, and the "What changes" notes panel.

---

## 3. What has been done (timeline)

### 3.1 Starting point
- The mobile app (Capacitor, `capacitor.config.ts`, app id `com.oetwithdrhesham.app`) is a webview of `https://app.oetwithdrhesham.co.uk`, so the mobile app is the Next.js learner app at phone width.
- The owner reported many unresponsive elements, many things needing fixes, no micro-interactions and a dated look, and asked for a complete A–Z transformation.

### 3.2 Requirements interview (owner decisions, rounds 1–4)

| Topic | Decision |
|---|---|
| Audit access | The owner signs in with a test learner account; Claude audits in one browser tab |
| Scope | Learner app (~276 pages) + auth; not admin/expert/tutor/sponsor screens |
| Screen sizes | All (phone, tablet, desktop) |
| Look | Modernise the current brand (violet `#7c3aed`/lavender, Manrope + Fraunces) |
| Bottom nav | 5 tabs: Home · Practice · Mocks · Progress · More (More = bottom sheet) |
| Motion | "Maximum wow" everywhere, including exam players; same effects on all devices; OS/app reduce-motion is still honoured |
| Themes | Light and dark polished from day one |
| Native plugins | Allowed; app releases at the end per `docs/app-release-playbook.md` |
| Sign-off | Clickable prototype approved before rollout |
| Audit output | Shareable checklist page, updated as phases ship |
| Audit rules | Full test-account use allowed, never payments |
| Bug fixes | Folded into the phase that touches each screen |
| App promo popup | Replace the blocking "Get the Candidates App" popup with a slim one-time banner, never shown inside the native app |
| Delivery | Phased; each phase via the ship-it workflow |

### 3.3 Phase 0: audit of the live app (done)
- About 155 learner pages probed at 375×812 with a scripted check (overflow, tap targets, tiny text, raw values, errors) plus screenshots, plus key flows: Reading exam start, Listening player, Writing editor, Speaking results, videos.
- 67 issues logged in the checklist artifact. The most important:
  - **Two tabs sign you out.** `lib/auth-client.ts` `refreshSessionDeduped` dedupes per tab only. Refresh-token reuse detection then revokes the session, and pages silently show empty data because 401s are swallowed (`lib/api/client.ts`). Fix: `navigator.locks` + `BroadcastChannel` + a central 401 retry/redirect.
  - **Raw values shown:** "1999998 writing/speaking" and "one_time" (`app/page.tsx` `DashboardSubscriptionStrip`, also catalog and private-speaking) and "NaN" on Reading stats. Raw i18n keys `companion.style.*` and "Failed to connect" on the AI companion.
  - **Notifications show staff template text:** `NotificationCatalog.cs` `BuildBody` falls back to the admin description.
  - **Writing editor unusable on phones:** the timer scrolls away, the case-notes PDF is clipped and traps scrolling, and the letter box sits 1,300px down.
  - **Broken pages:** `/exam-guide` errors on every load, `/speaking/rulebook` is a 404, the score-calculator table is empty, and the Tutor Book reader stays blank.
  - **Stale dates:** the study plan "Today" and Home "This week" show August tasks.
  - **Very long pages:** Subscriptions 40,468px, Speaking selection 29,352px. Notification settings has 268 of 378 controls under 32px.
  - **Navigation:** the bottom nav is cramped (6–7 tabs, 10px labels, the tab count changes between loads); the menu is see-through; the chat button covers content everywhere.
  - **Sign-in:** the Sign Up tab is not keyboard-reachable, switching does a full reload, "required" errors show before typing, and "Back to sign in" appears twice.
- Audit hazards learned:
  - Never open 2+ app tabs or iframes on one session (it revokes the session).
  - About 25 rapid reloads trigger 429 rate limits; use `window.next.router.push` for client navigation.

### 3.4 Prototype (versions 1–7, approved)
- **v1:** shell + Sign in, Home, Practice, Reading exam, Writing exam, Results, More sheet. Brand tokens from DESIGN.md, container-query layout (phone, or sidebar at ≥900px), view transitions, press feedback, pull to refresh, skeletons, confetti, sticky exam headers, segmented controls.
- **v2:** fixed the missing 16px side padding (`.screen > .pad`).
- **v3:** the owner asked for all 16 enhancements. The core was refactored with a `window.OET` extension API, and 9 modules were built by parallel agents, each adversarially reviewed, plus an integration critic:
  - `charts.js`: Progress with a self-drawing trend line, 350 pass line, radar, bars and weekly minutes.
  - `illustrations.js`: 8 animated illustrations, `emptyState`, and a States gallery screen.
  - `depth.js`: card tilt, aurora parallax, Fraunces brand headline moments with a mesh glow.
  - `gestures.js`: swipe between questions, swipe tasks (complete / snooze with Undo), swipe between sub-tests, long-press quick-action sheets.
  - `motivation.js`: daily goal ring, XP + level-up overlay, exam-day countdown with tone phases, Goals & streak screen.
  - `listening.js`: sound check, play-once audio with waveform, fill-in and MCQ, part interstitials, notes sheet, result.
  - `speaking.js`: role card, prep countdown, AI patient captions, simulated mic waveform, feedback on all 9 OET criteria.
  - `notifications-settings.js`: real-message notifications with swipe dismiss/read and Undo, plus a Settings screen with big switches (theme, reduce motion, sound, haptics, goal, reminders).
  - `tour.js`: a 6-step spotlight guided tour, auto-run once.
  - Core additions: sound + haptic cue system, action sheet, swipeable, long-press, and `showResult` for per-subtest results.
- **v4:** three sign-in designs were built as complete flows (A Aurora, B Clinical calm, C Glass) and judged on three lenses. A scored 8.5 for wow, B 8 for UX and 7.5 for buildability. **The owner chose A: Aurora.**
- **v5:** Aurora became the only sign-in. The owner asked for Google/Facebook/LinkedIn buttons (real brand logos) at the bottom of the welcome sheet as well as on Log in. The real app supports exactly these three; no Apple.
- **v6:** fixed First/Last name and OTP-box overflow at 360px; hid all scrollbars app-wide while keeping scroll; `touch-action: manipulation` and no text selection on controls.
- **v7 (final, approved):**
  - Heartbeat line, grafted from B: an aurora monitor sweep under the logo, plus a sheet ECG that becomes a check on success and wobbles on errors (never a flatline).
  - Floating labels with a violet glow focus, grafted from C.
  - Native focus fix: the screen never shifts, only the form scrolls (`.aa-root{overflow:clip}` + scroll guards).

### 3.5 Sign-off
On 2026-10-11 the owner wrote: "I authorize this design of the prototype", with the strict no-deviation rule (§2).

### 3.6 Phase 1 preparation (done)
- `docs/mobile-redesign/PHASE-1-SPEC.md` (~2,400 lines) was written by 4 mapping agents (tokens+motion, shell+nav, primitives+gestures, auth), a synthesiser and a completeness critic.
- It contains 27 increments, 20 documented deviations, 35 "Gaps found by review", 4 policy flags, and the owner decisions appended at the end.
- The main checkout was found **1,205 commits behind `origin/main`**, with ~380 uncommitted files from other sessions. A clean worktree was created from `origin/main` (`bd31467f2`) on branch `feat/mobile-redesign-phase1`.
- The Foundation build workflow (F1–F7) was started and **stopped by the owner's pause before any code was changed.**

---

## 4. Owner decisions for the real build (2026-10-11)

| # | Decision |
|---|---|
| Theme default | **System (follow the device)** on learner and auth routes. Admin keeps its forced-light admin theme; expert/tutor default stays light. |
| Expert look | Expert/tutor pages **adopt the new Button/Card look**. Admin keeps its own design system. |
| Grammar + Live classes | **Show both** in the More sheet (overrides the 2026-05-27 hide; update the tests that assert they are hidden). |
| Notifications | **Add backend endpoints** `DELETE /v1/notifications/{id}` and `POST /v1/notifications/{id}/unread`, so swipes work exactly like the prototype. |
| Quick unlock | Native app only: **offer once after the first password sign-in, plus a Settings switch.** |
| Mobile number + exam date at sign-up | **Keep both required** (backend unchanged). |
| Consent | **One combined switch** ("I agree to the Terms of Use and Privacy Policy") that sets both flags. |
| Confetti | **No new dependency**: a small built-in canvas util with the prototype's colours and presets. |
| Support reference chip | Hidden until API errors carry a correlation id. |
| Password meter | Read the active policy from the signup catalog if exposed; otherwise mirror the backend default. The server stays authoritative. |
| Local `ship:gate` | Not run locally. The 2026-09-11 "GitHub Actions is the only compute" directive wins; CI is the gate. |

---

## 5. Everything still to do

### Phase 1: Foundation, primitives, shell, Aurora auth (spec increments, in order)
- **F1** tokens: prototype colours, tints, radius, type scale, z-index, 900px `desk:` breakpoint in `@theme static`; elevation as CSS vars; dark values in `:root.dark`; DESIGN.md update.
- **F2** motion: `useReducedMotion()` → `useReducedMotionConfig()` (42 calls + 4 test mocks); `isMotionReduced()`; zero delays when reduced.
- **F3** motion tokens: prototype timings (.55s rise, 55ms stagger, .975 press at 220ms); remove dead CSS; update tests.
- **F4** utilities: `.rise`, shimmer, app-bloom, glass-bar/dock, native-scroll (hidden scrollbars), focus-glow, pb-dock, route-transition CSS, touch controls, Fraunces opsz.
- **F5** safe area: replace ~20 raw `env(safe-area-inset-*)` uses with the CSS vars; dynamic viewport height; lint test.
- **F6** session fix: `navigator.locks` + `BroadcastChannel` in `refreshSessionDeduped`; one retry after a 401 in `apiRequest`; tests.
- **F7** native: status bar follows the in-app theme; overlay stack so Android back closes overlays first; theme crossfade.
- **P1** `lib/feedback/cue.ts` (tones + haptics); Sound (off) / Haptics (on) settings.
- **P2** learner toast + undo snackbar; migrate learner sonner callers (sonner stays admin-only).
- **P3** Button (16px radius, 800 weight, glow, press .96) and Card (24px, press/lift); Pill, IconTile; admin keeps its look.
- **P4** BottomSheet (Radix Dialog + motion drag with prototype values) and ActionSheet.
- **P5** Segmented control, Switch, gradient bars and rings with the pass marker from `lib/scoring.ts`, CountUp.
- **P6** 8 animated illustrations, illustrated Empty/Error states, `useOnline` + OfflineBanner.
- **P7** `useLongPress`, `useSwipe`, SwipeRow, GestureHint.
- **P8** confetti presets (built-in util) + level-up overlay.
- **P9** (from review) card tilt `hooks/use-tilt.ts` with the prototype values.
- **S1** shell modes (full/focus) + new nav data + route-coverage test.
- **S2** persistent LearnerChrome: top bar, focus header, 252px sidebar, 5-tab glass bar, More sheet (incl. Grammar + Live classes), AI button, `/notifications` page.
- **S3** directional view transitions + shared-element hero morph (Continue card → exam header).
- **S4** top-bar frost + bloom parallax on scroll, PullToRefresh; delete the old TopNav/NavRail/ProfileMenu branches.
- **S5** text-below-12px fixes in the chrome + ratchet test.
- **S6** (from review) guided-tour parity: retheme driver.js and port the 6 steps.
- **A1** Aurora shell (persistent layout, URL per pane, heartbeat line, floating labels, real social logos, validation after submit, success exit): welcome, login, locked.
- **A2** register steps 1–3 with the real fields (mobile + exam date required, one consent switch), profession tiles, password meter, created pane.
- **A3** verify email moved into `(auth)`.
- **A4** forgot → check → code → new password → done in one sheet (the code is never put in the URL).
- **A5** MFA pane + recovery code, device verify, social callback pane.
- **A6** remove dead auth components; update the static import test.
- **A7** biometric plugin fix + quick-unlock pane (opt-in prompt + Settings switch).
- Plus the 35 review gaps listed at the end of the spec (e.g. G1 close More sheet on navigation, G3 shared-element hero, G7 tour, G10 tilt, G11 BrandHeadline, G12 button busy/done states, G18 Radix aria-hidden vs toasts, G29–G35 Aurora details).

### Phase 2: Core screens
Home (subscription strip with Unlimited/One-time formatting, stale "This week" filter, no blank gap, shorter phone layout, goal ring, XP, countdown, streak), Practice hub, the 4 skill hubs (compact hero, content above the fold), Mocks, Progress (prototype charts), Goals & streak.

### Phase 3: Exam players + results
Reading, Listening, Writing and Speaking players and the mock player, matching the prototype modules: sticky timers, Text/Question and Notes/Letter switches, swipe between questions, the Listening sound check, Speaking role-play flow, and result reveals with celebration. Extra CI: `speaking-a11y.yml`, `speaking-e2e.yml`.

### Phase 4: Everything else + backend fixes
Billing/subscriptions/catalog (signed-in header, length, raw values), settings (touch-sized controls), notifications (learner message bodies in `NotificationCatalog.cs` + the new endpoints), videos, materials, recalls, grammar, vocabulary, community, classes, companion (i18n keys, retry), achievements, broken pages (exam guide, speaking rulebook, score calculator, tutor book), internal copy cleanup, and the remaining audit issues.

### Phase 5: Native polish + releases
Haptics everywhere, status bar per screen, optional plugins (e.g. screen orientation for players), then cut app releases per `docs/app-release-playbook.md` + `docs/play-store-automation.md`: every live Play track, the iOS feed and the Windows updater.

### After every phase
- Ship-it: commit explicit paths → repo public → push `main` → watch Build & Deploy for that SHA → fix-loop (max 3) → repo private → live health checks (`/api/health`, `/health/ready`, `/health/live`, VPS image tags).
- Parity review against the prototype; update the audit checklist rows (open → fixed → verified).

---

## 6. How to resume (when the owner says go)

0. **Only after the owner explicitly lifts the freeze in chat:** remove the FROZEN notices (top of `AGENTS.md`, `.github/copilot-instructions.md`, `.github/instructions/frontend.instructions.md`) in the first commit of the resumed work, so other agents know the redesign is active again.
1. Read this file, `docs/mobile-redesign/README.md`, the "Owner decisions" and "Gaps found by review" sections of `PHASE-1-SPEC.md`, and the prototype artifact.
2. Bring the branch up to date: in the worktree (or a fresh one) rebase `feat/mobile-redesign-phase1` onto the latest `origin/main`. Months will have passed, so **re-verify every file:line in the spec against the current code** and adapt.
3. Re-check the live app quickly: things may have changed, and some audit issues may already be fixed. Update the checklist rows.
4. Restart the Foundation workflow (F1–F7): one builder + one adversarial reviewer per increment, separate commits, then a CI-readiness pass. Then ship it and run the parity review. Continue P → S → A → Phases 2–5.
5. Rules that always apply: no local builds/tests/installs (GitHub Actions only); stage explicit paths; never `git add -A`; never touch the other sessions' uncommitted files in the main checkout; motion from `motion/react`; HTTP via `apiClient`; scoring via `lib/scoring.ts`; no `prefers-color-scheme` in app code.

---

## 7. Known risks and unverified items
- The prototype's animations and screen transitions were verified mostly by code checks and finished-animation measurements. The browser pane was often hidden, which freezes animations, so some motion was not watched live.
- Light/dark was not checked on every prototype screen; phones narrower than 360px were not tested.
- The final "screen never shifts on focus" fix (v7) was published without a live re-test because the browser pane closed. The owner should tap a field on a phone to confirm.
- About 120 dynamic detail routes of the live app were not audited (most `[id]` pages), nor were dark mode, tablet and desktop widths of the live site, or the native shell itself.
- A writing practice session and a listening attempt start screen were opened on the owner's test account during the audit; the writing timer kept running server-side. No credits were spent.

---

## Appendix: other work in the same session (not part of the redesign)
- Production VPS (`185.252.233.186`): investigated high load. CPU caps were made persistent for the RadiologyOS workers (`/opt/radiologyos/platform.yml`: worker 1.0, worker-knowledge 0.5) and the polytronx radiology worker (0.5, healthcheck disabled because it has no HTTP port). Backups sit next to each file.
- Root cause of the remaining load: about 390 duplicate `radbrain.knowledge_extract` task chains re-queued every 30 minutes while the AI quota is exhausted. Purging was offered but **declined** by the owner.
- The 48% PHP process was the adc-portal Laravel `schedule:work` (benign).
