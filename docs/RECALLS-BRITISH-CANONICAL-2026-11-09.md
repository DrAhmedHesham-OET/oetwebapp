# Recalls: British English + duplicate cleanup (owner brief, 9 Nov 2026)

Brief: `Faisal_Favicon_Recalls_British_Spelling_Fix_09Nov2026.pdf`, part 02. Acceptance: one correct UK answer per Recall,
no conflicting duplicates, accurate summed frequency.

## The rules (one place: `RecallCanonicalSpelling`)

`backend/src/OetLearner.Api/Services/Recalls/RecallCanonicalSpelling.cs`; learner-side twin for typed answers:
`lib/recalls-spelling.ts` (change both together).

| Rule | Behaviour |
| --- | --- |
| Canonical form | `Canonical(term)`: the one UK spelling. American spellings (colour, anaemia, oedema, haemorrhage, paediatric, -ise, -our, -re, -oea, -aem...) are folded word by word. |
| Same word | `DuplicateKey(term)`: letters and digits of the canonical form, lower case, accents removed. A hyphen, space, apostrophe, capital letter or American-vs-British spelling never makes a second word. |
| Owner-approved form | `beta blocker`, `beta blockers`, `Beta-blockers`, `betablockers` are one Recall, written `beta-blockers` (normal hyphen). |
| Standard dictionary forms | Where the imported lists disagreed, one standard form is approved in code: `omega-3`, `self-confidence`, `chickenpox`, `dressmaking`, `16 mg` (`ApprovedForms`; the owner can change any). |
| Grading | `Matches(canonical, typed)`: same string after technical clean-up (any Unicode hyphen or dash glyph = "-", any apostrophe glyph = "'", stray/NBSP spaces collapsed, zero-width characters dropped), case ignored. It never accepts a second English spelling: `color` is wrong for `colour`, `beta blockers` is wrong for `beta-blockers`. |
| Not touched | UK international drug names (sulfasalazine, estradiol, furosemide) and US drug NAMES (acetaminophen, epinephrine, albuterol): a different word, not a spelling. Free text that talks about American usage ("American", "US", "North American") is skipped. |

Where it is used: spelling check (display and grading use the same `Canonical`), Review Mistakes list, Recalls queue and
library titles, Vocabulary term/quiz/flashcard projections, admin create/edit and CSV import (key and stored Term),
both seeders. The Vocabulary quiz typed answers (fill the blank, audio recognition) now use the same exact rule instead of
the old edit-distance tolerance, which accepted American spellings.

## Cleanup tool: Admin > Content > Vocabulary > Recall spelling audit

`POST /v1/admin/recalls/canonical-audit/preview` runs the real cleanup inside a transaction and rolls it back;
`.../apply` commits it (typed `APPLY` confirmation, audit event `Recalls canonical cleanup` with the full change log).
Admin click only, no AI call, never in CI, safe to repeat (a second apply changes nothing). It is the on-demand,
owner-requested carve-out recorded in AGENTS.md.

What apply does to every live Recall word (a word with at least one recall set):

1. American spelling to the UK form in Term, synonyms, collocations, related terms, definition, example and notes. The old
   American form is kept only in the admin-side `AmericanSpelling` note; a synonym that is just the American spelling of
   the word itself is removed. Grading never reads `AmericanSpelling`.
2. Same-word entries (by `DuplicateKey`, same exam type, any profession: the Recalls pages ignore profession) are merged
   into ONE entry. Survivor: active, has a definition, has audio, most learner progress, highest frequency, oldest.
   Per-recall-set occurrence counts are **added together**; set codes are the union; source provenance is combined
   (merged ids are also in the audit log); missing definition/example/IPA/audio is filled from the merged entries;
   free-preview and active flags are kept; a word listed under different professions becomes a general word.
3. Learner progress moves to the survivor: spaced-repetition cards (reviews, correct counts and best mastery are
   combined), favourites, Review Mistakes (attempt counts added). Nothing is deleted except the duplicate learner rows.
4. Merged-away entries are **archived** (never deleted), their set codes and counts cleared, `merged-into:<id>` stamped in
   their provenance, so nothing is counted twice and the change can be traced.
5. Frequency invariants are re-established: `ExamFrequencyCount` = sum of the per-set map, set codes = map keys. A legacy
   row with set codes but no map keeps its stored count (spread over its sets, at least 1 each).
6. Verification pass: no duplicate groups left, no American spelling left in a Term, the real grading rule accepts each
   word's own spelling and any keyboard hyphen glyph and rejects its American form, no learner row left on a merged-away
   entry, frequency invariants hold, approved forms present.

Not merged automatically (listed under "For your decision"): singular/plural pairs other than beta-blockers. Different
medical terms are never merged.

Import and seeding no longer create new duplicates: the CSV import matches by `DuplicateKey` (same profession first,
else any live Recall word), stores the canonical UK Term and keeps the American form as the admin note; the recall-set
tag seeder matches by `DuplicateKey`, writes the canonical form, never re-tags or re-creates an archived (merged-away) word.

## Seed packs corrected in git

`recall-sets/old-recalls.json`, `recalls-2023-2025.json`: American spellings (anaesthesia, anaesthetist, hypoaesthesia,
ischaemia, ischaemic heart disease, rhinorrhoea, thalassaemia, generalised, jeopardise, moisturiser, organiser,
embolisation, self-catheterisation), variant duplicates removed (`16 mg`/`16mg`, chicken pox, flat position,
nosebleeds, suprapubic, tonic-clonic, self-confidence), `beta-blockers` once. `recalls/dietetics-04.json` (aetiology),
`recalls/physiotherapy-04.json` (the American "nebulizer" removed from the synonym list). The four remaining American
hits in the profession packs are US drug names kept on purpose (albuterol note, epinephrine, acetaminophen synonyms).

## Not changed on purpose

- Native launcher icons (Tauri, iOS, Android, Play Store) are not the browser-tab favicon.
- Learner Vocabulary lookup by typed word, Sami gloss lookup and the AI tools still match the stored Term exactly.
- No schema change, no migration.

## Verify (owner QA)

1. Admin > Vocabulary > Recall spelling audit > Run audit: read the duplicates, spelling fixes and "For your decision".
2. Apply cleanup. Re-run the audit: expect 0 duplicate groups, 0 spelling fixes, Verification "All checks pass".
3. As a candidate: Recalls > Practice Spelling on beta-blockers on two accounts and from two lists: typing `beta-blockers`
   (also with a phone's en dash) is correct every time, `beta blockers` and an American spelling are wrong; ×N shows the
   combined frequency.

## Applied in production (10 Nov 2026, release `ccaf5947a`)

Preview, then Apply from the admin page, then a second run. Before/after screenshots:
`docs/recalls-favicon-2026-11-09/recalls-beta-blockers-BEFORE.jpg` (three active entries: `beta-blockers` x2,
`Beta blocker` x8, `Beta blockers` x5) and `recalls-beta-blockers-AFTER.jpg` (one active `beta-blockers` x15; the other
two archived).

| | Before | After |
| --- | --- | --- |
| Live Recall words | 1,923 | 1,912 |
| Duplicate groups | 10 | 0 |
| Spelling fixes pending | 18 | 0 |
| Frequency total (summed per set) | 4,196 | 4,196 |
| Second audit run | | 0 changes, all verification checks pass |

Merged: beta-blockers (x15 = old 3, 2023-2025 5, 2026 7), suprapubic, omega-3, high-impact exercise, self-confidence,
16 mg, self-catheterisation, chickenpox, tonic-clonic, dressmaking. 15 learner cards and 36 Review Mistakes moved to the
kept entries. American spellings fixed in 18 words (for example Anaesthesia, Anaesthetist, Hypoaesthesia, Ischaemia,
Ischaemic heart disease, Thalassaemia, Rhinorrhoea, dysmenorrhoea, Sceptical, Embolisation, Generalised,
Oily moisturiser, Events organiser, Jeopardise) and 83 definition/example/collocation texts. The full change log is in
the audit event "Recalls canonical cleanup".

Not covered by this record: a candidate-account check of the typed answer (beta-blockers with a hyphen, an en dash,
a space, and an American spelling). That is owner QA.

