# anti-slop audit 001: follow-up report (15 Dec 2026)

Audit: `anti-slop/audit-001-2026-12-15.md` (269 numbered findings + M1-M5). Mode: after, every finding pre-approved
by the owner (popups, 15 Dec 2026). Skill: miqdadbadjuber/anti-slop v4.1.1, vendored in `.claude/skills/` with a
standing rule in `AGENTS.md`.

Nothing was built, linted, type-checked or tested on the workstation (repo rule). Compilation evidence is the
`Build images` run of each release; behaviour was checked by hand on production (below). Anything not checked that way
is **not tested - owner QA**.

## Releases

| Release | What | Build images | Deploy production |
|---|---|---|---|
| `1da6fa480` | Wave 1: kit, learner, public, admin, expert, backend text (about 760 files) | 49458069847 | 49459210893 |
| `3224830a6` | Comment pass (894 files, comment lines only) | 49460577720 | live (slot green) |
| `60966a457` | Wave 2: about 390 dash placeholders become words; message files; stylesheet cache-key fix | 49462677577 | 49463572067 |
| `8a853f0f3` | Wave 3: findings 235, 248, 252 | 49464515734 | 49465333446 |

### Pipeline defect found and fixed on the way
Release `1da6fa480` served the **October** `app/globals.css` base layer: the experimental Turbopack build cache
(`turbopackFileSystemCacheForBuild`) kept the old entry stylesheet while every imported file and every component
came through fresh. So no edit to `app/globals.css` since 19 Oct could have reached production. Fixed in
`b5c7d52dc`: stylesheets are now part of the web build cache key, so a stylesheet change compiles cold once.
Verified on production after `60966a457`: base cursor rule present, background grid gone, dark-mode annotation and
Part A focus rules present.

## Finding status

| Findings | Status |
|---|---|
| M1 em dashes in visible frontend text | Fixed (751). Kept on purpose: strings shown only inside the exam players (Listening/Reading/Writing/Speaking test screens, 29 strings incl. 10 message keys), the owner's exact package copy (R-16 override), the Statement of Results venue name (card spec), 2 inside regular expressions |
| M2 base cursor rule | Fixed, live |
| M3 bare `outline-none` | Fixed; 5 remaining are code-driven focus targets or containers that already show focus |
| M4 / M5 comment decoration | Fixed: 278 frontend + 616 backend files, comment lines only (checked: no code line changed). Long comments that record an owner rule, reason or doc pointer were kept, as decided |
| 1-39 shared kit | Fixed, except: 3 brand navy/teal kept fixed by design; 13 tab ids stay global because hand-written panels on tutor pages depend on them (right-to-left arrows and fade are fixed) |
| 40-61 Listening, Reading, Recalls, Vocabulary | Fixed (readiness and practice-score forecasts removed, one Daily Learning Streak, skill-tree page redirects) |
| 62-85 learner other | Fixed, except: 77 claims kept (owner decision); 78 Sparkles/Zap kept only where they name an AI feature, XP or "express" |
| 86-127 public, auth, checkout | Fixed, except: 99, 100 claims kept (owner decision); 101 Terms/Privacy mismatches ignored (owner decision); 102 guarantee terms (legal text, same decision) |
| 128-148 admin content | Fixed |
| 149-174 admin operations | Fixed (invented free-tier limits removed; rollout saves now race-safe and saved on leaving the page) |
| 175-193 admin AI, Writing, Speaking | Fixed, except 192 partial: about 96 raw palette uses remain (dark text on pale tints with good contrast, diff colours). Readiness: the 0-100 "Overall" score, the probability and the fixed 70 target line are gone from the admin readiness pages |
| 194-227 tutor and sponsor | Fixed (sponsor navigation, invented sponsor metrics removed, Rubric Guide C1-C6 without weights) |
| 228-269 backend user text | Fixed, except: 241 Listening script download titles unchanged (renaming them would make the sync re-render and retitle up to 24 Course Materials files in production) and the sample-mock seed titles; 248 the API still sends a bare dash as a missing grade letter (contract unchanged), every page that could show it now shows nothing or "Not graded"; 249, 250, 256 seeded content and Documentation Center seeds not rewritten (stored content); 264 partial: buttons say "View details", a per-event label needs a new catalog field; 268 owner wording kept |

Beyond the audit: about 390 hyphen/en dash "no value" placeholders now say what is missing, under the same owner
decision as the em dash ones.

## Delivery Gate (full report)

### Block 1: Hard Gate
- R-02 EXCEPTION (repo rule): no em dash left in UI copy outside the exceptions listed under M1 and 241/249/250/256. Live check: 0 em dashes on /admin/free-tier, /admin/readiness, /admin/users, /admin/billing, /admin/writing/canon, /webinars, /privacy, /terms, /go.
- R-03 PASS (sampled): those 7 pages at 360 px wide have no horizontal overflow. Other pages not tested - owner QA.
- R-17 PASS by owner decision: the ads-page and tutor-review figures were kept by the owner (R-37 record in the audit). No new figures added; invented sponsor metrics and free-tier limits removed.
- R-18 PASS: no fictional testimonials found or added.
- R-23 PASS: no asset created.
- R-24 PASS: Stripe portal links repointed to /billing; dead /admin/policies breadcrumb removed; Score Estimator and reading skill-tree routes redirect.
- R-25 PASS: measured on production in light and dark: text-muted 6.36/6.96, text-info 5.12/7.02, text-primary 5.65/6.56, success-strong 5.44/9.29, warning-strong 4.98/10.69, danger-strong 6.42/6.45 against the surface; destructive button 6.47/10.75.
- R-26 PASS (code review): dead or placebo controls removed or wired; seven review passes over the diff found none left.
- R-27 PASS (code review): error states with Retry added where a load could fail silently (flashcards, Tutor Book, onboarding, candidate card, free tier, sponsor, tutor earnings...). Not every page was exercised live.
- R-28 PASS: no FAQ changed.
- R-32 PASS (sampled): Tab shows a visible violet ring on /admin/free-tier; Escape closes the Writing editor drawer and returns focus to its Edit button.
- R-33 PASS: all changes are in source.
- R-34 PASS (measured tokens): dark-mode values added for info and gold text; contrast above in both themes.
- R-35 PARTIAL: every release compiled in Build images and is live with health checks green. Click-through on production covered admin and public pages read-only in the owner's browser session. Learner pages need a learner session in a browser, which the harness accounts cannot provide without a browser lane: not tested - owner QA.
- R-36 PASS by owner decision (claims kept; legal pages out of scope by the owner's choice).
- R-37 PASS: Design Read declared in the audit (learner ENERGY 2 / RHYTHM 2 / MOTION 2; admin and tutor 1/1/1); direction is DESIGN.md.
- R-38 PASS: invented UI removed (forecasts, extra streaks, sponsor metrics, free-tier limits, Rubric Guide weights, unproven popover lines).
- R-39 PASS (sampled): every enabled button and link on /admin/free-tier has `cursor: pointer` (44/44), none unnamed; every Modal and Drawer in the code has a title or label.
- R-40 PASS for what was changed (image dimensions added where found); no performance number is claimed: not measured.

### Block 2: Purpose-Gate
- R-01 PASS: ambient blooms kept (owner override, brand identity).
- R-04 PASS: Lucide kept (owner override); generic sparkle/zap icons removed where they named nothing.
- R-06 PASS: eyebrow / tile-label recipes kept (owner override).
- R-07 PASS: the 88 px background grid behind every page is removed (live).
- R-08, R-09, R-12, R-13, R-14, R-22 PASS: no new decoration added; the audit's capsule and arrow findings were fixed.
- R-10 PASS: bottom bar blur removed; overlays keep their single backdrop.
- R-19 PASS: progress bars no longer animate width; reduced-motion paths kept.

### Block 3: Liveliness
- Dials declared: yes (audit Design Read). Output consistent with them: yes, no new motion or decoration added (redesign freeze).
- Focal point, structural whitespace, one accent (violet), identity motif (blooms, skill hues): yes, unchanged from DESIGN.md.
- Design Read before work: yes.

### Block 4: Craftsmanship and Quality Locks
- C-1..C-5: no decision justified only as an AI default; dead controls removed; no template-only section added; resilience checked as above; claims per owner decision.
- R-05, R-11, R-20, R-29, R-30, R-31 PASS: layout untouched (freeze).
- R-15 PASS: generic CTAs replaced with the action ("See packages and prices", "View details", "Back to Vocabulary").
- R-16 PASS: buzzwords removed except the owner's "Ultimate" and exact package copy.
- R-21 PASS: theme default unchanged.

## For the owner
1. Learner pages were not clicked through live (no learner browser session): not tested - owner QA.
2. Kept on your decision: the ads-page and tutor-review claims; Terms and Privacy mismatches (audit #101, #102).
3. Stored content not rewritten: seeded study plans, learning content and Documentation Center seeds (249, 250, 256), and the Listening script download titles (241). Each needs your say-so because it changes production data.
4. `Fleet (build + rollout)` has failed on every run since 23 Oct 2026 (uppercase image name after the repository transfer, and `CompanionChunker.MaxChunkChars` no longer a constant). Not caused by this work.
