# Physiotherapy as an independent video library (dev-team spec, 9 Dec 2026)

## What changed

Physiotherapy no longer borrows the Medicine library by profession inheritance. It is a library of its own, decided by
scope:

- **`FULL_PHYSIOTHERAPY`** is a first-class visibility scope (`VideoVisibilityScopes.FullPhysiotherapy`). The video
  endpoints accept it (it used to answer 400 `invalid_visibility_scope`), the Access step of the video wizard offers it,
  and the learner library honours it in the app and the API.
- **Plans.** `PackageScopePolicy.ResolveFullProfessionScope` maps a physiotherapy Full Course plan to
  `FULL_PHYSIOTHERAPY` (it used to give `FULL_MEDICINE`). Video, collection and material access is decided from the
  learner's scope set, never from a per-plan exclusion list or a per-learner special case.
- **Isolation.** A Medicine learner (`full-practice-medicine`, `ultimate-medicine`, crash/special families) never
  receives a video whose own scope is `FULL_PHYSIOTHERAPY`, even when it is also tagged for Medicine
  (`VideoEntitlementService.Evaluate`, explicit native-physio guard that also runs on the families that skip the scope
  rule). A physiotherapy learner receives only native physiotherapy items plus the Medicine items an admin copied.

## How an item gets into the library

A video has ONE scope column, so "in both libraries with the same id" needs a many-to-many table:
`LibraryMemberships(LibraryScope, ItemKind, ItemId, Source, AddedByAdminId, AddedAt)`, unique on
`(LibraryScope, ItemKind, ItemId)`. `ItemKind` is `video`, `collection`, `materialFolder` or `materialFile`;
`Source` is `copy` (bulk) or `manual` (single add).

| | Native | Member |
| --- | --- | --- |
| Video | `VisibilityScope = FULL_PHYSIOTHERAPY` | a row in `LibraryMemberships` (another library's video, id unchanged) |
| Materials folder | resolves to profession `physiotherapy` (own scope or inherited) | a row; applies to the folder's whole subtree |
| Materials file | lives in a native folder | a row |

Member materials skip the audience and name/profession gate and keep every other gate (subtest, course family,
per-learner allow-list, subscription). Ancestors of a member folder are navigation-only.

## Admin tool

Admin > Content > Videos > **Independent video libraries** (`/admin/content/videos/libraries`, `ContentWrite`):

- **Copy from another library.** Source scope (default Medicine), optional subtest, per-collection *Only copy this* /
  *Leave out*. **Preview first** (`dryRun` defaults to true); *Apply* needs a fresh preview. Idempotent: running again adds
  only what is missing. An excluded collection always wins: a video listed in an excluded collection is never copied,
  even if another selected collection lists it.
- **Collections / Videos / Materials** tabs: add or remove one item. Removing a collection removes its member videos
  unless another member collection still lists them. Native items cannot be removed here (change the video's scope).
- API: `GET /v1/admin/video-library/libraries[/{scope}[/collections|videos|materials]]`,
  `POST .../{scope}/copy`, `POST|DELETE .../{scope}/items`. Every write is audited
  (`video_library.library_copy|library_add|library_remove`).

No code change is needed to add or remove an item, and there is no per-plan or per-learner list.

## First copy (migration `20270331090000_PhysiotherapyVideoLibrary`)

Runs in the same deploy as the scope switch so a physiotherapy learner never sees an empty Writing library: every
published `Writing / Medicine%` collection **except Batch 1 Sessions** (`vcat_f53ed89f962541e4879c360752cee430`, 10
videos), and the published `FULL_MEDICINE` videos in them that are not also in Batch 1. Expected: 4 collections, 29
videos (Workshops `vcat_90e19489dadf4524bffa7b63acd5fbb1` included). The medicine library and video ids are untouched.

If the production numbers differ (the collection-title pattern could not be checked from the repository), repair with
the admin tool: Copy, source Medicine, subtest Writing, *Leave out* Batch 1 Sessions, preview, apply; or add a single
collection or video by hand.

## The physiotherapy extras

3 videos in `vcat_4063ff51f1b44dcda5335e40f4f353fc` and 8 PDFs in "Physiotherapy Writing - Extra Materials" were Draft
on purpose. They are published by the manual production step `physio-publish-extras` (workflow `report-30nov-qa`,
`scripts/qa/physio-library-check.mjs`), which tags each video `FULL_PHYSIOTHERAPY` / `physiotherapy`, publishes it
through the normal publish gate (a refusal is reported, never forced), then publishes the folder and its files. They can
equally be published by hand from Videos and Materials.

## Acceptance (the brief's test case)

`physio-verify` runs it on disposable learners it always purges:

1. `full-physiotherapy` sees the 29 copied Medicine writing videos (of 39) plus the extras; Batch 1's direct URL is 404;
   no uncopied Medicine video reaches it.
2. `full-practice-medicine` and `ultimate-medicine` see all 39, workshops included, and no physiotherapy-native video.
3. An admin adds one Medicine video to the physiotherapy library and removes it again; the learner view and the direct
   URL follow, Medicine is unaffected.

`physio-inspect` is the read-only look at the same numbers.

## Known consequences (read before releasing)

- **Physiotherapy learners lose the Medicine items that were not copied.** Before, a Medicine video tagged for
  physiotherapy (for example Medicine Speaking) reached them by profession; now only copied items do. Copy more from the
  admin page (subtest filter) if wanted.
- **Batch 1 Sessions is absent for physiotherapy by design**; collections are informational rows, learner shelves are
  derived from the videos a learner may see.
- **Sami keeps its legacy view:** `FULL_PHYSIOTHERAPY` also counts as `FULL_MEDICINE` inside the companion only
  (`CompanionContextResolver.WithSamiScopes`), so its answers do not change. Change that only on the owner's say-so.
- Advisory plan-content counts (`PlanContentAvailabilityService`) are profession-only and were left as they were.
- Not tested by CI (owner QA): the checks above run only when an admin dispatches the phases.
