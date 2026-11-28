# Course video access: crash and special packages (owner brief 28 Nov 2026)

## Rule

| Package family | Medicine learner | Any other registered profession |
| --- | --- | --- |
| Writing crash (`writing-crash`, `-2`, `-3`, `-5`, `-7`, `-10`) | Writing, dedicated crash whitelist | Full Course **Writing** videos of that profession |
| Speaking crash (`speaking-crash`) | Medicine Speaking | Full Course **Speaking** videos of that profession |
| Mega / Double Special | Writing + Speaking whitelists | Full Course **Writing + Speaking** of that profession |
| Full crash (`crash-*`) | All four skills, Writing whitelist | Shared Listening/Reading + own Full Course Writing/Speaking |

- "Own Full Course videos" = what `PackageScopePolicy` gives a Full Course: Nursing `FULL_NURSING`, Pharmacy
  `FULL_PHARMACY`, every other profession `FULL_MEDICINE`, always behind the video's profession targets
  (Physiotherapy, Dentistry and Radiography share the Medicine-tagged Full Course videos; the `CRASH`
  recordings are Medicine only).
- The mapping follows the **learner's** registered profession (these plans are profession `all`). No profession
  set = no Writing/Speaking video; set it on the candidate.
- Nothing is stored per candidate: access is computed on every request, so existing and new enrolments follow the
  rule with no repair job. Credits and access dates are untouched.
- The admin "manual restriction" video selector only limits. It never adds a video the package or profession
  does not include.

## Root cause

Every crash/special plan was resolved as a Medicine package whatever the learner's profession:
`MedicinePackageVideoPolicy` required a Medicine target (`package_profession_mismatch`) and `PackageScopePolicy`
granted only `CRASH` (or `FULL_MEDICINE` for the specials). A Pharmacy Writing Crash learner therefore matched
zero videos, and hand-ticking the Pharmacy videos changed nothing because the selector can only narrow.

## Checking a candidate

Admin > People > the candidate > access panel > **Check videos**
(`GET /v1/admin/users/{userId}/access/videos`) returns exactly what their Videos page lists, from the same service.

## Not changed

Playback stays in the official desktop and mobile apps only (anti-piracy, commit `072fcb69b`); the website lists
the videos but does not play them.
