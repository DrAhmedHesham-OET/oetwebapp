# New Nursing Course - G9 (owner implementation brief, 29 Nov 2026)

## What G9 is

The admin-assigned package `full-nursing-g9` ("New Nursing Course - G9"): hidden from the storefront (never
purchasable), price 0, 180 days, profession Nursing. Created by migration `20270318090000_NursingCourseG9`; admins edit
it in Admin > Billing > Pricing > Packages.

| Section | G9 |
| --- | --- |
| Listening / Reading videos | every shared (G8) video, plus any uploaded as **Nursing G9 only** |
| Writing / Speaking videos | only **Nursing G9** videos (folders start empty); no G8 Writing or Speaking |
| Course materials | every existing Nursing / shared material, plus the **New Nursing Course - G9** folder |
| Basic English Course | the full course |
| Recalls | the nursing recalls and their updates |

Not included (not in the brief): credits, human Writing assessments, private Speaking sessions, Tutor Book. Add them on
the package, or grant add-ons to a candidate, if the owner wants them.

## Assign a candidate

Admin > People > search the e-mail > open the candidate > Access > add a package > **New Nursing Course - G9** > save.
No purchase is needed. The candidate's profession must be **Nursing** (set it on the candidate first): the profession
override only lets the grant through, it does not show a non-Nursing account the G9 videos or materials.
The existing "Check videos" button shows exactly what they see.

## Upload G9 content

- **Video:** Admin > Content > Videos > new video; subtest as usual; folder (category) `Writing / Nursing G9 / Sessions`
  or `Speaking / Nursing G9 / Sessions` (create more with "Nursing G9" in the title); Access step > scope
  **Nursing - G9 batch**. A Listening or Reading video can be "Nursing G9 only" the same way, or left Shared.
  Publishing a video filed in a "Nursing G9" folder with any other scope is refused.
- **Material:** Admin > Content > Materials > **New Nursing Course - G9** (Writing / Speaking sub-folders, or any new
  sub-folder). Publish the file. Only G9 candidates see this folder.

New uploads reach G9 candidates with no second grant.

## Switching new purchases to G9 (later, on the owner's approval only)

Admin > Settings > All backend tunables > Billing > **Nursing course version for new purchases**: `g8` (default) to
`g9`. From then on a newly bought or granted package that opens the Nursing videos (Premium Nursing Bundle, Classic
Nursing, Ultimate, a crash package of a nursing candidate) gets G9 Writing / Speaking and the G9 materials folder.
`Subscriptions.CourseVersion` records it once, at purchase or grant. Existing candidates (null or `g8`) never move, an
upgrade keeps the version already held, and nothing in G8 is deleted. Switching back to `g8` affects later purchases only.

## Code

`NursingCoursePolicy` (rule and stamp), `PackageScopePolicy` (scope), `VideoVisibilityScopes.FullNursingG9`,
`MaterialAccessService` (G9 folder audience). Tunables `billing.nursing_default_course_version` and
`content.video_nursing_g9_folder_marker`.

## Owner QA (not tested)

1. Assign G9 to a nursing test account: shared videos, nursing materials, Basic English, Recalls open; empty G9 Writing
   and Speaking folders show; no G8 Writing / Speaking video shows.
2. Publish one G9 video and one G9 file: the G9 account sees them; a G8 nursing account does not and keeps its videos.
3. The public pricing page and checkout do not list G9.
