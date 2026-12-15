# Remaining platform closeout: final acceptance (16 Dec 2026)

Replies to the owner's decisions of 16 Dec 2026. Nothing here was built or tested locally or in CI (repo rule): "not tested - owner QA" applies to every behaviour below. The PDF with the same content went to the owner.

| # | Workstream | Status |
|---|---|---|
| 01 | Reading | HOLD. Live state captured and all 275 package rows bound; nothing applied |
| 02 | Analytics | PARTIAL. Code live, website script on `oetwebsite` main, server pull and GA4/TikTok checks open |
| 03 | Listening Option B | DONE in code, not tested |
| 04 | Videos: All professions = 12, plus nine independent libraries | DONE in code, not tested |

## 01 Reading (read-only capture, GitHub run 49651703378)

- 275 / 275 package question IDs found in the live export; 275 / 275 paper IDs match (the 52 blank ones are now bound); live stem and key equal the package baseline on all 275, option lists on all that captured them. No drift.
- 0 in-progress attempts, 0 held attempts; automatic re-marking OFF.
- Rows that change a learner's marking: 18 answer-key changes among the 70 verified-content rows (need the owner's written word before production).
- 35 of the 93 implement/bind rows sit on papers with no current revision snapshot (18 verified content, 9 revision-blocked, 8 variant-only).
- Excluded from any write: 86 no-change, 6 archive-only, 81 tutor drafts, 8 holds, 1 missing source.
- Gap: `ReadingCorrectionApplyService` carries stem, type, key, variants and points only. 22 of the 84 rows also change options; all carry explanations and a rebuilt PDF page. Extend it (or use the unpublish, upsert, publish path of `scripts/reading/apply-question-text-repairs.mjs`) before staging.
- Still needed: isolated test run (live API image on an empty database in a side-branch run, per the 14 Dec method; the owner approved it on 16 Dec), academic sign-off of the 81 drafts and 8 holds, then one owner approval of the exact staged release.

## 02 Analytics

- Meta and TikTok purchase sends use the consent stamped on the order (`consent_marketing`) when the learner has no stored context; a missing or refused flag still sends nothing, and a later withdrawal still wins (`MarketingEventSender.EffectiveMarketingContext`).
- `_fbp`, `_fbc`, `_ttp` are stamped on the order only with marketing consent (`lib/marketing/order-attribution.ts`, `AdsAttribution.Keys`) and used in the Meta and TikTok purchase. The order detail hides click ids and browser ids; the restricted attribution endpoint shows them.
- Dedup: Meta and GA4 already shared one id per order. Fixed: the browser TikTok Purchase had no `event_id`; it now sends the same `purchase_<order>` id as the server copy.
- Website `oet-analytics.js`: carries `utm_id`, `fbclid`, `gclid`, `gbraid`, `wbraid`, `ttclid`, `msclkid`; decorates `go.` and `app.` links. Merged to `oetwebsite` main (`c9c2fe17`). It reaches visitors after the server runs `git fetch && git reset --hard origin/main` in `/opt/docker/oetwebsite` (not done from here).
- Meta Pixel 1870691390955366, last 7 days: Purchase events 13 from the server, 5 from the browser (proves receipt, not dedup). GA4 and TikTok were not readable from this environment.

## 03 Listening Option B

`ListeningSessionService.ComputeWindowMsAsync`: for A1/A2/C1/C2 review states in a one-way-locks mode with no authored sequence, window = section clock (extra time applied) minus the time since `NavigationState.SectionOpenedAt` (stamped on entering the audio state). Clocks are admin tunables `listening.section_clock_seconds_{a1,a2,c1,c2}` (480, 480, 600, 600); `listening.review_from_section_clock` switches it off. Old attempts (no anchor) keep the fixed windows. The strict-mode player already shows the server's remaining time.

## 04 Videos

`All professions` = all 12 libraries (nine independent plus Medicine, Nursing, Pharmacy as membership targets); `All independent libraries` = the nine. Membership rows only add visibility, so existing subscriptions and access are untouched. See `PROFESSION-LEVEL-VIDEO-ACCESS-2026-12-15.md`.
