# Free practice: the sixth credit, the return time and the phantom attempt (owner report, 7 Dec 2026)

Owner-approved fix list of 7 Dec 2026, reported from two fresh accounts on 6 Dec 2026. The rules are the owner's own: **6 credits per
week, renewed weekly, from the learner's first use**; Listening 1, Reading 1, Writing letter 2, Speaking card 2 (a two-card Speaking exam
is 4, reserved whole). This note records what was wrong, what changed and what still needs the owner's own QA.

## What the learner saw

1. Five Listening Part A starts worked and the sixth was refused, although the campaign allows six.
2. The "available again" time was 3m54s later than first use + 168 hours: it moved with the attempt that used the allowance up.
3. The refused start still left an `In progress` attempt that could never open.

## Root causes

### 1 + 3: the last credit was spent on an attempt its own page could not open

`FreePracticeService.ReserveCoreAsync` is the only place that spends a unit. On the sixth start it correctly granted the sixth unit and
wrote `CooldownUntil` (`FreePracticeRules.Consume`, the `used >= view.Policy.Allowance` branch). `ListeningLearnerService.StartRelationalAttemptAsync`
then created the attempt (`ListeningAttempts.Add`, ~line 2138) and returned it.

The client then loaded the attempt page, which calls `ListeningLearnerService.GetSessionAsync` and, first thing, `RequirePaperAccessIfAuthoredAsync`
(~line 417) -> `ContentEntitlementService.RequireAccessAsync` -> `AllowAccessAsync`. That method asks the campaign
`GetAvailabilityAsync(userId, subtest, "exam")`, which now answers "cooling down" because the allowance is used up, and the read was
refused with `free_practice_limit`. The learner got the "Keep your momentum going" card over an attempt the campaign had already paid for:
five usable starts out of six, and an `In progress` row that no request could open. Nothing in the start path was ever refused, so no
refusal ever wrote the row; the row was written by a start that succeeded.

The same gate is used by the paper page and by media access (`MediaAssetAccessService`), so even a readable attempt would have lost its
audio.

### 2: the return time was anchored to the last debit

The live campaign's policy (version 3, "6 / week") was saved on 5 Dec 2026 at 12:10 UTC, before the day/week/month periods shipped
(commit `3a913ac`, 5 Dec 2026 16:02 UTC). Its stored period is therefore `hours` with a 168-hour span, which is also why the learner's
message correctly says "this week's". For that period `FreePracticePolicy.ReturnAfterUse` returned `usedUpAt + Span`: the cooldown started
at the debit that used the allowance up, not at the window start. On the reporting account the sixth unit was spent 3m54s after the first,
so the promise moved by 3m54s. `FreePracticePolicy.Label` reads the same 168-hour span as a week, so the wording was right while the time
was not.

## The changes

- `FreePracticeRules.cs` (`FreePracticePolicy.ReturnAfterUse`): the cooldown is now always the end of the window that started at the
  learner's **first use**, for every period. The `hours` branch that anchored on the last debit is gone. One rule, one place: a window
  starts at first use and nothing after it moves that start - not a later debit and not a refused attempt.
- `ContentEntitlementService.cs` (`AllowAccessAsync` + `HasCampaignFundedAttemptOnPaperAsync`): an attempt already in flight on the paper
  keeps the paper open even when the campaign is cooling down, **but only when the campaign's own ledger shows it paid for that attempt**
  (a committed `PROMO` usage row keyed by the attempt's id, or by the Reading key that carries the account and the paper). Whatever paid
  for the attempt was taken when it started, so the last unit can never fund an attempt that cannot be opened, and an open attempt nothing
  paid for is never opened by this exception. This mirrors the existing paid-mock rule. It reads the Reading, Listening and JSON-backed
  attempt tables, so it covers every content-gated skill, and the start gate stays authoritative for anything new.
- `ContentEntitlementService.cs` (mode): the campaign read now prices the paper at its real activity instead of the hardcoded `exam`. A
  caller that knows the activity passes the mode; a Speaking paper with none given is priced as one card (2), its cheaper use, so the read
  gate never demands the exam's 4 for a single card. Every other skill ignores the mode. The gate only reads - the start path decides what
  is charged - so this cannot spend or refund anything.
- `FreePracticeRules.cs` (`CooldownEnd`, used by `Evaluate`): a stored cooldown is read as the earlier of the rule's end for the window
  that started at first use and the stored value. Data written before this fix can therefore never hold a learner past their own window,
  even if it was written by an instance that is still on the old code during the rollout.
- `FreePracticeReturnTimeRepair.cs` (+ one call in `DatabaseBootstrapper`): rewrites the stored `CooldownUntil` of every window whose value
  disagrees with the rule, using the same `FreePracticeRules.WindowEnd` the runtime uses and the learner's own time zone, so a day, week or
  month window is corrected exactly, including across a clock change. Only that column is written - `WindowStartedAt`, `UsedCount` and
  `EighthUsedAt` are untouched, so no consumed credit is reset, refunded or re-counted, and no window opens early. A row already correct
  is left alone, so the pass is idempotent; it runs at startup beside the other backfills and logs how many rows it scanned and corrected.
  It is not a migration because the correction is per-learner calendar math, which SQL cannot reproduce faithfully.
- `FreePracticeService.cs` and `FREE-PRACTICE-PERIODS-COHORTS-EXCLUSIONS-2026-12-05.md`: the two paragraphs that described the old
  last-debit cooldown now describe the one rule. `FreePracticeKeys.ReadingPrefix` was added so the gate can recognise a Reading key
  without rebuilding its 30-second bucket.
- `FreePracticeSelfCheck.cs`: rows **P05** (a 168-hour `hours` policy returns at first use + 168 h, not last debit + 168 h), **P06** (a
  refused attempt leaves the window, its start and its return time exactly as the last grant left them) and **P07** (a window stored by
  the old rule reads and corrects to first use + the window length).

## The weights, checked rather than assumed

- `FreePracticePolicy.Weighted` is Listening 1, Reading 1, Writing 2, Speaking card 2, two-card exam 4; the live policy version 3 stores
  1 / 1 / 2 / 2 / 4 (read from Admin > Marketing > Free practice campaign on 7 Dec 2026). That is what the owner described.
- All four skills take the campaign before any paid balance through the same `TryReserveAsync`, and each passes the mode it is really
  starting (Listening `part_practice` / `exam`, Reading `exam` / part modes, Writing `computer`, Speaking `practice` / `exam`). The read
  gate used to ask about the campaign with the hardcoded mode `exam`, which priced a Speaking card page at the two-card exam cost (4); it
  now uses the activity's own mode (see above).

## Verification and limits

- `dotnet build backend/src/OetLearner.Api/OetLearner.Api.csproj` was attempted on this branch and the compiler was killed for memory on a
  2 GB box (`csc` exit 137). The changed files parse cleanly under a syntax-only Roslyn pass against the .NET reference assemblies. The
  real compile gate is Build images, which the deploy runs before it promotes anything.
- The Free practice self-check (Admin > Marketing > Free practice campaign, admin click only) runs P05/P06/P07 plus the existing rows; it is
  the sanctioned proof for this area under the owner's NO AUTOMATED QA directive, which forbids adding test projects or CI test lanes.
- No double debit is possible on the start path: a reservation is one row per campaign and attempt key under a per-account advisory lock,
  a repeat start resumes it without spending, and the paid balance is only reached when the campaign did not cover the attempt. The new
  gate exception debits nothing at all.
