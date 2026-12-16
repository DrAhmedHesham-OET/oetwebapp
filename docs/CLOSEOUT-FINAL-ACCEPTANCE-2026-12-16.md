# Remaining platform closeout: final acceptance (16 Dec 2026)

Replies to the owner's decisions of 16 Dec 2026. Live web app: `5999685fa`. Apart from the Reading tests below, nothing was tested (repo rule): "not tested - owner QA" applies to every behaviour. The PDF with the same content went to the owner.

| # | Workstream | Status |
|---|---|---|
| 01 | Reading | HOLD. 83 rows ready and tested on copies; needs tutor sign-off and owner approval; nothing applied |
| 02 | Analytics | PARTIAL. Web app code live (TikTok dedup fix included); website script live; TikTok not tracking; GA4 receipt and dedup not verified |
| 03 | Listening Option B | Live, not tested |
| 04 | Videos: All professions = 12, plus nine independent libraries | Live, not tested |

## 01 Reading (updated 17 Dec 2026; nothing applied to any real paper)

**Status: HOLD, waiting for tutor sign-off and the owner's written approval.** The technical blocker found on 16 Dec is fixed and live (`09f07478e`).

| Outcome, all 275 package rows | Rows |
|---|---|
| In this release, rehearsed on copies, not applied (18 change an answer key) | 83 |
| Kept, no change needed | 86 |
| Kept unpublished (archive and sample) | 6 |
| Held for a qualified tutor | 89 |
| Held, source missing | 1 |
| Held, the apply tool cannot carry that answer shape (`2e9f0209`) | 1 |
| Dropped by the owner (paper `451a205c`, 34 of 42 questions) | 9 |

Row by row: `Outcome_by_question_2026-12-16.csv`. Exact release: `release_payload_2026-12-16.json`, SHA-256 `e48b2e11667d467ae8587ab8a54975c0415b794dab9c880a5ea78c8e24b07135`, readable form `release_diff_2026-12-16.csv`. All are in `Reports/Reading-Final-Closeout-2026-12-16/`, outside the repository because they hold answer keys.

### Fixed since the 16 Dec report

An independent review found that the real apply would have refused 26 rows on five papers (no stored copy of the current version) after writing 6 rows, while the preview showed all 83 as ready. The preview now trial-applies every paper, rolls it back and names each refusal; an apply that includes a refused paper writes nothing.

### Evidence

| Check | Result |
|---|---|
| Rehearsal on hidden copies of the real papers (16 Dec) | 33 papers, 83 rows: apply wrote and every proposed field read back. Its rollback check did not compare question text or explanations (covered below) |
| Isolated copy test, run 49882745580 (throwaway database, live API image, no internet) | 50 of 50 checks passed |
| Marking | The 36 rows that change a marking rule mark as expected before, after and after rollback; 18 key changes: old answer now rejected on 15, still accepted on 3 |
| Learners | Part A attempts open across the change kept the old version; submitted results unchanged by apply and rollback; nothing re-marked |
| Rollback | Question text, options and explanations byte-identical; export digests equal |
| Blocker fix | A paper with no stored copy is named in the preview; apply refused, nothing written |
| Database dump and restore | Identical rows (throwaway database only) |

**Not tested:** real question wording and PDFs, desktop and mobile layout, full exam and mock mode (timer, single credit charge), Part B and C attempts across the change, two people acting at once, restore of a production backup, and marking by a learner on the live site.

### Needed from the owner, one written approval covering all of these

1. The exact release above (83 rows), after tutor sign-off of the 81 drafts and 8 holds (1 more lacks a source). Tutor pack: `Tutor_Review_Pack_2026-12-16.csv`, 90 rows.
2. Your written word on the 18 answer-key changes.
3. Five papers (26 rows, 5 key changes) need a copy of their current version saved on the live site first, labelled as captured on that date and not proven to be what earlier learners saw. Otherwise those rows stay out.
4. Accept: 78 earlier submitted attempts (20 on papers with a key change) already show current wording on review and will show the corrected wording beside the old mark.
5. Accept: after the change, do not run a single-answer re-mark on an earlier attempt, because it re-marks the other questions against the corrected ones.

### Also open

- 56 published questions show a broken "�" character today. This release fixes 25; the other 31 are in the tutor pack.
- Of the 14 earlier handover corrections, 6 are in this release, 1 was dropped with `451a205c`, and 7 are outside this package and still not live.
- Four explanation-only rows may keep an older reasoning panel; check them after release.
- On 15 Dec (23:07 to 23:42 UTC) the hidden rehearsal copies were briefly visible to learners; they are archived. Whether anyone opened one was not checked.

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
