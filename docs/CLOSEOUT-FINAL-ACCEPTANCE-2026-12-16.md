# Remaining platform closeout: final acceptance (16 Dec 2026)

Replies to the owner's decisions of 16 Dec 2026. Live web app: `5999685fa`. Apart from the Reading rehearsal below, nothing was tested (repo rule): "not tested - owner QA" applies to every behaviour. The PDF with the same content went to the owner.

| # | Workstream | Status |
|---|---|---|
| 01 | Reading | HOLD. Tested on copies (33 of 34 papers); nothing applied to real papers |
| 02 | Analytics | PARTIAL. Web app code live (TikTok dedup fix included); website script live; TikTok not tracking; GA4 receipt and dedup not verified |
| 03 | Listening Option B | Live, not tested |
| 04 | Videos: All professions = 12, plus nine independent libraries | Live, not tested |

## 01 Reading (isolated test run, 16 Dec 2026; nothing applied to any real paper)

Code `5999685fa` (live) lets the guarded apply carry answer options and explanations as well as stem, type, key, variants and points. Workflow `reading-v2-package` ran the package's 92 implementable rows (34 papers) through it.

| Check | Result |
|---|---|
| Preview on the real papers (run 49670109926, repeated as 49868002097) | 92 rows found, paper/part/number agree. 83 rows on 33 papers can be applied; 9 rows are blocked (`no_guarded_revision`). No real question changed |
| Rehearsal on hidden test copies (runs 49670254926, 49672583747, 49674952501) | 33 of 34 papers: copy equals the real paper, preview plans every row, apply writes a new revision with a backup, every proposed field reads back, nothing else moves, rollback restores identical row digests |
| Checks | 372 PASS, 1 FAIL, 15 NOT VERIFIED (of 388) |
| Real papers after the rehearsal | the repeated preview still shows all 92 rows differing from the package, with the same field counts, so none was changed |
| Fields the 92 package rows change | explanation 92, stem 59, variants 25, options 22, answer key 18, type 9 |

- **FAIL (1):** paper `451a205c…` is published and visible with 34 questions (Part C has 8, total 34 of 42). A copy of it cannot pass the publication gate, so its 9 rows (no key changes) were not rehearsed and cannot get a revision the normal way. **Owner decision (16 Dec): drop these 9 rows from this release.** The release is now 83 rows on 33 papers, all of them rehearsed: explanation 83, stem 56, variants 22, options 22, answer key 18, type 0. The paper itself is unchanged and still has 34 questions.
- **NOT VERIFIED (15):** marking by a learner attempt (new key marked right, old key wrong). A fresh test learner meets the device-verification step and the run did not exempt it (owner: "run it without the exemption").
- Not covered by the apply: PDF page text, and one `ordered_components` row (`2e9f0209…`).
- The test-run workflow reports "failed" on two of the three rehearsal runs only because GitHub's artifact storage quota was full; their checks show 0 failures. The evidence is in the run logs.
- Before production: academic sign-off of the 81 tutor drafts and 8 holds (1 more lacks a source), the owner's written word on the 18 key changes, then one owner approval of the exact staged release (current vs proposed list: `Reports/Reading-Final-Closeout-2026-12-16/staged_vs_current_2026-12-16.csv`, kept outside the repository because it holds answer keys; the 9 dropped rows are in `dropped_rows_451a205c.csv` beside it).

## 02 Analytics

- Meta and TikTok purchase sends use the consent stamped on the order (`consent_marketing`) when the learner has no stored context; a missing or refused flag still sends nothing, and a later withdrawal still wins (`MarketingEventSender.EffectiveMarketingContext`).
- `_fbp`, `_fbc`, `_ttp` are stamped on the order only with marketing consent (`lib/marketing/order-attribution.ts`, `AdsAttribution.Keys`) and used in the Meta and TikTok purchase. The order detail hides click ids and browser ids; the restricted attribution endpoint shows them.
- Dedup: Meta and GA4 already shared one id per order. Fixed: the browser TikTok Purchase had no `event_id`; it now sends the same `purchase_<order>` id as the server copy.
- Website `oet-analytics.js`: carries `utm_id`, `fbclid`, `gclid`, `gbraid`, `wbraid`, `ttclid`, `msclkid`; decorates `go.` and `app.` links. **Live** (`c9c2fe17`, rollback `f2d7f40`); the public file was rechecked at 18:39 UTC.
- TikTok does not track at all, browser or server: the TikTok pixel ID and Events API token are empty in Admin > Marketing analytics (needs the owner's TikTok sign-in). GA4 arrival could not be read: the testing account lacks access to property G-PM9X3G8S3S. Purchase deduplication on a real or sandbox purchase: not verified.
- Open defect, not fixed: the Data health report says purchase sending is "not connected" while it is on (hard-coded rows in `MarketingAnalyticsService.cs`). Detail: `Reports/Closeout-Evidence-Tracking-QA-2026-12-16.md`.
- Meta Pixel 1870691390955366, last 7 days: Purchase events 13 from the server, 5 from the browser (proves receipt, not dedup). GA4 and TikTok were not readable from this environment.

## 03 Listening Option B

`ListeningSessionService.ComputeWindowMsAsync`: for A1/A2/C1/C2 review states in a one-way-locks mode with no authored sequence, window = section clock (extra time applied) minus the time since `NavigationState.SectionOpenedAt` (stamped on entering the audio state). Clocks are admin tunables `listening.section_clock_seconds_{a1,a2,c1,c2}` (480, 480, 600, 600); `listening.review_from_section_clock` switches it off. Old attempts (no anchor) keep the fixed windows. The strict-mode player already shows the server's remaining time.

## 04 Videos

`All professions` = all 12 libraries (nine independent plus Medicine, Nursing, Pharmacy as membership targets); `All independent libraries` = the nine. Membership rows only add visibility, so existing subscriptions and access are untouched. See `PROFESSION-LEVEL-VIDEO-ACCESS-2026-12-15.md`.
