# Speaking: independent reviewer fixed, repeatability re-measured (20 Oct 2026)

Numbers and ids only. No grading standard, threshold, mapping or prompt was changed in this round; the only production change is which account the Speaking secondary review calls first. Grader `speaking.score.v6`, reviewer `speaking.grade.review.v4`, mapping `speaking-map.v0-heuristic`. The tables behind this summary are in `repeatability-independent-reviewer-tables.md` (generated from the run JSON, nothing typed by hand).

## 1. The independent reviewer

| Question | Answer |
| --- | --- |
| Reviewer that was meant to run | Codex, GPT-6.1 Sol (`writing-codex-sub`, model `gpt-6.1-sol`) |
| Reviewer that actually ran | Claude Opus 5.5 on the paid Anthropic API, as the fallback. In the 7 days to 20 Oct, **45 of 45** Speaking reviews fell back (0 Codex), about $11 of fallback spend |
| Why Codex was unavailable | **The Codex login on the sidecar had expired.** A live test call returned HTTP 401 ("Codex login expired or invalid"). The same 401 opened the account's circuit repeatedly. Accounts 1 and 2 were dead; **account 3 (`writing-codex-sub-3`) was alive** (test call ok in about 5 s) but was not in the Speaking review plan |
| What was done | The owner chose account 3. A Codex hop in a scoring stage needs a passing route benchmark, so the audited admin benchmark was run for `writing-codex-sub-3` / `gpt-6.1-sol` / `speaking.grade.review`: run `1b5cffc71a0145488bb6866531361f5c`, passed (schema 100%, citations 100%, governance violations 0, flips 0). The saved review plan went from version 1 to **version 2**: `writing-codex-sub-3` > `writing-codex-sub` > `anthropic`. The API fallback hop is unchanged and last |
| Is it working now | **Yes.** Before every run the harness made a real call through account 3 (`require-codex`, 5.1 s). In all 11 reviews that followed (5 Full Mock, 6 card grades) the reviewer was **`writing-codex-sub-3/gpt-6.1-sol`, no fallback** |
| Is a fallback visible | Yes. Each grade's diagnostics store the reviewer provider, model and fallback reason, the run report states "reviewed N of N grades by the independent reviewer", and a dead login is now labelled `codex_auth_expired` instead of the generic `codex_unavailable` |

Caveat on the benchmark: it measures schema validity and citation behaviour of the account through the production dispatch path on the platform's route corpus. It does not measure Speaking review quality, and its Speaking-specific metrics are vacuously 100 and 0 on that corpus. It is the owner's gate for adding a Codex account; it is not evidence about scoring accuracy.

Still open (owner action): accounts 1 and 2 need `docker exec -it -u 10002 oet-writing-codex codex login --device-auth` (and `oet-writing-codex-2`) followed by `codex login status`. Account 1 is the second hop, so until then a failure of account 3 would go account 1 (401) then Claude. Account 3 is also the only Codex route for Speaking reviews now.

## 2. Repeatability with the independent reviewer (same recordings, audio on)

| Performance | Expert | Raw per repeat | /500 per repeat | Spread |
| --- | --- | --- | --- | --- |
| Full Mock, **5 successful repeats** | 30, 390 B | 31, 30, 32, 30, 31 (mean 30.8, SD 0.7) | 400, 390, 410, 390, 400 | 20 |
| Card B, 3 repeats | 31, 400 B | 29, 29, 30 | 370, 370, 390 | 20 |
| Card A, 3 repeats | 27, 370 B | 29, 31, 30 | 370, 400, 390 | 30 |

Earlier v6 runs without the independent reviewer: Full Mock 410, 390, 370 (spread 40, raw SD about 1.2); Card A 390, 330, 360. Every grade in this round is Grade B, with the same pass/fail result on every repeat (grade-stable and pass-stable 100% in both runs).

Approved repeatability thresholds (unchanged) on these small samples:

| Threshold | Needs | Full Mock x5 | Cards x3 each |
| --- | --- | --- | --- |
| Criterion repeat | 80% | 89% (met) | 89% (met) |
| /500 within 20 between repeats | 90% | 80% (not met; 8 of 10 pairs). **Correction 21 Oct 2026:** the harness counts exactly 20 as within 20 (`d <= 20`, `SpeakingGraderCalibrationMetrics.Repeatability`, unchanged since the first harness commit), so a pair exactly 20 apart can never be a miss. The earlier note that the 2 misses were "exactly 20 apart" was wrong. The metric scores each grade through the leave-one-out fitted map, not the production map shown above; the 2 misses are the two pairs 2 raw points apart (30 vs 32), which that map puts 30 apart (the only whole-ten steps that give both 80% and a mean difference of 16). The 80% does not change | 83% (not met; 5 of 6 pairs, one miss) |
| Pass stable | 95% | 100% (met) | 100% (met) |

A pilot cannot pass by design; these are the advisory positions.

## 3. Where the remaining variation comes from (Full Mock, 5 repeats)

- **Fluency 4-vs-5 no longer swings:** 5 on all five repeats. Claude's own Fluency was 5 each time, because the Full Mock grader now receives the summed audio fluency counts (v6) and the realism principles.
- **Clinical 2-vs-3:** Claude's own calls flipped on Relationship building (3,3,2,3,3), Information giving (3,2,3,3,3) and, only in the final marks, Providing structure (2,2,3,2,2). The independent reviewer pulled two of those three flips back to the majority (Relationship building, Information giving) and introduced one (Providing structure raised once). So the reviewer is reducing some noise and adding a little of its own; it did not change 3 of the 5 grades.
- **Appropriateness 4-vs-5 is the largest remaining flip:** Claude 5,4,5,4,5 against an expert 4. The reviewer never touched it. It is the single biggest contributor to the 390-410 spread, and it is also where the grader sits one band above the expert on the better repeats.
- **Claude's sampling is the cause of the primary variation** (Claude Opus 5.5 rejects a custom temperature and runs adaptive thinking, so every grade samples at the API default). Moving the same model to a different endpoint does not change that.
- **Audio:** Intelligibility was 5 on all repeats, and the audio judge's fluency counts differ slightly between repeats on the same recording in this harness (a learner's Full Mock stores each card's audio verdict once, so that noise does not repeat for a learner).

On the cards, the independent reviewer lifts Card A beyond the expert (Providing structure 3 on all three repeats against your 2, Fluency 4 to 5): raw mean 30.0 against 27, /500 still within 30 of 370 and always B. Card B stays 10 to 30 below your 400 (Patient perspective and Information gathering 2 against 3 on every repeat).

## 4. Not done, and why

- **Median of several primary grades** (a standard way to reduce sampling noise without forcing a score) was not built. It would roughly triple the primary Claude cost per grade and would turn the borderline Appropriateness flip into the model's modal answer, not your 4. The data above shows the spread is already 20 on the Full Mock with the independent reviewer, so it is held back as an option for the owner to order.
- **No further prompt change.** The fresh 370 sample was not used to tune anything.
- Not tested beyond these pilot runs (owner QA). Three recordings, all Grade B, cannot show behaviour on a weak performance; the approved 30-performance validation run is still required.

## 5. Plan versions and how to undo

`speaking.grade.review` plan: version 1 (`writing-codex-sub` > `anthropic`) was replaced by version 2 on 20 Oct 2026 (audited, reason recorded). Roll back from the pipeline page history (`POST /v1/admin/ai/pipelines/speaking.grade.review/rollback`) if wanted.

Runs in Admin > Review > Calibration > Runs: Full Mock x5 `spgr_13da4835ed604522ace3451a8cfe3ebc`; cards `spgr_5668f6ace2b944a19be0fc0c7ef8c8ef`; audio-off variance test `spgr_8155c0cdd3c841f4a9f13d0034ece136` (3 successful grades).
