# Listening Recalls: Resume Learning

Owner brief: "Resume Learning: Listening Recalls" (28 Nov 2026). Route: `/recalls/words`.

## Where it lives

- Server: `Services/Recalls/RecallProgressService.cs`, routes `GET /v1/recalls/progress`,
  `POST .../events`, `GET .../{set}/resume?pageSize=`, `POST .../{set}/reset`.
- Tables: `RecallStudyProgress` (one saved place per learner and set), `RecallStudiedTerms` (one row per learner,
  set and word). Migration `20270316090000_RecallResumeLearning`.
- Client: `hooks/use-recall-progress.ts` (queue, offline retry, last confirmed copy per account),
  `components/domain/recalls/recall-progress-card.tsx`.
- Admin switch: Admin > Settings > All backend tunables > Recalls > `recalls.resume_learning_enabled` (default on).
- iOS, Android, Windows and macOS load the web app, so no app release is needed.

## Rules (do not break)

- Word cards (owner refinement 29 Nov): no large "Mark as studied" button. A studied word shows a small "Studied ✓";
  otherwise one small circle control (labelled "Mark as studied") records a word studied by reading.
- Filler definitions are never shown to learners (`RecallDefinitions`, admin list
  `recalls.placeholder_definitions`); the stored text is unchanged. The definition quiz uses real definitions only.
- A word counts as studied on: pronunciation that played to the end (card, today's queue, Review Mistakes), a graded
  spelling attempt (card or mini test), "Mark as studied", or "Stop here". Never on scrolling, opening a panel or a
  failed or interrupted playback. Replays never add a second count.
- The set being browsed takes the save when the word belongs to it. In All, Free Preview and Favourites the word's most
  recently studied set takes it, else its first set in display order.
- Mini spelling test answers (kind `spelling_test`, owner decision 28 Nov 2026) count the word as studied and never move
  the saved place. A card's own Practice Spelling still moves it.
- Set display order is the admin sort order (Recall set tags): 2026, then 2023-2025, then Old (owner decision 28 Nov).
- Updating a word keeps its id, so progress stays (edit, import onto an existing word, spelling audit merge). Deleting a
  word and creating it again gives it a new id: the saved place survives, that word counts as not yet studied.
- Identity is the term id only. Totals, order and "next" are computed live from words the learner can access, in the
  catalogue order (`Term`, `Id`): change `VocabularyService.GetTermsAsync` ordering and resume pages break.
- Next = the word after the saved one; at the end with gaps, the first unstudied word; all studied = Review Again.
- A deleted, archived, moved or locked saved word resolves to the nearest surviving word through the stored sort key.
  Merged words: `RecallCanonicalAuditService` moves studied rows and saved places onto the survivor.
- One device's saves are ordered by its own counter; across devices by the action's age on arrival. An older queued
  write cannot move a newer place, and writes from before a reset are ignored. Reset clears one set only; favourites
  and spelling history stay.
- A bookmark counts its word only while it stands: Undo, or moving it, takes that mark back unless the word was also
  studied. A real study makes the place its own (nothing left to undo).
- `sw.js` never caches `/v1/recalls/progress`.

## Manual acceptance (owner QA, not tested by automation)

1. Study in 2026, switch to 2023-2025, return: both places are unchanged.
2. Close the app, sign in on another device: Resume opens the next word, including on a later page.
3. Scroll without studying, replay a word, reset one set: counts and places stay correct.
4. Go offline, study, reconnect: "Offline" then "Saved", one count each.
5. Stop here, then Undo: the previous place returns.
6. Favourites, free and paid access, light and dark mode, all five platforms.

## Access, vocabulary and definitions (owner instruction 29 Nov 2026)

- **Access is a separate matter.** Recalls work changes no candidate access. A stricter word-list rule and hidden
  locked-word spelling went live for about an hour on 29 Nov and were fully reversed on the owner's instruction.
- Keep every recall word and abbreviation as supplied (`CVS` is typed `CVS`). Correct only genuine spelling errors,
  in British English. Never force one medical meaning on a word that has several; such words stay without a definition.
- Missing and filler definitions were written by migration `20270317090000_RecallWordDefinitions`; it fills only empty
  or filler definitions and leaves `UpdatedAt` alone (that date shows as "last repeated"). A re-imported filler
  definition never replaces a real one.
- Ten approved corrections are live (29 Nov), applied through the admin endpoints; duplicates were merged by the
  spelling audit, which adds counts and moves learner progress and favourites.
- `Ear glue` -> `Glue ear` and `chemical therapy` -> `Chemotherapy` are waiting: their audio must be re-recorded and
  ElevenLabs answered 401. Once its key works, run `recalls-learner-check` with `owner_corrections=yes`
  (`scripts/qa/recalls-owner-corrections.mjs` renames them only if the new audio is recorded).
