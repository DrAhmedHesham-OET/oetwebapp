# Listening first paper, Reading re-check and Writing checks (17 December 2026)

Follows `19-...` (a different subject) and section 7 of `18-READING-LISTENING-INTAKE-EVIDENCE-2026-12-16.md`.
Ids and counts only: paper text, scripts, keys and rule text stay outside the repository.

## Verdict: HOLD

Nothing below is approved, staged or published. No audio exists.

## Listening factory

- Code: commit `a6c67ce50`, `Deploy production` run `50049791166`.
- Private source pack: 17 files uploaded, 17 hashes matched.
- Writer: Claude Max (`claude-opus-5-5`, xhigh). Solver and reader-without-scripts: `gpt-6.3-astra`.
- Part A was drafted first and read by the agent before Parts B and C were started. No person has reviewed any part.
- Each run switched the factory to `active` and back to `planned`, and restored the solver settings.

| Part | Run | Draft version | Items | No-key solver | Code checks | Guessable without the scripts |
| --- | --- | --- | --- | --- | --- | --- |
| A | `50053977853` | `2f77407937cb4691babba86f4bd66319` | 24 | agreed on all | all pass | 3: questions 12, 18, 20 |
| B | `50066016663` | `4017e4f314204f1dae628e58eba20243` | 6 | agreed on all | all pass | 4: questions 25, 27, 28, 29 (4 of 6 picks matched) |
| C | `50066016663` | `9f29b40de23f424482b0a113b764bf89` | 12 | agreed on all | all pass | 10: questions 31, 34-42 (10 of 12 picks matched) |

Parts B and C are not usable as they stand: a reader with no scripts matched most keys. An editor has to rewrite the
options, and the two runs after that have to show it.

### Shape against the four approved recordings (script words)

| Paper | Part A per consultation | Part B per extract | Part C per talk | Total |
| --- | --- | --- | --- | --- |
| Approved 1 | 809, 845 | 117 to 169 | 829, 780 | 4138 |
| Approved 2 | 761, 789 | 125 to 144 | 701, 733 | 3772 |
| Approved 3 | 833, 779 | 130 to 158 | 869, 767 | 4123 |
| Approved 4 | 983, 927 | 118 to 164 | 826, 721 | 4299 |
| New draft | 930, 910 | 140 to 157 | 902, 890 | 4515 |

Item counts match (24, 6, 12). The new script is longer than any approved paper, mostly in Part C, so the Part C
word range in the blueprint should come down before a second paper.

### Cost of the text paper

USD 14.39 subscription-equivalent estimate (A 5.15, B 3.56, C 5.69). Cash charge recorded: 0.

## Reading re-check

- Part C, fifth revision round: run `50061435367`, version `ab75f76dd4d2480d9c65dbbd45a79397`. All code checks pass and the
  solver agrees on all 16. A reader without the texts matched 11 of 16; 7 are flagged (7, 11, 12, 13, 16, 19, 22).
  Verdict HOLD. It needs a human editor or a fresh draft.
- Hidden 42-question draft rebuilt with that Part C: run `50065809458`, paper `0e8cc216fe894c8b8994a87780bbc520`,
  status Draft, not visible to candidates, not publish-ready (three part PDFs missing, questions not published).

## Writing checks on production

- Pharmacy tasks as a temporary Pharmacy learner: run `50049984982`, PL1-PL5 pass for both tasks; account removed.
- Veterinary task VET-05 as a temporary learner: run `50050991971`. Listed and opens; no Model Answer sentence before
  submission; Model Answer shown after; graded on six criteria, 380/500; 918 seconds against a 900-second target.
  Account removed.

## Layout fix in this commit

In the Listening question PDF, questions 30 and 39 were split from their options by a page break.
`AiccRdPdf.Ask` now keeps each question block on one page (Listening and Reading). The stored drafts are exported again
after the deploy; the result is owner QA.

## Not done

- Audio: no voice spend is approved. No audio, stems, manifest, cue or QC report, alignment or voice cast.
- No check inside the app and no screenshots (owner QA). The computer-based player's timing and navigation were not
  re-verified for this draft.
- No person has read or approved any new paper.

## Owner decisions open

1. Audio spend and voices for the new Listening paper.
2. Player timing: pauses inside the audio file, or the website player's own timing.

Decided 17 December: a human editor rewrites the guessable questions (24 across Reading Part C and Listening Parts A to C).
The editor pack, with keys, is held privately outside this repository.
