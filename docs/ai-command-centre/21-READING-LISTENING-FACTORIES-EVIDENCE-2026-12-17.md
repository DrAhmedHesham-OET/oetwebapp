# Reading and Listening factories: evidence report (17 and 18 December 2026)

Owner brief: "Reading and Listening Factories, Writing closeout and deadline 18 December 2026". Follows `20-...`.
Ids and counts only: paper text, scripts, keys and rule text stay outside the repository.

## Verdict: HOLD

No Reading or Listening paper is approved, staged or published. No Listening audio exists. No person has reviewed either
draft. The 18 December review date is not met for that reason: there is no audio, and both papers wait for people.

## Releases

| Commit | What | Deploy production |
| --- | --- | --- |
| `a6c67ce50` | Listening factory text stage | run `50049791166` |
| `89eb8b9a3` | Listening audio step, loading three versions into one hidden draft paper, publish gate for factory papers, answer-pattern checks, Part C word range | run `50118619726` |
| `4033b3ed0` | Planted-error rows in the Command Centre self-check; two audio billing gaps closed | run `50120316091` |
| `ae9c83583` | A loaded Listening paper now also gets its audio script, answer key and, when one exists, its recording with timings; wrong-option labels; the faults below | run `50141019921` |

| `6e1fe792e` | Readiness is checked after the question files are attached, so a load no longer reports them missing | run `50145500931` |
| `7184b0583` | Listening audio approval samples; re-check jobs named by their own part; a loaded paper is titled as a full paper | run `50148512587` |

Compiled by `Build images`; live health checks answered after each release. Not tested in the app - owner QA.

Faults found and fixed in the last release:

- Explanations of wrong options were dropped on loading when the writer returned them as objects.
- The Reading Part B and Part C files were headed "Part A": their re-check jobs carried no part letter.
- A freshly loaded Listening paper would have reported its own audio script as unreadable.
- The script's page headers and "Consultation 1:" headings would have shown as speech in the learner's transcript.
- In the PDFs a table row could be cut in two without its heading row, and a heading could end a page.

## Brief, section by section

| Sections | Item | Status | Evidence or what is missing |
| --- | --- | --- | --- |
| 3 and 4 | Source intake | FAIL | `18-...`: Reading master and Listening v2.9.2 match, the 3,673 hashable v2.9.3 files match, the assembled v2.9.3 archive hash fails and the archive has not been uploaded. The Listening factory's 17-file source pack was built from 21 files of that rebuild (17 rulebook files, four approved papers, of which only topic lists went in); each of the 21 matches its own inventory hash |
| 5 and 9 | Supervised Part A trial | NOT RUN | No person has reviewed either draft |
| 5 to 8 | Reading factory, 42 questions, candidate and tutor exports | HOLD | Hidden draft paper `f47fe8094bd44b1f9c32c56c33c1911f`, loaded through the factory, so publishing needs the sign-offs. Earlier copies are archived; the first, `0e8cc216fe894c8b8994a87780bbc520`, was made outside the factory and had no lock. Cost is recorded per model call, not per question. Candidate JSON files of the current versions (Reading: run `50151778194`; Listening: run `50133715303`) are filed privately with the PDFs |
| 7 | Desktop, mobile and print check of the papers | NOT RUN | Needs a person |
| 9 | Listening factory, 42 questions | HOLD | Hidden draft paper `fb7da03d634d49f58c75ad71115498cd`; see "Drafts" below |
| 10 | Listening audio on the server's ElevenLabs connection | NOT RUN | No voice spend is approved. The sheet can now ask for approval samples only (WF-04); voices and spoken instructions are prepared privately. Loading a paper after a full audio run attaches the programme and its timings |
| 11 | Audio QA and human listening review | NOT RUN | Needs the audio; the comparison with the four approved recordings has not started |
| 12 | Rules mapped to what checks them; planted errors | HOLD | See "Rules" below |
| 13 | Cost, security and release controls | HOLD | Spend ledger per call, drafts hidden, publish gate, cost below. The Command Centre daily and monthly spend limits and the default per-job cap are 0, which means off; the figure recorded for December is in the private answer file. Two security items are open (completion report ACC-001, DEC-014) |
| 14 | Final evidence report | HOLD | This file, with `18-...` and `20-...`. Screenshots of the blocked papers and the result screen are in the owner's private answer file |
| 16 | Joint acceptance tests (17 December) | HOLD | Planted faults, the reader without texts and the answer-pattern checks ran, and the release gates block both papers. Nobody has sat either paper to check the marking; no human audio review |
| 17 | Daily progress updates | FAIL | No dated update each day; progress was reported in chat |
| 17 | Delivery for review by 18 December 2026 | FAIL | No audio; both papers wait for people |

## Cost

Subscription-equivalent estimates. No cash was charged except one Gemini call of about USD 0.02.

| | Calls | USD | Per question |
| --- | --- | --- | --- |
| Reading, all runs | 45 | 21.56 | about 0.51 |
| Listening text | 17 | 14.39 | about 0.34 |

The Listening script is about 26,000 characters, about USD 8 of voice. DEC-011 asks for a ceiling of USD 30.

## Drafts

Saved versions, all `code_validated`:

| Part | Reading | Listening |
| --- | --- | --- |
| A | `5454b111e2904dfc8eb93f4c55261e92` | `a437f7d9922947b48110d6b6546df208` |
| B | `4967b2e0ad1944358ebdee3d44ee008a` | `bd008ccba86a45c289f49d97726e84eb` |
| C | `ab75f76dd4d2480d9c65dbbd45a79397` | `34c3d63dbc51457495a9c38c6414347d` |

The Reading versions are the factory's own, verdict HOLD, each with its rule matrix. The Listening versions are the written
drafts (`2f77407937cb4691babba86f4bd66319`, `4017e4f314204f1dae628e58eba20243`, `9f29b40de23f424482b0a113b764bf89`, verdict
HOLD, full matrix) with the printed instruction lines added as a new version: code checks ran again on them, and they carry
no matrix of their own, so their result screen and tutor export show none.

Both papers were loaded again in run `50149679974` (temporary side-branch run, encrypted evidence); both are Draft and not
visible to candidates. Candidate files carry no answer, rationale or evidence.

Before the Listening paper could be published it needs: the audio with its timings, answer timestamps, a review mark on
each question, wrong-option labels, an originality statement and the sign-offs. Skill tags and difficulty ratings are
warnings only. Audio made after a load is not added to that paper: archive it and load again.

The platform's publish check on the loaded papers lists:

- Reading: `question_not_published` on all 42 questions (check run `50143596942`, on the copy before the last reload).
- Listening, errors: source provenance, question validation status, extract timing, transcript evidence, distractor
  categories. Warnings: extract difficulty, question difficulty, skill tags.

The Reading and Listening factories are PLANNED (switched off) outside the supervised runs, which activated them and put
them back. Screenshots of both blocked papers, the Reading result on HOLD and its sign-offs (three per part, nine per
paper) are kept with the private answer file.

## Rules

The planning and writing steps receive the factory's rulebook file and the precedence note. The Listening file holds 115
of the 170 rules: the audio and engineering chapters are left out. The no-key solver and the reader without texts see only
the paper, so they do not check the rules.

| | Reading | Listening |
| --- | --- | --- |
| Rules in the rulebook used | 183 | 170 |
| Not in force | 32 | 0 |
| Workflow or release rules, not paper checks | 27 | 79 |
| Checked by code | 4 | 0 |
| Checked by code and a second model that never sees the key | 2 | 1 |
| Partly checked by code, rest by a person | 12 | 9 |
| By a person; the rulebook asks for code that is not built | 32 | 43 |
| By a person | 74 | 38 |

The rule-by-rule sheet is held privately with the rulebooks. 93 rows judged by a reviewer or a model today could be
partly checked by code (49 of them ones the rulebook says code should check); a person would still judge the rest of
each. Building them puts rule logic into a repository that is public during deploys, so it waits for the owner
(completion report DEC-030).

No rule failed on the drafts. Only 4 Reading rules and 1 Listening rule pass outright on every draft they apply to; the
others are HOLD (waiting for a person) or NOT RUN. These results were saved when each draft was written.

## Planted errors

`AiccRdSelfCheck` (Admin > AI Command Centre, self-check) feeds invented papers through the real factory validator: two
sound papers that must not be blocked, eight planted faults that must block approval and three answer patterns that must
be listed. Three more rows cover the loader and the printed heading.

Run on the live system (`50149679974`): 182 of 182 self-check rows passed, including the factory rows.

## Draft files looked at

The 88 pages of the draft files as first exported were read one by one: no candidate file shows an answer and the
numbering is complete. Two wrong headings and untidy page breaks were found and fixed. The files exported after the last reload (run `50149679974`) were checked again: 22 candidate pages looked at for layout and searched for answer-key wording (none found), 70 tutor pages looked at for layout.

## Waiting for the owner

The questions, with suggestions and reply boxes, are in the private answer file of 18 December (completion report plus
factory addendum, F-01 to F-14): rulebook acceptance (F-01), the voice samples and their spend (DEC-011, F-03, F-11),
an editor for 24 guessable questions (INF-06), reviewers and sign-offs (INF-01, F-07, F-08), a clinician (INF-02), the
four approved exams' open gates (F-04), a pilot (F-05), the master file (F-06), the Wi-Fi test (F-09), the Google cap and
voice credit (F-10), spending limits (F-12), publishing reviewer-approved fixes (F-13), re-marks and off-plan cases
(F-02, F-14). Audio also needs a separate written message from the owner: a ticked box in the file authorises nothing
(WF-06).
