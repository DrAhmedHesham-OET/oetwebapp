# A2 - Candidate Settings, Notifications, Time Zone and Exam Format (2 Nov 2026 handover, sections 01, 03, 04, 05, 06)

Status: implemented in the working tree, **not compiled and not tested - owner QA** (no local compute; CI compiles on push). Nothing here has been run.
Workstream owner: Settings engineer. The self-service freeze page `/settings/subscriptions` belongs to the Freeze engineer; Settings only links to it.

## 1. What was implemented (file paths)

### Backend (`backend/src/OetLearner.Api`)
| Area | Files |
| --- | --- |
| Five notification groups, mapping of all 93 learner events | `Services/NotificationGroups.cs` (new), `Services/NotificationCatalog.cs` (`Group` on every entry, group defaults), `Services/NotificationService.Groups.cs` (new: derive group state, fan-out) |
| Group API | `Contracts/NotificationContracts.cs` (`Groups` in the preferences payload, `GroupPreferences` in the PATCH), `Services/NotificationService.Preferences.cs` |
| Delivery rules (Essential, quiet hours) | `Services/NotificationService.Delivery.cs` |
| E-mail lanes | `Services/EmailLane.cs` (credit warnings moved to transactional) |
| Mock reminder dedupe | `Services/Mocks/MockBookingReminderPlanner.cs`, `Services/Mocks/MockBookingReminderWorker.cs` (docs only), `Services/TunableConfig/Tunables.Notifications.cs` |
| Time zone (single source of truth) | `Services/LearnerTimeZone.cs` (new), `Endpoints/LearnerTimeZoneEndpoints.cs` (new, mapped from `NotificationEndpoints.cs`), `Services/Performance/LearnerStreakService.cs` |
| Exam format allow-list, settings editable while frozen | `Services/LearnerService.Profile.cs` |

No database migration and no model-snapshot change: group state is derived from the existing per-event overrides, and the time-zone mode is a key inside the existing `LearnerSettings.NotificationsJson`.

### Frontend
| Area | Files |
| --- | --- |
| Settings home / navigation | `app/(learner)/settings/page.tsx` |
| Study section + exam format selector, Privacy to Active Sessions link | `app/(learner)/settings/[section]/page.tsx`, `components/settings/exam-format-selector.tsx` |
| Notifications | `components/settings/notifications-settings-view.tsx` (rewritten), `components/layout/notification-preferences-panel.tsx` (expert panel: shared zone picker, honest push state) |
| Time Zone & Quiet Hours | `app/(learner)/settings/time-zone/page.tsx`, `components/settings/time-zone-settings-view.tsx`, `components/settings/time-zone-picker.tsx`, `components/settings/save-status.tsx` |
| Device zone on every app open | `components/settings/learner-time-zone-sync.tsx`, mounted in `components/providers/authenticated-workspace-providers.tsx` |
| Hooks and API helpers | `hooks/use-learner-time-zone.ts` (`format`, `formatLocale`), `hooks/use-exam-format.ts`, `lib/api/time-zone.ts`, `lib/notifications-api.ts`, `lib/types/notifications.ts`, `lib/domain/local-time.ts` (added `formatUtcOffset`, `describeTimeZone`, `formatLocaleInTimeZone`) |
| Exam format entry points | `components/domain/billing/allowance-summary.tsx`, `components/domain/catalog/bundle-selection.ts`, `app/(learner)/goals/page.tsx` |
| Local-time display | see section 7 |
| Copy and layout | `app/(learner)/goals/page.tsx`, `app/(learner)/ielts-guide/page.tsx`, `app/(learner)/grammar/page.tsx`, `components/layout/bottom-nav.tsx` |

## 2. Settings navigation map (Settings in the learner menu)

| Group | Row | Opens |
| --- | --- | --- |
| Account | My Profile | `/settings/profile` |
| Account | Privacy & Active Sessions | `/settings/privacy` (has a "Manage signed-in devices" card to `/settings/sessions`) |
| Subscriptions | My Subscriptions & Packages | `/settings/subscriptions` (Freeze engineer) |
| Subscriptions | Freeze / Resume My Subscriptions | `/settings/subscriptions#freeze` |
| Study | Exam Date & Study Preferences | `/settings/study` |
| Study | Computer / Paper selection | `/settings/study#exam-format` |
| Study | Goals | `/settings/goals` (kept from the old menu) |
| Preferences | Notifications | `/settings/notifications` |
| Preferences | Time Zone & Quiet Hours | `/settings/time-zone` |
| Accessibility | Accessibility (text size, contrast, reduced motion, keyboard hints) | `/settings/accessibility` |
| Accessibility | Audio Preferences | `/settings/audio` |
| Accessibility | Performance options (low-bandwidth switch, saves in place) | toggle on the page |
| Danger Zone | Delete Account (password re-entry, 30-day grace period, unchanged) | `/settings/danger-zone` |

Settings stay fully editable while a subscription is frozen: the view-only banners and disabled states were removed, `PatchGoalsAsync` and `PatchSettingsSectionAsync` no longer call the freeze write gate, and the notification, time-zone and exam-format endpoints never had it. `SubmitGoalsAsync` and the other write gates in `LearnerService` (writing, speaking, checkout and so on) were deliberately left to the Freeze engineer.
The Study section no longer shows a "Study reminder cadence" field (it duplicated Notifications and could contradict the "Study motivation & streaks" group); the stored value is untouched.
Every save shows a "Saving... / Saved / failed" line that screen readers announce (`components/settings/save-status.tsx`), including the low-bandwidth switch on the Settings home page.

## 3. Notification groups

### Group behaviour and defaults
| Group (candidate text) | Default | What the candidate can do |
| --- | --- | --- |
| Essential account & security | Always delivered in the notification centre and by e-mail | Nothing: locked. PATCH of this group returns `locked_notification_group` |
| Assessment results & feedback | In-app, e-mail, push on | Switch In-app / Email / Push per group |
| Classes & exam reminders | On | Same. Policy-protected events inside it (booking confirmations and the 1-hour reminder) stay locked |
| Study motivation & streaks | On (the defaults these reminders always had; owner decision 3 Nov 2026) | Switch each channel off |
| Offers & promotions | OFF (explicit opt-in) | Opt in per channel |

* The UI shows only these five groups, each with plain-English text and an example (for instance "Your writing feedback is ready", "Class starts tomorrow", "Your subscription has resumed"). No raw event names or truncated labels remain.
* Event-level routing is unchanged. A group switch is a **fan-out** to the per-event overrides (`NotificationService.ApplyGroupPreferences`); policy-protected events and the Essential group are skipped. The group state is **derived on every read**: a channel is on when at least one event in the group delivers on it; "Customised" appears when the candidate stored an individual choice that disagrees with the group.
* The three Sami events (`LearnerCompanionReminder`, `LearnerCompanionWeeklyProgress`, `LearnerCompanionPositiveMoment`) are in group 4 as specified, but keep their own built-in default (in-app only) because the candidate asked for or consented to them in Sami. A group switch still changes them; they are ignored when the group's on/off state is worked out.
* API: `GET /v1/notifications/preferences` returns `groups[]` for candidate accounts. `PATCH /v1/notifications/preferences` accepts `groupPreferences: { results: { emailEnabled: true } }` (keys `essential|results|classes|motivation|offers`, channels `inAppEnabled|emailEnabled|pushEnabled`). Typed helper: `updateNotificationGroupPreferences` in `lib/notifications-api.ts`.
* "Reset to recommended settings" clears every stored per-event override (protected events untouched) and re-enables the three master switches.
* Admin catalogue (`GET /v1/admin/notifications/catalog`) now returns `group` per event.

### Delivery rules added
* **Essential events** (group 1) ignore the candidate's own in-app and e-mail switches and per-event e-mail mode; admin policy and the system feature flags still apply; push stays the candidate's choice. (Policy-protected events were already immune; `IsPolicyProtected` itself is unchanged.)
* **Quiet hours** defer only non-urgent push. Never deferred: policy-protected events, critical severity, every Essential event and every event in Classes & exam reminders (`NotificationGroups.IsQuietHoursUrgent`). The window is overnight-aware and read in the learner's time zone.
* **E-mail lanes**: `LearnerCreditsLow`, `LearnerCreditsExpiring` and the billing codes `credits_low` / `credits_expiring` were tagged marketing, so a marketing unsubscribe stopped them. They are now transactional (Product lane) and Essential. The marketing lane keeps only the promotional and study-nudge events (`TrialConversionNudge`, `AbandonedCheckout`, `WinBack`, `CourseLaunch`, `InactiveNudge`, `ExamUrgencyReminder`).

### Event key to group mapping (all 93 learner events; none unmapped)
Columns: built-in default in-app/e-mail/push, "protected" = cannot be disabled by a preference or admin override (`ProtectedEventKeys`, critical severity or the security category), "quiet hours may defer" = push can wait for quiet hours to end.

| Group | Event key | Label | Catalogue category | Default in-app/email/push | Protected | Quiet hours may defer |
| --- | --- | --- | --- | --- | --- | --- |
| 1 Essential account & security | `LearnerInvoiceFailed` | Invoice Failed | billing | on/on/on | yes | no |
| 1 Essential account & security | `LearnerSubscriptionChanged` | Subscription Changed | billing | on/on/on | no | no |
| 1 Essential account & security | `LearnerAccountStatusChanged` | Account Status Changed | account | on/on/on | no | no |
| 1 Essential account & security | `LearnerFreezeRequested` | Freeze Requested | freeze | on/on/on | no | no |
| 1 Essential account & security | `LearnerFreezeApproved` | Freeze Approved | freeze | on/on/on | no | no |
| 1 Essential account & security | `LearnerFreezeRejected` | Freeze Rejected | freeze | on/on/on | no | no |
| 1 Essential account & security | `LearnerFreezeStarted` | Freeze Started | freeze | on/on/on | yes | no |
| 1 Essential account & security | `LearnerFreezeEnded` | Freeze Ended | freeze | on/on/on | yes | no |
| 1 Essential account & security | `LearnerAccountCreated` | Account Created | account | on/on/off | no | no |
| 1 Essential account & security | `LearnerEmailVerificationRequested` | Email Verification | account | on/on/off | yes | no |
| 1 Essential account & security | `LearnerPasswordResetRequested` | Password Reset Requested | security | on/on/off | yes | no |
| 1 Essential account & security | `LearnerInvoiceGenerated` | Invoice Generated | billing | on/on/off | yes | no |
| 1 Essential account & security | `LearnerTrialStarted` | Trial Started | billing | on/on/on | no | no |
| 1 Essential account & security | `LearnerTrialEnding` | Trial Ending | billing | on/on/on | no | no |
| 1 Essential account & security | `LearnerTrialExpired` | Trial Expired | billing | on/on/on | no | no |
| 1 Essential account & security | `LearnerPaymentSucceeded` | Payment Succeeded | billing | on/on/off | yes | no |
| 1 Essential account & security | `LearnerPaymentFailed` | Payment Failed | billing | on/on/on | yes | no |
| 1 Essential account & security | `LearnerRenewalComing` | Renewal Coming | billing | on/on/off | no | no |
| 1 Essential account & security | `LearnerSubscriptionCancelled` | Subscription Cancelled | billing | on/on/off | no | no |
| 1 Essential account & security | `LearnerCouponApplied` | Coupon Applied | billing | on/on/off | no | no |
| 1 Essential account & security | `LearnerCreditsLow` | Credits Low | billing | on/on/on | no | no |
| 1 Essential account & security | `LearnerCreditsExpiring` | Credits Expiring | billing | on/on/on | no | no |
| 1 Essential account & security | `LearnerRefundProcessed` | Refund Processed | billing | on/on/off | yes | no |
| 1 Essential account & security | `LearnerAccessGranted` | Access Activated | billing | on/off/on | yes | no |
| 1 Essential account & security | `LearnerAccessGrantedEmail` | Access Activated Email | billing | off/on/off | yes | no |
| 2 Assessment results & feedback | `LearnerEvaluationCompleted` | Evaluation Completed | results | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerEvaluationFailed` | Evaluation Failed | results | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerMockReportReady` | Mock Report Ready | results | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerReviewRequested` | Review Requested | reviews | on/on/off | no | yes |
| 2 Assessment results & feedback | `LearnerReviewCompleted` | Review Completed | reviews | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerReviewReworkRequested` | Review Rework Requested | reviews | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerReadinessUpdated` | Readiness Updated | readiness | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerPrivateSpeakingRecordingReceived` | Session Recording Received | private_speaking | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerMockSubmitted` | Mock Submitted | mocks | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerMockAutoScoreReady` | Mock Auto Score Ready | results | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerMockTeacherFeedbackReady` | Mock Teacher Feedback Ready | results | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerSpeakingRecordingReady` | Speaking Recording Ready | speaking | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerSpeakingFeedbackReady` | Speaking Feedback Ready | speaking | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerWritingSubmitted` | Writing Submitted | writing | on/on/off | no | yes |
| 2 Assessment results & feedback | `LearnerWritingTeacherAssigned` | Writing Teacher Assigned | writing | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerWritingFeedbackReady` | Writing Feedback Ready | writing | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerWritingRewriteRequested` | Writing Rewrite Requested | writing | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerWritingRewriteOverdue` | Writing Rewrite Overdue | writing | on/on/on | no | yes |
| 2 Assessment results & feedback | `LearnerPlacementResultReady` | Placement Result Ready | results | on/on/on | no | yes |
| 3 Classes & exam reminders | `LearnerPrivateSpeakingBooked` | Session Booked | private_speaking | on/on/on | yes | no |
| 3 Classes & exam reminders | `LearnerPrivateSpeakingReminder` | Session Reminder | private_speaking | on/on/on | yes | no |
| 3 Classes & exam reminders | `LearnerPrivateSpeakingCancelled` | Session Cancelled | private_speaking | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerPrivateSpeakingRescheduled` | Session Rescheduled | private_speaking | on/on/on | yes | no |
| 3 Classes & exam reminders | `LearnerPrivateSpeakingNoShow` | Session No-Show | private_speaking | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerClassBookingConfirmed` | Class Booking Confirmed | lessons | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerLiveClassCancelled` | Live Class Cancelled | live_classes | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerLiveClassReminder` | Live Class Reminder | live_classes | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerLiveClassRecordingReady` | Live Class Recording Ready | live_classes | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerMissedLesson` | Missed Lesson | lessons | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerHomeworkDue` | Homework Due | lessons | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerLessonUnlocked` | Lesson Unlocked | lessons | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerMockScheduled` | Mock Scheduled | mocks | on/on/on | yes | no |
| 3 Classes & exam reminders | `LearnerMockReminder24h` | Mock Reminder 24h | mocks | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerMockReminder2h` | Mock Reminder 2h | mocks | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerMockReminder30m` | Mock Reminder 30m | mocks | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerMockReminder1h` | Mock Reminder 1h | mocks | on/on/on | yes | no |
| 3 Classes & exam reminders | `LearnerMockReminder15m` | Mock Reminder 15m | mocks | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerMockTechnicalCheck` | Mock Technical Check | mocks | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerMockStarted` | Mock Started | mocks | on/off/on | no | no |
| 3 Classes & exam reminders | `LearnerMockIncomplete` | Mock Incomplete | mocks | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerSpeakingBooked` | Speaking Booked | speaking | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerSpeakingReminder24h` | Speaking Reminder 24h | speaking | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerSpeakingReminder30m` | Speaking Reminder 30m | speaking | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerSpeakingTutorJoined` | Tutor Joined | speaking | on/off/on | no | no |
| 3 Classes & exam reminders | `LearnerSpeakingStudentLate` | Speaking Session Late | speaking | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerSpeakingRescheduleNeeded` | Speaking Reschedule Needed | speaking | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerWritingAssigned` | Writing Assigned | writing | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerWritingDeadlineReminder` | Writing Deadline Reminder | writing | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerClassEnrollmentConfirmed` | Class Enrollment Confirmed | live_classes | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerClassCancelledByTutor` | Class Cancelled by Tutor | live_classes | on/on/on | no | no |
| 3 Classes & exam reminders | `LearnerClassCancelledByUser` | Class Cancellation Confirmed | live_classes | off/on/off | no | no |
| 3 Classes & exam reminders | `LearnerClassWaitlistOpening` | Waitlist Slot Available | live_classes | on/off/on | no | no |
| 3 Classes & exam reminders | `LearnerClassFeedbackRequest` | Class Feedback Request | live_classes | off/on/off | no | no |
| 4 Study motivation & streaks | `LearnerStudyPlanRegenerated` | Study Plan Regenerated | study_plan | on/off/on | no | yes |
| 4 Study motivation & streaks | `LearnerStudyPlanDueReminder` | Study Plan Reminder | reminders | on/on/on | no | yes |
| 4 Study motivation & streaks | `LearnerCompanionReminder` | Sami Reminder | reminders | on/off/off | no | yes |
| 4 Study motivation & streaks | `LearnerCompanionWeeklyProgress` | Weekly Progress Summary | progress | on/off/off | no | yes |
| 4 Study motivation & streaks | `LearnerCompanionPositiveMoment` | Positive Moment | progress | on/off/off | no | yes |
| 4 Study motivation & streaks | `LearnerDailyStudyReminder` | Daily Study Reminder | reminders | on/on/on | no | yes |
| 4 Study motivation & streaks | `LearnerWeakSkillReminder` | Weak Skill Reminder | learning | on/on/on | no | yes |
| 4 Study motivation & streaks | `LearnerStreakReminder` | Streak Reminder | engagement | on/off/on | no | yes |
| 4 Study motivation & streaks | `LearnerMockRetakeRecommended` | Mock Retake Recommended | mocks | on/on/on | no | yes |
| 4 Study motivation & streaks | `LearnerInactiveNudge` | Inactive Learner Nudge | engagement | on/on/on | no | yes |
| 4 Study motivation & streaks | `LearnerExamUrgencyReminder` | Exam Urgency Reminder | engagement | on/on/on | no | yes |
| 5 Offers & promotions | `LearnerTrialConversionNudge` | Trial Conversion Nudge | marketing | off/off/off | no | yes |
| 5 Offers & promotions | `LearnerAbandonedCheckout` | Abandoned Checkout | marketing | off/off/off | no | yes |
| 5 Offers & promotions | `LearnerWinBack` | Win-Back | marketing | off/off/off | no | yes |
| 5 Offers & promotions | `LearnerCourseLaunch` | Course Launch | marketing | off/off/off | no | yes |

A learner event that is not in the table falls back to Essential when its catalogue category is billing, account, security or freeze; any other new learner event has no group and stays a per-event setting only. **Rule for future events:** add the key to `NotificationGroups.Map` in the same commit that adds it to the catalogue. Expert and admin events have no group.
The reconciliation against the real catalogue found exactly the 93 learner keys of the analysis (25 + 19 + 34 + 11 + 4); no key had to be re-homed.

## 4. Migration and preservation rules
* No stored data is rewritten. Every earlier per-event opt-out and explicit opt-in lives in the same `NotificationPreference.EventOverridesJson` and keeps winning over any default, so the group view simply reads it.
* Owner decision 3 Nov 2026: the 8 study-reminder events (study plan, daily, weak skill, streak, retake, inactivity, exam urgency) keep the built-in channel defaults they had before this release, so a learner who never chose keeps receiving them and can switch the group off. Only the 4 promotional events of group 5 are OFF by default (`DefaultChannels` off; the e-mail mode is kept so an opt-in still sends). Defaults apply only where a learner has **no stored choice** for the event; a stored opt-out or opt-in always wins, nobody is auto-enrolled into promotions and nobody previously opted out is re-enrolled. No marker is needed because the stored choice itself is the marker.
* Consequence: a learner who never touched anything keeps their study reminders and stops receiving only the four promotional notifications until they opt in.
* An admin policy override row saved earlier for one of these events still wins over the built-in default (existing admin precedence is unchanged).
* An old opt-out of an event that is now Essential (for example a credit warning or a freeze confirmation) no longer silences its in-app and e-mail delivery. This is the intended meaning of "always delivered when necessary".
* A marketing unsubscribe recorded in the suppression list still blocks promotional e-mail even if the candidate later switches the group on.

## 5. Reminder dedupe policy (mock bookings)
* The planner fired the event named "1h" at 2 hours and the one named "15m" at 30 minutes, and sent every crossed offset at once for a late booking. Now the event key always matches its offset (24h, 2h, 1h, 30m, 15m), and the titles read "Your mock exam starts in 1 hour" from the real time left.
* **Policy:** at most one reminder per recipient per booking per check, the nearest configured offset the booking has crossed. A late booking therefore never produces a 24h + 2h + 1h + 30m + 15m burst. Repeats are still absorbed by the existing notification dedupe key.
* **Admin tunable:** Admin > Settings > All backend tunables > "Notifications and email" > **Mock booking reminder times** (`notify.mock_reminder_offsets_minutes`). Comma-separated minutes, recognised values 1440, 120, 60, 30, 15, default `1440,60` (24 hours and 1 hour; the 1-hour reminder is the protected one). An empty or unrecognised list falls back to the default, so reminders cannot be switched off by a typo.
* Note: a booking that already received the old "1h"-named reminder at T-2h will not get a second 1-hour reminder (same dedupe key). One-off effect for bookings made before this release.

## 6. Time zone behaviour
* **Single source of truth:** `LearnerUser.Timezone`. Reminders, quiet hours, digests and the streak read it; `NotificationPreference.Timezone` is a copy that follows it (synchronised whenever preferences are read for delivery).
* **Modes** (stored as `timeZoneMode` inside `LearnerSettings.NotificationsJson`): **automatic** (default) follows the device each time the app opens and when it returns to the foreground in a different zone (`LearnerTimeZoneSync`, plus the performance request that already carries `tz`); **manual** is a permanent override that no device can change. A zone typed on the old Notifications page (non-UTC and different from the learner row) is kept as manual on first read.
* **API:** `GET /v1/me/time-zone` returns `{ timeZone, mode }`; `PUT /v1/me/time-zone` accepts `{ mode?, timeZone?, deviceTimeZone? }`. The IANA id is validated with `TimeZoneInfo` (length, character shape, known zone). An unknown device zone is ignored, never an error. It is not behind the freeze write gate.
* **Settings > Time Zone & Quiet Hours:** switch "Use my device time zone (automatic)"; searchable list of every IANA zone with today's offset (UK shows BST in summer, GMT in winter); current local time and offset; example line; quiet hours switch, start and end time, overnight note, explanation that essential notices, booking confirmations and class or exam reminders are never delayed. "(UTC) Coordinated Universal Time" is never shown unless the candidate is on UTC.
* **DST / worked example (for the owner's tests):** a class set for 19:00 Europe/London on 2 Nov 2026 (GMT) shows 21:00 in Africa/Cairo (UTC+02:00) and 23:00 in Asia/Dubai (UTC+04:00). The same 19:00 UK slot on a summer date (BST) shows 22:00 in Dubai and, while Egypt observes summer time, 21:00 in Cairo (UTC+03:00). The UK clocks go back on 25 Oct 2026 and forward on 28 Mar 2027; instants are stored in UTC, so only the displayed wall-clock moves and reminders are not shifted. `lib/domain/local-time.ts` (`formatInTimeZone`, `londonLocalToUtc`) does the conversion; admin screens keep Europe/London.
* Entitlement duration arithmetic is UTC-instant based and unchanged.

## 7. Screens converted to the candidate's zone, and screens left
Status: **written, not compiled, not tested - owner QA.** The follow-up pass of 3 Nov 2026 converted the remaining learner history-style screens (the "about 80 files" of the first version of this section), so a learner-facing instant is shown in the candidate's zone everywhere except the items listed at the end of this section, each with its reason.

### The pattern (use it for every new learner screen)
* **Hook:** `const { timeZone, format, formatLocale } = useLearnerTimeZone()` (`hooks/use-learner-time-zone.ts`). The zone is the device zone in automatic mode, the saved zone in manual mode, and the device zone for a signed-out visitor and for the expert, tutor and admin roles (so a shared component used by those roles looks exactly as before). On the server and during hydration the hook answers `UTC`, then re-renders with the real zone, so markup never differs.
* **Wording stays:** `formatLocale(value, kind, locale?, options?, fallback?)` is the per-screen `toLocaleDateString` / `toLocaleString` / `toLocaleTimeString` with the caller's own locale and options kept; only the zone changes (`kind` is `'date' | 'dateTime' | 'time'`). It sits on the pure `formatLocaleInTimeZone()` in `lib/domain/local-time.ts`, which returns the fallback (a dash by default) for an unparseable value, never "Invalid Date", never throws, and falls back to the device zone for a bad zone id. Screens that already used `Intl.DateTimeFormat` simply got `timeZone` added to their options. `formatInTimeZone()` (fixed en-GB layout) stays for new displays.
* **Module-level helpers** that cannot call a hook take the zone as a parameter (`formatDate(value, timeZone)`), and the component passes the hook's `timeZone`. Shared helpers got an optional zone argument that defaults to the device zone, so callers that do not pass one behave as before: `formatValidityWindow(from, to, timeZone?)` (`lib/format-allowance.ts`), `formatResultDate(value, timeZone?)` (`components/domain/performance/performance-status.tsx`), `RecallTierBadge timeZone` prop (`components/ui/badge.tsx`).
* **Calendar dates are never shifted.** A value that is a calendar day and not an instant (exam date, study-plan day, a bare `yyyy-MM-dd`) is read in UTC (`new Date('2026-11-02')` is midnight UTC) or built from its own parts, so it prints the same day for everyone. Two places that used to shift a bare date for candidates west of UTC now read it in UTC: the submissions list (`formatSubmissionAttemptDate`, only when the value has no time) and the Sami "best score on" day (`formatCalendarDate`).

### Converted earlier (2 Nov)
* `/private-speaking`: booking list, slot list (grouped by the candidate's own calendar day), slot confirmation, reschedule, booking payload `learnerTimezone`.
* `/mocks/bookings`: scheduled time, reschedule slot search and slot labels (shows "booked in X" when the booking was made in another zone). `/mocks/bookings/new`: slot search, labels and booking zone.
* `/classes` and `/classes/[id]`: session start and end, with "originally 19:00 UK time".
* `/account/billing`: access expiry, next renewal, invoice dates. Add-on purchase modal: "Access until". Writing My Work list: last activity. Learner freshness tooltip.
* Notifications Settings and Time Zone pages (quiet hours, local time).

### Converted in the 3 Nov follow-up
Pages (`app/(learner)/...` unless noted):
* **Account and billing:** `billing` (renewal and invoice dates), `billing/manual-payment` (submitted at), `billing/score-guarantee` (pledge expiry), `affiliate` (commission dates), `settings/sessions` (device last used and created dates), `app/learner/tutor-book` (update dates), `components/billing/InvoiceTable.tsx` (`/account/billing/invoices`).
* **Classes:** `me/classes/upcoming` (start in the candidate's zone with "originally ... UK time", end), `me/classes/past`, `me/classes/[sessionId]/transcript` (processed at).
* **Results, history and progress:** `progress`, `readiness` and the dashboard performance section (result dates, through `formatResultDate`), `submissions` and `submissions/[id]` (attempt and returned dates), `predictions`, `placement-test/history`, `vocabulary/quiz/history`, `speaking/recordings`, `speaking/sessions/[id]/results` (submitted at), `writing/submissions/[id]` (submitted at), `writing/showcase`, `writing/buddy` (message times), `mocks/readiness` (task completed), `mocks` ("Started ..." line), `pronunciation` and `conversation` (quota reset time), `tutoring`, `marketplace`, `achievements/certificate` and `achievements/certificates` (issued dates), `reading` (assignment due date) and `reading/stats` (score history dates), `next-actions` ("Generated at"), `escalations` and `escalations/[id]`, `peer-review`, `community`, `community/threads/my`, `community/threads/[threadId]`, `community/peer-review` and `community/peer-review/[requestId]`, `vocabulary/browse`, `recalls/words` and `recalls/favourites` (the "last repeated" tooltip).
* **Dashboard:** the freeze card start and end (`app/(learner)/page.tsx`; this card belongs to the Freeze engineer, only the two timestamp lines and one hook call were touched), active access end dates (`components/domain/dashboard/active-access-section.tsx`), the Extend access prompt (`components/learner/extend-access-cta.tsx`), the entitlement summary expiry (`components/domain/catalog/catalog-sections.tsx`), the credits card validity lines (`components/domain/billing/credit-balance-card.tsx`).
* **Shared components:** notification centre (the "Today / Yesterday / Earlier" groups are now cut at midnight in the candidate's zone, and the older-than-a-week date is zone-aware; the "5m ago" style stays zone independent), Sami panels (`CompanionHandoffsPanel`, `CompanionMistakesPanel`, `CompanionScoresPanel`), grammar free-tier reset date, assigned reading due date, the Listening tutor feedback date, speaking assessment column timestamps, Writing band history chart axis, Writing mistake card "last seen".

### Left on a fixed zone on purpose
* **Calendar dates without a time** (they must not shift): exam target date and exam bookings (`exam-booking`, dashboard / `progress` / `readiness` "exam date", `study-plan-progress-panel`), study-plan calendar and the Writing "today" plan day, the day grid and week labels of `/private-speaking` and `/mocks/bookings/new`.
* **Booking creation input:** `mocks/setup` sends the device zone with the slot the candidate typed into a `datetime-local` field, which is read in the device zone; changing only the label would make the two disagree. Same known limitation as the day grid below.
* **Live "now" stamps:** the placement writing "Saved 14:32" autosave stamp (a callback with timer dependencies; it is the wall-clock moment of the save) and the video watermark overlay (an anti-piracy device clock).
* **Signed-out screens:** device verification (`components/auth/device-challenge-form.tsx`) and registration have no saved zone.
* **Not candidate screens:** the sponsor portal (`app/sponsor`), expert, tutor and admin screens, and the privileged Reading override view (`components/domain/reading/privileged-attempt-review.tsx`) keep their own zone. Admin screens remain Europe/London by design (`lib/domain/datetime.ts`).
* **Server-formatted or card text:** the mock report `date` label (a string from the API), and the Statement of Results card (`lib/adapters/oet-sor-adapter.ts`, not restyled).
* Known limitation: the day grid on the mock booking pages is built from the device's calendar days; for a candidate whose manual zone differs from the device the first/last day of the grid can be off by one.
* Known limitation: a value the API sends **without** a `Z` or offset is read by the browser as device-local time and is then converted as if it were; candidate-facing timestamps are expected to be UTC instants.

## 8. Exam format: one value, every entry point
* Stored value: `LearnerGoal.TargetExamMode` (unchanged). The server accepts `paper`, `computer`, `home`, `unsure` (and empty to clear); anything else is rejected with `invalid_exam_mode`. Values already stored stay valid and readable.
* One hook, `useExamFormat()` (`hooks/use-exam-format.ts`), over the existing profile query and the goals PATCH: `mode`, `format`, `setMode`, `setFormat`, save state. After every write it puts the server's answer in the profile cache and invalidates the profile, the whole dashboard (home, entitlement, credits, active access) and any entitlement, credit or subscription query. The server value is authoritative; the catalogue's localStorage copy is only a signed-out fallback.
* Entry points: (1) **Settings > Study > Computer / Paper selection** (new; Paper / Computer / OET@Home / Not sure; saves on selection with Saved / failed state); (2) home allowance panel: "Switch to Computer-Based" is now an in-place action with a confirmation ("Changing your study preference never changes what you have paid for or an official OET booking"); (3) catalogue `bundle-selection.ts` writes through the same function; (4) the `/goals` "Target test mode" selector is unchanged and now refreshes the same caches after its save.
* OET@Home is never overwritten by an accidental "Computer-Based" (`setFormat('computer')` is a no-op for a `home` learner). Changing the format never touches paid entitlements, expiry or an official booking: it only decides whether the website Listening and Reading exams are listed.

## 9. Copy and layout cleanup
* "beta-gated" removed from `goals`, `ielts-guide`, `grammar` (plain wording: "IELTS study plans are not available yet. Your study plan is built for OET.").
* Notification labels are no longer truncated (the 93-row matrix is gone). Mobile bottom navigation (7 items at 375 px): tighter cell padding and letter spacing so the short labels fit; content already reserves `--bottom-nav-height` + safe-area space. Not visually verified.
* Browser push (honest states, no working-looking toggle when it cannot work): unsupported browser, denied permission, missing key and every non-web app each show a plain explanation and a "Not available" badge. The word "unsupported" is never printed. Mobile push shows "Phone push notifications are not available yet" while FCM registration stays disabled (**not enabled**, a native rebuild is out of scope).
* The old free-text "Timezone" box of `notification-preferences-panel.tsx` (used only by the expert settings page) is replaced by the shared searchable zone picker and its push block is honest. The learner view no longer uses that panel.

## 10. Platform notes
* The Web App changes reach the Android, iOS, Windows and macOS apps on deploy because they load the remote web origin. The browser zone is read inside each webview.
* **Mobile push stays PENDING**: `FCM_REGISTRATION_ENABLED = false` in `lib/mobile/push-notifications.ts` (a native rebuild with a Firebase Android/iOS app is required). Until then, push is shown as not available in the apps; notification centre and e-mail work everywhere.
* Browser push needs a supporting browser, a configured VAPID key and granted permission.

## 11. Owner test procedure (nothing below has been run)
| ID | Scenario | Steps | Expected | Result |
| --- | --- | --- | --- | --- |
| S-01 | New Settings navigation | Open Settings | Groups Account, Subscriptions, Study, Preferences, Accessibility, Danger Zone; every row opens | NOT RUN - owner QA |
| S-02 | Settings editable while frozen | Freeze the account (admin or self-service), open Settings, change low-bandwidth, exam format, time zone, notifications | No view-only banner, every change saves with a "Saved" line | NOT RUN - owner QA |
| S-03 | Save failure is visible | Turn the network off, flip a notification chip | "Could not save" message, state unchanged on reload | NOT RUN - owner QA |
| N-01 | Five groups only | Settings > Notifications | Exactly the five groups, no raw keys, no cut-off text | NOT RUN - owner QA |
| N-02 | Defaults | New candidate, open Notifications | Essential locked; Results, Classes and Motivation on; Offers off | NOT RUN - owner QA |
| N-03 | Group fan-out | Switch Motivation / Email on, reload and open on a second device | Stays on; Customised not shown | NOT RUN - owner QA |
| N-04 | Opt-out preserved | Account with an old per-event opt-out inside Results | Group shows on with "Customised"; that event stays off | NOT RUN - owner QA |
| N-05 | No auto-enrol | Account that opted out of marketing before | Offers still off; no promotional e-mail | NOT RUN - owner QA |
| N-06 | Essential cannot be switched off | Try PATCH `groupPreferences.essential` | `locked_notification_group` error | NOT RUN - owner QA |
| N-07 | Protected stays on | Switch Classes off, book a private speaking session | Booking confirmation and 1-hour reminder still arrive | NOT RUN - owner QA |
| N-08 | Credit warning transactional | Unsubscribe from marketing, trigger a low-credit warning | E-mail still sent | NOT RUN - owner QA |
| N-09 | Honest push | Open Notifications in an unsupported browser / in the Android app | Explanation line and "Not available" badge, no switch, no "Permission: unsupported" | NOT RUN - owner QA |
| R-01 | Reminder dedupe | Book a mock 50 minutes ahead | One reminder ("starts in 50 minutes"), not a burst | NOT RUN - owner QA |
| R-02 | Reminder set | Admin sets `1440,60,15`; book a mock 2 days ahead | 24h, 1h and 15 min reminders, titles match the time | NOT RUN - owner QA |
| P1-01 | Quiet hours overnight | Quiet 22:00 to 08:00; send an optional push at 23:00 | Push waits until 08:00 | NOT RUN - owner QA |
| P1-02 | Quiet hours exemptions | Same window; trigger a payment receipt or a class reminder | Delivered at once | NOT RUN - owner QA |
| T-01 | Auto zone | Device in Africa/Cairo, open the app, Settings > Time Zone | Automatic on, Cairo shown with UTC+02:00 | NOT RUN - owner QA |
| T-02 | Travel | Change device zone to Asia/Dubai, reopen the app | Zone follows in automatic mode | NOT RUN - owner QA |
| T-03 | Manual permanent | Switch automatic off, pick Europe/London, change device zone, reopen | Stays Europe/London on every device | NOT RUN - owner QA |
| T-04 | Worked example | 19:00 UK class on 2 Nov 2026 | Cairo 21:00, Dubai 23:00, "originally 19:00 UK time" | NOT RUN - owner QA |
| T-05 | UK DST | Same class on a BST date and a GMT date | Local time shifts by one hour correctly, reminders not shifted | NOT RUN - owner QA |
| T-06 | Cross-device | Change zone on phone, open web app | Same zone and mode | NOT RUN - owner QA |
| E-01 | Exam format sync | Change format in Settings > Study, then open home, catalogue, /goals | Same value everywhere without reload | NOT RUN - owner QA |
| E-02 | Home allowance switch | Click "Switch to Computer-Based" on home | Confirmation text, saves in place, panel updates | NOT RUN - owner QA |
| E-03 | OET@Home kept | Learner on OET@Home asks for Computer-Based | Remains OET@Home | NOT RUN - owner QA |
| E-04 | Entitlements untouched | Switch Paper to Computer and back | Expiry dates, credits and bookings unchanged | NOT RUN - owner QA |
| L-01 | Mobile layout 375 px | Open Settings, Notifications and Time Zone at 375 px | No horizontal scroll, 44 px targets, bottom nav labels readable | NOT RUN - owner QA |
| X-01 | Native apps | Repeat S-01, N-01, T-01, E-01 on Android, iOS, Windows, macOS builds | Same behaviour (mobile push shows not available) | NOT RUN - owner QA |

## 12. Known limitations and open decisions
* Not compiled or run. Every item in section 11 is unverified.
* The follow-up pass converted the remaining learner timestamp screens (section 7); it was written without a compiler or a test run, so every changed file is unverified until the `Build images` job and the owner's manual check.
* Group state treats a channel as on when any event delivers; a mixed group shows on with "Customised".
* `SubmitGoalsAsync` and the other freeze write gates were not touched (Freeze engineer).
* Mobile push (FCM) is not enabled; reported as PENDING.
* Decided by the owner (3 Nov 2026): existing learners keep their study reminders (restored built-in defaults, no data migration); the 4 promotional events default off.
