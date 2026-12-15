# Remaining Platform Closeout: acceptance report (16 Dec 2026)

Source: `OET_Remaining_Platform_Closeout_for_Faisal_15_Dec_2026.pdf`. Nothing below was built or run locally (repo rule). Commits
`864a849a9`, `c719115d6`, `3664a6c63` are live: production serves `3664a6c63` (green slot), `Build images` and `Deploy production` succeeded,
API ready and live checks returned 200. Behaviour is still "not tested - owner QA" on the live site.

| # | Workstream | Status |
|---|---|---|
| 01 | Reading final execution | PENDING (blocked) |
| 02 | Analytics, landing page to verified sale | PARTIAL: code gaps closed, live confirmation PENDING |
| 03 | Listening timer (PR #344) | PARTIAL: measured timing shipped, per-paper remainder not built |
| 04 | Profession-level video access | PASS on code review, live access matrix PENDING |
| 05 | This report | Done |

## 01 Reading: PENDING
- `OET_Reading_FINAL_Complete_Handoff_15_Dec_2026.zip` is not on this machine (searched Downloads, Desktop, Documents, D:\Projects).
- Publishing needs the owner's explicit approval of the staged release and an isolated throwaway test copy. Nothing was applied.
- Only the Audit 118 proposals exist (`Reports/Reading-Audit118-2026-12-14/`).
- Needed from the owner: the zip, and a yes to the isolated test run.

## 02 Analytics: PARTIAL
Changed (commit `c719115d6`):
- First-touch cookie and the order now keep `fbclid` and `ttclid` (`first_fbclid`, `first_ttclid`), client and server allow-lists.
- Landing-order ledger row and CSV add **click id type** (never the value) and **landing page**; the order dialog shows UTM source/medium, click id type and landing page.
  The table already separates "campaign not recorded" (lost) from "no campaign parameters" (genuine direct visit).
- Stale "Meta click ids are not captured yet" note corrected.

Not changed, needs a decision or a live check:
- Meta/TikTok server sends ignore the order's `consent_marketing` and `_fbp/_fbc/_ttp` are not stamped. Consent-sensitive, so left alone: owner decision.
- CORRECTION (16 Dec 2026): the Website folder IS a git repository (`DrAhmedHesham-OET/oetwebsite`). `assets/js/oet-analytics.js` lacked `ttclid/gbraid/wbraid/msclkid/utm_id` and only decorated `app.` links. Owner approved the edit in his 16 Dec decisions: done and merged to the website `main` (`b8e4518e`, `fc5d0152`, `c9c2fe17`). Going live on the site needs the standard server `git reset --hard origin/main` (not done from here). Final status: `CLOSEOUT-FINAL-ACCEPTANCE-2026-12-16.md`.
- One attributed purchase in GA4, Meta and TikTok, webhook-retry dedup, and the 9 Dec order (`quote-988bb7ce…`, cannot be back-filled) need
  Events Manager / GA4 DebugView access or an authorised sandbox purchase. No ads were started and no spend was made.

## 03 Listening: PARTIAL
Shipped (commit `3664a6c63`): the Listening commits of PR #344 only (its four Reading/Writing sticky-timer commits are already on main).
- Preview windows 0; review windows A1 174 s, A2 221 s, C1 189 s, C2 224 s (8:00/8:00/10:00/10:00 clock minus audio, measured on the official sample: Medicine 11 Dec, Nursing 12 Dec); no all-parts final window; admin policy page exposes the windows (so they stay admin-editable and audited).
- Part B stays forward-only with no post-section check.

Not built, and why:
- The review window is a fixed value per section, correct for the official recordings only. A paper with different audio would need review = section clock minus actual audio time.
  The player (`app/(learner)/listening/player/[id]/page.tsx`) counts the review client-side from fixed constants, so this is a server and player change plus a new admin-editable clock setting. I did not do it blind, without a build or test.
- Owner decision needed: fixed measured windows (as shipped) or per-paper remainder, and what `ListeningPart.TimeLimitSeconds` means in existing data.
- Not verified: preview/audio/review transitions, refresh/resume, single submission, Reading/Writing timer regression. Owner QA.
- The paper route `/listening/paper/[paperId]` has no FSM and was not touched.
- PR #344 itself stays open; its remaining content is now on main, so it can be closed after QA.

## 04 Profession-level video access: PASS (code), live matrix PENDING
Shipped (commit `864a849a9`), design in `docs/PROFESSION-LEVEL-VIDEO-ACCESS-2026-12-15.md`:
- Eight independent libraries (Dentistry, Dietetics, Occupational Therapy, Optometry, Podiatry, Radiography, Speech Pathology, Veterinary Science) on the Physiotherapy model; no schema change.
- Umbrella plans resolve to the learner's own profession library, never a silent Medicine fallback. Medicine, Nursing, Nursing G9, Pharmacy, Physiotherapy and Crash resolve as before.
- Direct links by an entitled, unauthorised, expired or other-profession learner are decided by the same entitlement check, thumbnails included.
- Admin: own library screens, plus a "Several professions" tab for add/remove/replace/copy to one, several or all libraries, audited per library, no duplicate uploads.
- Data migration `20270405090000` shares the published Medicine Listening/Reading/Writing/Speaking videos and collections with the eight libraries.
- Web, mobile and desktop share the same API, so no separate client change.
- "All Professions" means every independent library (Physiotherapy plus the eight). Medicine, Nursing, Pharmacy are not membership libraries.
- Consequence: Medicine videos published after the migration need an admin copy to reach the eight libraries. Dentistry and Radiography learners now see all published Medicine Writing/Speaking videos through that share.
- Not verified: an entitled learner of each of the 12 professions, and the blocked cases on a direct link. Owner QA on live.

## 05 Out of scope here
- AI Routing & Funding handover and the Writing/Speaking Factory checks are separate handovers (another agent has `ai-routing-acceptance` work in the tree). Not assessed.
- Veterinary publication, Free Practice, Tutor Book, Mock Exams, Fawaterak, Credit Packages: not reopened, no regression shown.

## Owner decisions
1. Reading: supply the zip and approve the isolated test run and the release.
2. Listening: fixed measured windows or per-paper remainder.
3. Meta/TikTok: may marketing sends fall back to order-stamped consent?
4. Website JS: edit and deploy `oet-analytics.js`?
5. "All Professions" definition above.

## Sign-off recommendation
Accept 04 once the live access matrix passes. Accept the 02 code changes, but hold 02 sign-off until one verified purchase shows in each platform. Hold 03 for the owner decision above and QA. Hold 01 until the zip and approval arrive.
