# Listening Recalls: counts, duplicates, Compound and Hyphenated Words

Owner brief: "Listening Recalls Implementation Updates" (30 Nov 2026). Route: `/recalls/words` (also `/vocabulary/browse`).
Websites and all apps load the live web app, so no app release is needed.

## What was wrong (live data, 1 Dec 2026, before the change)

- The category chips counted every active word of the exam, whatever recall set was selected: "Symptom (156)" while the
  2026 symptom list held 58. 1,908 active words; no case, space or hyphen duplicates left (9 Nov cleanup).
- The remaining repeats were singular/plural pairs (Headache ×8 and Headaches ×6, both Symptom) and article or bracket
  variants (a chef / Chef).

## Counts

- `GET /v1/vocabulary/terms?includeFacets=true` returns the numbers with the list, from the same query
  (`VocabularyService.BuildFacetsAsync`): each filter group is counted with every other selected filter applied, one
  word once, the learner's recall-set allow-list included. Never add a separate count query for these chips.
- No number is shown while the list is loading or failed. Admin switch `recalls.show_filter_counts` hides them all.
- Inside one recall set the ×N badge shows that set's occurrences; in All / Free preview it shows the total.

## Duplicates (owner decision 1 Dec 2026)

- A repeat is a pair in the same recall set **and** category: singular/plural, a leading article or inner "the"/"or",
  or brackets. The form recalled most often is kept (a tie keeps the singular) with its own audio, so only that
  spelling is accepted afterwards. Rule: `RecallCanonicalSpelling.IsSameWordVariant`.
- Admin > Content > Vocabulary > Recall spelling audit lists the pairs; recommended ones are ticked after the first run.
  Preview and apply run the same transaction, and apply commits only when every check passes. Occurrences per set are
  added (never lost or counted twice: verified per set), learner cards, favourites, Review Mistakes, studied marks and
  saved places move to the kept word, merged rows are archived, never deleted. A study, bookmark or favourite still
  sent with a merged-away id (offline queue, page opened earlier) is recorded on the kept word.
- `recalls.distinct_word_pairs` keeps look-alikes apart (default `sore=sores`: different meanings).
- Pairs in different categories or without a shared set are listed, not ticked.
- Merged forms stay merged: a CSV row naming one is counted on the kept word (it never lowers that word's count when
  the file names only the merged form), and creating or renaming a word into an existing or merged one is refused.

## Compound Words and Hyphenated Words

- Views of the same record (same audio, favourites and progress); adding a word to a list changes nothing else.
- Hyphenated Words = the spelling contains a hyphen. Automatic, no admin action.
- Compound Words = `VocabularyTerm.IsCompoundWord`, one-word spellings only. Migration
  `20270319090000_RecallCompoundWords` ticked 69 words found by reading the whole bank (two everyday English words
  written as one). Left out on purpose, tick if wanted: shepherd, fortnight, fortnightly, overwhelmed, clockwise,
  anticlockwise, breathalyser, and medical combining forms (gastroscopy, poliomyelitis and the like).
- Admin: edit a word (checkbox) or select words on Admin > Content > Vocabulary > Add to / Remove from Compound Words.

## Applied in production (30 Nov 2026 UTC, release `b96f2475b`)

| | Before | After |
| --- | --- | --- |
| Active Recall words (all / 2026 / 2023-2025 / Old) | 1,908 / 729 / 1,189 / 655 | 1,851 / 712 / 1,143 / 650 |
| Occurrences (all / 2026 / 2023-2025 / Old) | 4,196 / 1,110 / 2,301 / 785 | unchanged |
| Compound Words (all / 2026 / 2023-2025 / Old) | | 66 / 27 / 37 / 30 |
| Hyphenated Words (all / 2026 / 2023-2025 / Old) | | 23 / 14 / 12 / 7 |

57 pairs merged (workflow run 46503124861; second run changed nothing). Read-only snapshots before and after: no learner
card, favourite, Review Mistake, studied mark or saved place lost; subscription and permission tables identical; free
preview 49 words before and after. Counts check 336/336 (run 46503308779); Resume Learning check 34/34 (run
46503644749). 37 look-alikes in different categories or with no shared set were left for the owner. Backup taken first:
VPS `/root/oet-backups/recalls-word-lists/recalls-20261130T192521Z.dump`. Screens and physical devices: owner QA.

## Adding new recall occurrences (owner request 1 Dec 2026)

- Admin > Content > Vocabulary > Add recall occurrences (`POST /v1/admin/recalls/increment/preview|apply`,
  `RecallIncrementService`). File columns `word, frequency_count, last_updated_date`. Counts are **added** to the
  chosen set; the CSV import on the same hub **replaces** a set's count, so never send an increment file through it.
- Matching: duplicate key, then merged-away form, then the admin's "count on" choice; a look-alike with no choice is
  refused. A new word needs a category and is created as a draft until its audio is recorded and it is published.
- No double counting: each applied file is recorded with its set and date range; an overlapping range is refused.
  Apply commits only if the set grew by exactly the file's total and no duplicate word exists. The learner badge's
  "last repeated" date becomes the file's date. No learner or access row is written.
- First use: 1 Oct to 30 Nov 2026, 173 rows, 229 occurrences
  (`scripts/qa/data/recall-increment-2026-10-01_2026-11-30.json`, with the categories, definitions and the owner's two
  decisions: `antimalaria` counts on Antimalarial, `vibrates` on vibrate).

### Applied in production (30 Nov 2026 21:00 UTC, release `2fb80f40e`)

| | Before | After |
| --- | --- | --- |
| Active Recall words (all / 2026) | 1,851 / 712 | 1,905 / 807 |
| Occurrences (all / 2026) | 4,196 / 1,110 | 4,425 / 1,339 |
| Compound Words (all / 2026) | 66 / 27 | 69 / 31 |
| Hyphenated Words (all / 2026) | 23 / 14 | 26 / 17 |

119 existing words gained 156 occurrences; 54 new words carry 73; the 2023-2025 and Old sets did not change. Preview run
46511667940, apply run 46511819208 (54/54 new words recorded and published; a second apply was refused with 409), counts
check 336/336 (run 46512418516). Database comparison: 173 words correct, no other word changed, no duplicate, every
last-recalled date equal to the file's; learner cards, Review Mistakes, studied marks and saved places kept, access
tables identical, free preview unchanged. Backup:
VPS `/root/oet-backups/recalls-word-lists/recalls-20261130T205743Z.dump`.

## Checks

- Manual only: workflow `recalls-learner-check`, input `word_lists` = `check` (read-only, every set × category and
  list on a paid and a free test account), `preview` or `apply` (admin audit; apply needs `expected_pairs`),
  `increment-preview` / `increment-apply` / `increment-publish` (the file above).
- Not covered by automation: screens on physical iOS, Android, Windows and macOS devices (owner QA).
