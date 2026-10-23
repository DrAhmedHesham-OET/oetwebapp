# Speaking: technical stabilisation and acceptance status (23 Oct 2026)

**Status 1, technically stable, ready for acceptance testing: NOT YET.** The code fixes are live, but two items are still open:
the owner's manual end-to-end acceptance test, and re-logging Codex reviewer accounts 1 and 2.
**Status 2, grading fully validated: NO.** There are 6 marked performances, all Grade B, against provisional (ChatGPT-based) references.

## A. Technical fixes (all live; Build images and Deploy production green)

| Fix | Commit | Deploy |
| --- | --- | --- |
| Credit-hold placeholder `speaking.grade` rows are closed instead of being re-leased every 30 min (142 rows drained to 0) | `57f279bf7` | 39891964340 |
| Internal-AI-host allow-list keeps its production value, so Claude Max and Codex sidecars are callable (another session's fix) | `b52763775` | 39892942884 |
| Reviewer advisory mode, audited reviewer reasons, explicit "independent review unavailable" | `b6a71b9f3` | 39957089392 |
| Review plan `speaking.grade.review` v3: Codex account 3, then Codex account 1; paid Claude API step **off** (owner decision) | admin save, harness run 39957551560 | n/a |

**Reviewer, as deployed**
- `speaking.review_mode` = `advisory` (admin tunable; `apply` restores the old one-band moves). The reviewer runs on every
  grade, but candidates keep the first assessor's (Claude's) scores.
- Every review is recorded in the assessment's `_review` block: status, mode, reviewer template (`speaking.grade.review.v4`),
  provider and model, fallback reason, Claude's scores, the reviewer's scores, and every proposed move with the reviewer's
  rationale and quotes. Never shown to candidates. Calibration diagnostics keep scores only, because their reports become
  workflow artifacts.
- If no Codex account answers, the grade keeps Claude's scores and is recorded as `unavailable` /
  `independent_review_unavailable`. No paid Claude review, never reported as independently reviewed, never blocks the candidate.

**Reviewer health (live probe, 23 Oct)**
- `writing-codex-sub-3`: OK (8.8 s).
- `writing-codex-sub` and `writing-codex-sub-2`: HTTP 401, login expired. **Owner action:** paste a ChatGPT Business Codex
  access token for each on Admin > AI Pipelines > Subscription accounts.
- Account 3's earlier failures (502 to `chatgpt.com/backend-api/ps/mcp`, "workspace routing discovery failed") happen inside the
  Codex CLI when it contacts ChatGPT. They were intermittent and cleared within minutes. Not changed: the CLI setting that would
  skip that call could not be verified without running Codex.
- 7 days to 23 Oct: 61 Speaking reviews, 23 by Codex, 38 by the Claude API. Most fallbacks predate the 20 Oct plan fix; with the
  API step now off, there will be no further paid fallbacks.

**Grading queue health:** `/health/ready` reports `stuck_jobs: ok`. After the placeholder fix, the calibration harness saw active
learner Speaking grade operations fall 142, 56, 5, 2, 1, 0.

**Known issues still open**
- Codex accounts 1 and 2 (owner token paste).
- Since around 21 Oct the paid API grading step does not serve Speaking grades: all 9 Mock 2 grades ran on Claude Max (same model
  `claude-opus-5-5`, effort high). This is most likely the credit guard. Check `creditGuard` on Admin > AI Pipelines.

## B. Grading accuracy

See `MOCK-2-RERUN-2026-10-23.md`.
- Claude primary scores vs the reference: 90% criterion agreement.
- With the reviewer's moves applied: 80%.
- The reviewer raised Fluency 4 to 5 on 8 of 9 grades and Relationship building 2 to 3 on 6 of 9.
- Advisory mode now keeps those moves on record only. On Mock 2's data, candidates would see raw 27-28 (350-360) instead of 28-29 (360-370).

**Audio:**
- Intelligibility comes from the audio judge (`gpt-audio-1.5`): coverage 0.87-0.89, good quality, no patient voice.
- Fluency is scored by Claude from the transcript plus the audio judge's counts and observations; no score-setting layer hears
  the audio directly.
- The two reference sets give Fluency 5 (Mock 1) and 4 (Mock 2) for practically identical measured disfluency.
- Owner directive: no Fluency-rule or audio-stage change before a qualified human assessor rules on those cases. Nothing changed.

**Mapping**
- `speaking-map.v0-heuristic`, `round to 10 (500 x raw / 39)`, no criterion weights.
- One table, identical in C# (`OetScoring.SpeakingRawToReported`) and TypeScript (`SPEAKING_RAW_TO_REPORTED`).
- Cards and Full Mocks both go through `SpeakingReportedScaled`.
- A Full Mock is one combined two-card judgement (`speaking.score.v6-combined`), not an average.
- The mapping version is stored in every grade's `GraderVersion`.
- Candidate screens say "Practice estimate only. This is not an official OET score."
- No mapping change: replacement needs the validated fit.

**New blind cases:** none run yet. They need performances marked by a person (see D).

## C. Production reliability

**Not tested - owner QA.** Repository policy forbids automated QA (no E2E, smoke, unit or app regression runs anywhere), and a live
Speaking session needs a real microphone. The owner's manual checklist:
- session start; Card A/B scenarios; patient voice;
- audio, transcript and speaker separation;
- finishing without a stuck In Progress;
- results with nine criteria and grade, plus the combined Full Mock result;
- retry; credits charged once;
- web, Android and desktop.

Calibration never changed a candidate result: it writes numbers only on calibration rows, charges no credit, and yields to learner grades.

## D. Remaining validation

- **Marked performances:** 6 (2 Full Mocks, 4 cards), all Grade B, references AI-produced.
- **Approved target:** 30 or more, at least 3 per grade A to E, at least 10 at 320-380 straddling 350, qualified human references.
- **Available now:** 3 unpromoted Full Mocks and 38 single cards, all consented, with audio.
- **Next step:** the owner promotes two Full Mocks from different candidates and a qualified assessor marks them blind; the
  harness then grades them (`scope=mock`, `pilot=true`, `audio=true`, `require_codex=true`).
- **Open questions:** Fluency 4 vs 5 at about 1 hesitation per minute; Relationship building 2 vs 3; the map sits 20 points
  under the reference at raw 27-28.
