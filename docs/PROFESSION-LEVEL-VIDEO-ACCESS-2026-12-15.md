# Profession-level video access (closeout section 04, 15 Dec 2026)

## What changed

All twelve OET professions now have the access model Physiotherapy got on 9 Dec 2026
(`docs/PHYSIOTHERAPY-VIDEO-LIBRARY-2026-12-09.md`). No new package, no price change.

| Professions | Library |
| --- | --- |
| Medicine, Nursing (G8, G9), Pharmacy | unchanged: their own course scopes |
| Physiotherapy | unchanged: `FULL_PHYSIOTHERAPY` |
| Dentistry, Dietetics, Occupational Therapy, Optometry, Podiatry, Radiography, Speech Pathology, Veterinary Science | one independent library each: `FULL_DENTISTRY`, `FULL_DIETETICS`, `FULL_OCCUPATIONAL_THERAPY`, `FULL_OPTOMETRY`, `FULL_PODIATRY`, `FULL_RADIOGRAPHY`, `FULL_SPEECH_PATHOLOGY`, `FULL_VETERINARY` |

- **One commercial package.** The Modified Allied Health plan (`other-allied-health`) is still one plan. `PackageScopePolicy`
  resolves it to the library of the learner's own profession (`AlliedUmbrellaPolicy` ids), so a Dentistry and a Veterinary
  learner on the same plan never share a scope. Crash and special packages of these learners resolve the same way.
  An umbrella plan held by someone who is none of the eight (an admin grant) keeps the Medicine library it always had.
- **Explicit sharing, not a Medicine fallback.** The Medicine items an allied learner sees are rows in `LibraryMemberships`
  (same video id, nothing uploaded twice). Migration `20270405090000_AlliedHealthVideoLibraries` writes the first share in the
  same deploy as the scope switch: every published Medicine Listening, Reading, Writing and Speaking video, and the published
  collections that hold one and name Medicine, for each of the eight libraries. Listening and Reading videos that are `SHARED`
  stay visible to everyone as before.
- **Specialist content later.** A Writing/Speaking video uploaded with an allied scope (Access step) is native to that
  library; it must be tagged for that profession and is readable only by learners holding that scope. A native library video is
  refused for everyone else, including on package families that skip the scope column and for its thumbnail
  (`VideoEntitlementService.Evaluate`, `MediaAssetAccessService`).
- **Isolation unchanged.** Medicine, Nursing, Nursing G9, Pharmacy, Physiotherapy and Crash rules were not edited. Playback,
  renew, attachments, captions and thumbnails still go through the same entitlement check, so a different-profession, expired
  or frozen learner gets 404 or loses the session on a direct link.
- **Sami** keeps its legacy view: any library scope also counts as `FULL_MEDICINE` inside the companion only
  (`CompanionContextResolver.WithSamiScopes`).

## Admin

Admin > Content > Videos > **Independent video libraries** lists all nine independent libraries (the selector appears
automatically). The new **Several professions** tab shares, removes or replaces one collection or video in the libraries
you tick, or in every library with *All professions* (Physiotherapy plus the eight), and previews/applies a copy of published
videos from another library to several at once. API: `POST /v1/admin/video-library/libraries/multi/copy|items|items/remove|items/replace`.
Each library is changed and audited on its own (`video_library.library_copy|library_add|library_remove`), and every step is
idempotent, so a failed run is repeated safely. "All professions" means every independent library; the Medicine, Nursing and
Pharmacy libraries are not membership libraries.

Video tags accept all twelve professions (`CourseContentMatrix.VideoTargetProfessions`). The learner-side course filter
(`Professions`, six ids) is deliberately unchanged, so no existing learner's access moves.

## Known consequences

- A Medicine video published after the migration is not in the allied libraries until an admin copies it (Copy tab, or Several
  professions). This is the same rule as Physiotherapy.
- Dentistry and Radiography learners now see every published Medicine Writing/Speaking video, not only the ones whose tags
  happened to include their profession (the 13 Dec tag sync skipped videos already tagged `medicine`).
- Not tested by CI (owner QA). Live acceptance matrix: one harness learner per profession, one entitled / expired /
  different-profession direct-link check each.

## Update 16 Dec 2026: "All professions" is all twelve

Owner decision: **All professions** covers all 12 OET professions, and there is a separate **All independent libraries** option for the nine independent libraries (Physiotherapy plus the eight Modified Allied Health professions).

- Medicine, Nursing and Pharmacy can now receive shared items as `LibraryMemberships` rows (`VideoVisibilityScopes.MembershipScopes`). They are still not independent libraries: their own videos stay plan-scoped, a Medicine crash package never reads `FULL_MEDICINE`, and `IsLibraryScope` (the native lock) is unchanged.
- A learner who holds a membership scope (their package scopes) sees the member items exactly like native ones; subscription, subtest and per-user gates still apply. Nothing existing is removed, so subscriptions and access are preserved.
- The several-library operations (`/multi/...`) accept `allProfessions` (12 libraries) or `allIndependentLibraries` (9). A library that already holds a video natively (a Medicine video in the Medicine library) answers "unchanged" instead of failing the batch, and a copy skips the library it copies from.
- Admin: Admin > Content > Videos > Independent video libraries > Several professions has both checkboxes.
