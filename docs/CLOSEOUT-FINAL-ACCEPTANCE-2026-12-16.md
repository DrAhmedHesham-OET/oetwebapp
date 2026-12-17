# Remaining platform closeout: final acceptance (16 Dec 2026)

Replies to the owner's decisions of 16 Dec 2026. Live web app: `5999685fa`. Apart from the Reading tests below, nothing was tested (repo rule): "not tested - owner QA" applies to every behaviour. The PDF with the same content went to the owner.

| # | Workstream | Status |
|---|---|---|
| 01 | Reading | HOLD. You chose to release all 83 ready rows together (17 Dec); that waits for corrected question booklet pages, tutor sign-off and your approval; nothing applied |
| 02 | Analytics | PARTIAL. Web app code live (TikTok dedup fix included); website script live; TikTok not tracking; GA4 receipt and dedup not verified |
| 03 | Listening Option B | Live, not tested |
| 04 | Videos: All professions = 12, plus nine independent libraries | Live, not tested |

## 01 Reading (updated 17 Dec 2026; nothing applied to any real paper)

**Status: HOLD.** Three things are open: the question booklet PDFs are not corrected (below), qualified tutor sign-off, and your written approval. The technical blocker found on 16 Dec is fixed and live (`09f07478e`).

| Outcome, all 275 package rows | Rows |
|---|---|
| In this release, rehearsed on copies, not applied (18 change an answer key) | 83 |
| Kept, no change needed | 86 |
| Kept unpublished (archive and sample) | 6 |
| Held for a qualified tutor | 89 |
| Held, source missing | 1 |
| Held, the apply tool cannot carry that answer shape (`2e9f0209`) | 1 |
| Dropped by the owner (paper `451a205c`, 34 of 42 questions) | 9 |

Row by row: `Outcome_by_question_2026-12-16.csv`. Exact release: `release_payload_2026-12-16.json`, SHA-256 `1a72b82558ad6acd0a1789b34ea76b73f1bc2e544fac96bee0119ed51275b857`, readable form `release_diff_2026-12-16.csv`. This file replaces the earlier one (`e48b2e11…`): one row (`fff06dce`) recorded an empty current explanation and the apply would have blocked it; its proposed values are unchanged. All are in `Reports/Reading-Final-Closeout-2026-12-16/`, outside the repository because they hold answer keys.

### Booklet PDFs: page corrections from the package were NOT made

Learners see the question booklet PDF beside the on-screen question. The apply changes only the on-screen text, and the package holds no replacement booklet pages or source books. Each of the 83 rows was checked against the text of the live PDF (no visual page check):

| Booklet check | Rows | Of which change a key |
|---|---|---|
| Safe: no booklet change needed (24), or the booklet already prints the new wording (9) | 33 | |
| Database change is explanation only; the matching booklet page still needs a correction we cannot make | 4 | |
| **Safe to publish now, total** | **37** | **9** |
| Booklet prints the OLD wording: publishing would show two versions side by side | 25 | |
| Cannot be decided from the PDF text; needs a visual check | 21 | |
| **Hold, total** | **46** | **9** |

Row by row: `booklet_check_2026-12-17.csv`. To release the 46, someone must supply corrected booklet pages (or the source books) for the 25, and look at the pages for the 21. The worklist, paper by paper with the printed wording now and corrected, is `booklet_pages_to_fix_2026-12-17.md`: 50 rows on 21 papers (the 46 plus the 4 explanation-only rows).

### Fixed since the 16 Dec report

An independent review found that the real apply would have refused 26 rows on five papers (no stored copy of the current version) after writing 6 rows, while the preview showed all 83 as ready. The preview now trial-applies every paper, rolls it back and names each refusal; an apply that includes a refused paper writes nothing.

### Evidence

| Check | Result |
|---|---|
| Rehearsal on hidden copies of the real papers (16 Dec) | 33 papers, 83 rows: apply wrote and every proposed field read back. Its rollback check did not compare question text or explanations (covered below) |
| Preview of the exact release on the real papers, run 49973509969 (read-only) | 83 of 83 rows planned, none blocked; five papers (26 rows) refused for want of a stored copy; no question changed |
| Isolated copy test, run 49975566259 (throwaway database, live API image, no internet) | 71 of 71 checks passed |
| Full exam across the change (one learner in Part A, one in Parts B and C) | Deadlines and answer counts unchanged, no revised text after the break, all 42 marked on the old version and reviewed with the old question text and options |
| Part B and C practice across the change | Same results |
| Credit | A full exam start took exactly one Reading test; a second submit took no more |
| Marking | The 36 rows that change a marking rule mark as expected before, after and after rollback; 18 key changes: old answer now rejected on 15, still accepted on 3 |
| Other learners | Part A attempts open or expired across the change kept the old version; submitted results unchanged by apply and rollback; nothing re-marked |
| Rollback | Question text, options and explanations byte-identical; export digests equal |
| Blocker fix | A paper with no stored copy is named in the preview; apply refused, nothing written |
| Database dump and restore | Identical rows (throwaway database only) |

"Across the change" is simulated. The real apply refuses while any attempt on a paper is open (checked). To see what happens if one slips past that check, the test set the open attempts to expired in the throwaway database, applied, then reopened them. The correct answer and explanation shown on review were compared only for the Part A practice attempts. Real publication therefore needs a moment with no open attempt on those papers (the preview found none).

**Not tested:** real question wording (the copy test uses invented questions), PDF pages by eye, desktop and mobile screens, mock exam sittings, two people acting at once, restore of a production backup (it copies real learner data, so it needs your OK), and marking by a learner on the live site.

### Needed from the owner, one written approval covering all of these

1. Release scope, **decided 17 Dec: all 83 together**, once the booklet pages exist. This is not the approval to publish. It follows tutor sign-off of the 81 drafts and 8 holds (1 more lacks a source; tutor pack `Tutor_Review_Pack_2026-12-16.csv`, 90 rows). The approved file is rebuilt and previewed after sign-off.
2. Your written word on the 18 answer-key changes.
3. Five papers (26 of the 83 rows; 5 key changes) need a copy of their current version saved on the live site first, labelled as captured on that date and not proven to be what earlier learners saw. Otherwise those rows stay out.
4. Accept: 78 earlier submitted attempts (20 on papers with a key change) already show current wording on review and will show the corrected wording beside the old mark.
5. Accept: after the change, do not run a single-answer re-mark on an earlier attempt, because it re-marks the other questions against the corrected ones.

### Also open

- 70 published questions show a broken "�" character today in their wording or options. All 83 rows would fix 32, the 37 safe rows only 13; the other 38 are in the tutor pack. The stored evidence note of 10 questions has it too.
- Of the 14 earlier handover corrections, 6 are in this release, 1 was dropped with `451a205c`, and 7 are outside this package and still not live.
- Four explanation-only rows may keep an older reasoning panel; check them after release.
- On 15 Dec (23:07 to 23:42 UTC) the hidden rehearsal copies were briefly visible to learners; they are archived. Whether anyone opened one was not checked.

## 02 Analytics

- Meta and TikTok purchase sends use the consent stamped on the order (`consent_marketing`) when the learner has no stored context; a missing or refused flag still sends nothing, and a later withdrawal still wins (`MarketingEventSender.EffectiveMarketingContext`).
- `_fbp`, `_fbc`, `_ttp` are stamped on the order only with marketing consent (`lib/marketing/order-attribution.ts`, `AdsAttribution.Keys`) and used in the Meta and TikTok purchase. The order detail hides click ids and browser ids; the restricted attribution endpoint shows them.
- Dedup: Meta and GA4 already shared one id per order. Fixed: the browser TikTok Purchase had no `event_id`; it now sends the same `purchase_<order>` id as the server copy.
- Website `oet-analytics.js`: carries `utm_id`, `fbclid`, `gclid`, `gbraid`, `wbraid`, `ttclid`, `msclkid`; decorates `go.` and `app.` links. **Live** (`c9c2fe17`, rollback `f2d7f40`); the public file was rechecked at 18:39 UTC.
- TikTok does not track at all, browser or server: the TikTok pixel ID and Events API token are empty in Admin > Marketing analytics (needs the owner's TikTok sign-in). GA4 arrival could not be read: the testing account lacks access to property G-PM9X3G8S3S. Purchase deduplication on a real or sandbox purchase: not verified.
- Fixed since (`2347242d9`, in the successful production deploy `a118df2b6`): the Data health report said purchase sending was "not connected" while it was on. Rechecked on the live admin screen by the closeout-decisions session (17 Dec, 06:22 Cairo): purchase events 73 sent, 39 skipped, 0 failed; delayed delivery 0. Detail: `Reports/Closeout-Evidence-Tracking-QA-2026-12-16.md`.
- Meta Pixel 1870691390955366, last 7 days: Purchase events 13 from the server, 5 from the browser (proves receipt, not dedup). GA4 and TikTok were not readable from this environment.

## 03 Listening Option B

`ListeningSessionService.ComputeWindowMsAsync`: for A1/A2/C1/C2 review states in a one-way-locks mode with no authored sequence, window = section clock (extra time applied) minus the time since `NavigationState.SectionOpenedAt` (stamped on entering the audio state). Clocks are admin tunables `listening.section_clock_seconds_{a1,a2,c1,c2}` (480, 480, 600, 600); `listening.review_from_section_clock` switches it off. Old attempts (no anchor) keep the fixed windows. The strict-mode player already shows the server's remaining time.

## 04 Videos

`All professions` = all 12 libraries (nine independent plus Medicine, Nursing, Pharmacy as membership targets); `All independent libraries` = the nine. Membership rows only add visibility, so existing subscriptions and access are untouched. See `PROFESSION-LEVEL-VIDEO-ACCESS-2026-12-15.md`.
