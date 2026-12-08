using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.MockExams;

public sealed record MockExamCreateSittingRequest(string? WritingRoute, string? SpeakingRoute, string? Timezone);
public sealed record MockExamRoutesRequest(string? WritingRoute, string? SpeakingRoute);
public sealed record MockExamEquipmentRequest(bool AudioPlayed, bool HeadphonesConfirmed, bool MicrophoneWorking, bool ScreenSizeOk, bool ConnectionOk, string? UserAgent, int? ScreenWidth, int? ScreenHeight);

/// <summary>
/// The Mock Examination Centre (owner brief v1.0, 07 Dec 2026; docs/MOCK-EXAM-CENTRE-2026-12-07.md). One sitting is one
/// Full Mock: Equipment check, Listening, Reading, Writing, Speaking, Results, on an exclusive unseen set chosen for the
/// candidate's profession. Listening and Reading run on the existing server-timed engines (bound to a hidden
/// exam_centre mock attempt, exam mode, audio once); Writing runs here with server timers and autosave and is graded by
/// the existing Writing pipeline (Standard) or by Dr Ahmed Hesham (Personal); Speaking is the Live Virtual Patient
/// two-card exam or a Real Speaking Mentor appointment on Zoom.
/// </summary>
public sealed partial class MockExamService(
    LearnerDbContext db,
    MockService mockService,
    SpeakingExamService speakingExams,
    IWritingSubmissionEvaluationPipeline writingPipeline,
    IServiceScopeFactory scopeFactory,
    IFileStorage storage,
    ZoomMeetingService zoom,
    ILogger<MockExamService> logger)
{
    public const int LrwMaxMinutes = MockExamContentService.ListeningMinutes + MockExamContentService.ReadingMinutes + 50;

    private static string NewId(string prefix) => prefix + Guid.NewGuid().ToString("N");

    private static string NewReference()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(8);
        return "MEC-" + new string(bytes.Select(b => alphabet[b % alphabet.Length]).ToArray());
    }

    private void AddEvent(string sittingId, string kind, string severity, string? actorId, object? details = null)
        => db.MockExamSittingEvents.Add(new MockExamSittingEvent
        {
            Id = NewId("mee_"),
            SittingId = sittingId,
            Kind = MockExamLedger.Fit(kind, 64),
            Severity = severity,
            ActorId = actorId,
            DetailsJson = details is null ? "{}" : JsonSerializer.Serialize(details, JsonSupport.Options),
            OccurredAt = DateTimeOffset.UtcNow,
        });

    private async Task<MockExamSitting> OwnedSittingAsync(string userId, string sittingId, CancellationToken ct)
        => await db.MockExamSittings.FirstOrDefaultAsync(s => s.Id == sittingId && s.UserId == userId, ct)
            ?? throw ApiException.NotFound("mock_exam_sitting_not_found", "Mock not found.");

    private async Task<List<MockExamSection>> SectionsAsync(string sittingId, CancellationToken ct)
        => (await db.MockExamSections.Where(s => s.SittingId == sittingId).ToListAsync(ct)).OrderBy(s => s.SequenceOrder).ToList();

    private static string NormalizeWritingRoute(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        MockExamRoutes.WritingStandard => MockExamRoutes.WritingStandard,
        MockExamRoutes.WritingPersonal => MockExamRoutes.WritingPersonal,
        _ => throw ApiException.Validation("mock_exam_writing_route", "Choose Standard or Personal Writing assessment."),
    };

    private static string NormalizeSpeakingRoute(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        MockExamRoutes.SpeakingVirtual => MockExamRoutes.SpeakingVirtual,
        MockExamRoutes.SpeakingMentor => MockExamRoutes.SpeakingMentor,
        _ => throw ApiException.Validation("mock_exam_speaking_route", "Choose Live Virtual Patient or Real Speaking Mentor."),
    };

    // ── Candidate profile / catalogue ───────────────────────────────────────────────────────────────────────────

    public async Task<object> AcknowledgeComputerBasedAsync(string userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var profile = await db.MockExamCandidateProfiles.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (profile is null)
        {
            profile = new MockExamCandidateProfile { UserId = userId, CreatedAt = now };
            db.MockExamCandidateProfiles.Add(profile);
        }
        profile.ComputerBasedAcknowledgedAt ??= now;
        profile.AcknowledgementVersion = MockExamCommerce.AcknowledgementVersion;
        profile.UpdatedAt = now;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"aud_{Guid.NewGuid():N}", OccurredAt = now, ActorId = userId, ActorName = "learner",
            Action = "Mock Exam Computer-Based Acknowledged", ResourceType = "MockExamCandidate", ResourceId = userId,
            Details = MockExamCommerce.AcknowledgementVersion,
        });
        await db.SaveChangesAsync(ct);
        return new { acknowledged = true, acknowledgedAt = profile.ComputerBasedAcknowledgedAt, version = profile.AcknowledgementVersion };
    }

    public async Task<object> CatalogueAsync(string userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var (profession, _) = await MockExamCommerce.LearnerProfessionAsync(db, userId, ct);
        var products = await db.BillingAddOns.AsNoTracking()
            .Where(a => a.AddonKind == MockExamCommerce.AddonKind && a.Status == BillingAddOnStatus.Active && a.Price > 0)
            .OrderBy(a => a.DisplayOrder).ThenBy(a => a.Price)
            .ToListAsync(ct);
        var acknowledged = await db.MockExamCandidateProfiles.AsNoTracking()
            .Where(p => p.UserId == userId).Select(p => p.ComputerBasedAcknowledgedAt).FirstOrDefaultAsync(ct);
        var balances = await MockExamLedger.BalancesAsync(db, userId, now, ct);
        var unseen = await MockExamContentService.UnseenPublishedSetCountAsync(db, userId, profession, ct);
        var heldFull = balances.First(b => b.Kind == MockExamEntitlementKinds.FullMock).Available;

        return new
        {
            profession,
            computerBasedOnly = true,
            acknowledgedAt = acknowledged,
            acknowledgementVersion = MockExamCommerce.AcknowledgementVersion,
            purchasableFullMocks = Math.Max(0, unseen - heldFull),
            balances = balances.Select(b => new { kind = b.Kind, b.Available, b.InUse, b.Granted, b.NextExpiry }),
            products = products.Select(a =>
            {
                var terms = MockExamCommerce.ReadTerms(a.GrantEntitlementsJson);
                var eligible = terms.Professions.Count == 0 || terms.Professions.Contains(profession);
                return new
                {
                    code = a.Code,
                    name = a.Name,
                    description = a.Description,
                    price = a.Price,
                    currency = a.Currency,
                    originalPrice = a.OriginalPriceGbp,
                    fullMocks = terms.FullMocks,
                    writingPersonal = terms.WritingPersonal,
                    speakingMentor = terms.SpeakingMentor,
                    validityDays = terms.ValidityDays,
                    professions = terms.Professions,
                    kind = terms.FullMocks > 0 ? "bundle" : "upgrade",
                    eligible,
                    maxQuantity = a.MaxQuantity,
                };
            }),
            policy = PolicyView(),
        };
    }

    public static object PolicyView() => new
    {
        version = Tunables.MockExamsPolicyVersion.Value,
        warning = SpeakingPolicyWarning,
        rescheduleLimit = Tunables.MockExamsRescheduleLimit.Value,
        rescheduleMinNoticeHours = Tunables.MockExamsRescheduleMinNoticeHours.Value,
        noShowPolicy = Tunables.MockExamsNoShowPolicy.Value,
        sla = new
        {
            standardWritingMinutes = Tunables.MockExamsStandardWritingSlaMinutes.Value,
            personalWritingHours = Tunables.MockExamsPersonalWritingSlaHours.Value,
            virtualSpeakingMinutes = Tunables.MockExamsVirtualSpeakingSlaMinutes.Value,
            mentorSpeakingMinutes = Tunables.MockExamsMentorSpeakingSlaMinutes.Value,
        },
    };

    /// <summary>The brief's verbatim reschedule/forfeit warning (section 09).</summary>
    public const string SpeakingPolicyWarning =
        "Your Speaking Mock appointment may be rescheduled subject to availability and the rescheduling policy. If you voluntarily cancel or forfeit your appointment, you will lose your Speaking entitlement. No replacement Speaking session or credit refund will be provided for voluntary cancellation, subject to applicable statutory rights.";

    // ── Dashboard ───────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<object> DashboardAsync(string userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var sittings = await db.MockExamSittings.AsNoTracking()
            .Where(s => s.UserId == userId && s.State != MockExamSittingStates.Cancelled)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync(ct);
        foreach (var active in sittings.Where(s => MockExamSittingStates.Active.Contains(s.State)))
        {
            await SyncSittingAsync(active.Id, ct);
        }

        var views = new List<object>();
        foreach (var s in await db.MockExamSittings.AsNoTracking()
                     .Where(s => s.UserId == userId && s.State != MockExamSittingStates.Cancelled)
                     .OrderByDescending(s => s.CreatedAt).ToListAsync(ct))
        {
            views.Add(await SittingViewAsync(s, forCandidate: true, ct));
        }

        var results = await db.MockExamResults.AsNoTracking()
            .Where(r => r.UserId == userId && r.PublishedAt != null)
            .OrderBy(r => r.PublishedAt)
            .ToListAsync(ct);
        var goal = await db.Goals.AsNoTracking().Where(g => g.UserId == userId).OrderByDescending(g => g.UpdatedAt)
            .Select(g => new { g.TargetListeningScore, g.TargetReadingScore, g.TargetWritingScore, g.TargetSpeakingScore, g.TargetCountry })
            .FirstOrDefaultAsync(ct);

        return new
        {
            serverNow = now,
            balances = (await MockExamLedger.BalancesAsync(db, userId, now, ct)).Select(b => new { kind = b.Kind, b.Available, b.InUse, b.Granted, b.NextExpiry }),
            sittings = views,
            history = results.Select(ResultView),
            targets = goal,
            policy = PolicyView(),
        };
    }

    public async Task<object> GetSittingAsync(string userId, string sittingId, CancellationToken ct)
    {
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        if (MockExamSittingStates.Active.Contains(sitting.State))
        {
            await SyncSittingAsync(sitting.Id, ct);
            sitting = await db.MockExamSittings.AsNoTracking().FirstAsync(s => s.Id == sittingId, ct);
        }
        return await SittingViewAsync(sitting, forCandidate: true, ct);
    }

    public async Task<object?> SittingForMockAttemptAsync(string userId, string mockAttemptId, CancellationToken ct)
    {
        var sitting = await db.MockExamSittings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId && s.MockAttemptId == mockAttemptId, ct);
        return sitting is null ? null : new { sittingId = sitting.Id, sitting.Reference, sitting.State };
    }

    /// <summary>
    /// What a candidate may see: section states, routes, deadlines and the scores the progressive-results rule allows
    /// (owner addendum v1.2, MockExamScoreRelease): nothing during the timed written exam or the immediate virtual Speaking;
    /// otherwise each section as soon as it is scored. Once the whole Mock is published every figure comes from the one
    /// canonical result record, the same one the e-mail and the Statement PDF use.
    /// </summary>
    private async Task<object> SittingViewAsync(MockExamSitting sitting, bool forCandidate, CancellationToken ct)
    {
        var sections = await db.MockExamSections.AsNoTracking().Where(s => s.SittingId == sitting.Id).ToListAsync(ct);
        sections = sections.OrderBy(s => s.SequenceOrder).ToList();
        var booking = await db.MockExamBookings.AsNoTracking()
            .Where(b => b.SittingId == sitting.Id && b.ReplacedByBookingId == null)
            .OrderByDescending(b => b.CreatedAt)
            .FirstOrDefaultAsync(ct);
        var assessments = await db.MockExamAssessments.AsNoTracking().Where(a => a.SittingId == sitting.Id).ToListAsync(ct);
        var result = await db.MockExamResults.AsNoTracking().FirstOrDefaultAsync(r => r.SittingId == sitting.Id, ct);
        var now = DateTimeOffset.UtcNow;
        var fullyPublished = result?.PublishedAt is not null && sitting.State != MockExamSittingStates.Invalidated;
        var speakingSection = sections.FirstOrDefault(s => s.Component == MockExamComponents.Speaking);

        bool ScoreVisible(MockExamSection s)
            => !forCandidate || MockExamScoreRelease.CandidateMaySee(sitting, s, speakingSection, fullyPublished);

        // After publication the canonical result record is the only source of the figures shown.
        (int? Raw, int? Scaled, string? Grade) Figures(MockExamSection s)
        {
            if (!fullyPublished || result is null) return (s.RawScore, s.ScaledScore, s.Grade);
            return s.Component switch
            {
                MockExamComponents.Listening => (result.ListeningRaw, result.ListeningScaled, result.ListeningGrade),
                MockExamComponents.Reading => (result.ReadingRaw, result.ReadingScaled, result.ReadingGrade),
                MockExamComponents.Writing => (null, result.WritingScaled, result.WritingGrade),
                _ => (null, result.SpeakingScaled, result.SpeakingGrade),
            };
        }

        var mentorName = booking is null ? null
            : await db.MockExamMentors.AsNoTracking().Where(m => m.Id == booking.MentorId).Select(m => m.DisplayName).FirstOrDefaultAsync(ct);
        var joinOpen = booking is not null && booking.Status == MockExamBookingStatuses.Confirmed
            && now >= booking.StartUtc.AddMinutes(-15) && now <= booking.EndUtc;

        return new
        {
            id = sitting.Id,
            reference = sitting.Reference,
            state = sitting.State,
            profession = sitting.Profession,
            writingRoute = sitting.WritingRoute,
            speakingRoute = sitting.SpeakingRoute,
            setVersion = forCandidate ? null : $"{sitting.SetCode} v{sitting.SetVersion}",
            createdAt = sitting.CreatedAt,
            startBy = sitting.StartBy,
            equipmentCheckedAt = sitting.EquipmentCheckedAt,
            startedAt = sitting.StartedAt,
            lrwCompletedAt = sitting.LrwCompletedAt,
            completedAt = sitting.CompletedAt,
            invalidated = sitting.State == MockExamSittingStates.Invalidated,
            invalidationNote = sitting.State == MockExamSittingStates.Invalidated
                ? "This Mock was closed because of a technical problem. A replacement Mock has been added to your account." : null,
            serverNow = now,
            sections = sections.Select(s =>
            {
                var assessment = assessments.FirstOrDefault(a => a.SectionId == s.Id);
                var visible = ScoreVisible(s) && s.State == MockExamSectionStates.Scored;
                var figures = Figures(s);
                var lr = s.Component is MockExamComponents.Listening or MockExamComponents.Reading;
                return new
                {
                    component = s.Component,
                    order = s.SequenceOrder,
                    route = s.Route,
                    state = s.State,
                    startedAt = s.StartedAt,
                    deadlineAt = s.DeadlineAt,
                    submittedAt = s.SubmittedAt,
                    assessmentDueAt = s.AssessmentDueAt,
                    overdue = s.State == MockExamSectionStates.Assessing && s.AssessmentDueAt is { } due && now > due,
                    scaledScore = visible ? figures.Scaled : null,
                    grade = visible ? figures.Grade : null,
                    rawScore = visible && lr ? figures.Raw : null,
                    rawMax = visible && lr ? (s.RawMax is > 0 ? s.RawMax : 42) : null,
                    scoreReleased = visible,
                    notCompletedReason = s.State is MockExamSectionStates.NotCompleted or MockExamSectionStates.Forfeited ? s.FailureReason : null,
                    feedback = visible && assessment is not null && assessment.State == MockExamAssessmentStates.Published
                        ? new
                        {
                            written = assessment.WrittenFeedback,
                            hasVoice = !string.IsNullOrWhiteSpace(assessment.VoiceMediaAssetId),
                            hasDocument = !string.IsNullOrWhiteSpace(assessment.DocumentMediaAssetId),
                            criteria = JsonSupport.Deserialize<Dictionary<string, int>>(assessment.CriterionScoresJson, new()),
                            assessmentId = assessment.Id,
                        }
                        : null,
                    writingSubmissionId = visible && fullyPublished && s.Component == MockExamComponents.Writing && s.Route == MockExamRoutes.WritingStandard
                        ? s.WritingSubmissionId : null,
                };
            }),
            booking = booking is null ? null : new
            {
                id = booking.Id,
                status = booking.Status,
                startUtc = booking.StartUtc,
                endUtc = booking.EndUtc,
                timezone = booking.CandidateTimezone,
                mentor = mentorName,
                rescheduleCount = booking.RescheduleCount,
                rescheduleLimit = Tunables.MockExamsRescheduleLimit.Value,
                canReschedule = booking.Status == MockExamBookingStatuses.Confirmed
                    && booking.RescheduleCount < Tunables.MockExamsRescheduleLimit.Value
                    && booking.StartUtc - now >= TimeSpan.FromHours(Tunables.MockExamsRescheduleMinNoticeHours.Value),
                rescheduleDeadline = booking.StartUtc.AddHours(-Tunables.MockExamsRescheduleMinNoticeHours.Value),
                joinOpen,
                joinUrl = forCandidate ? (joinOpen ? booking.ZoomJoinUrl : null) : booking.ZoomJoinUrl,
                meetingReady = !string.IsNullOrWhiteSpace(booking.ZoomJoinUrl),
                policyVersion = booking.PolicyVersion,
                policyAcceptedAt = booking.PolicyAcceptedAt,
            },
            result = result is null || !fullyPublished ? null : ResultView(result),
        };
    }

    public static object ResultView(MockExamResult r) => new
    {
        sittingId = r.SittingId,
        reference = r.Reference,
        status = r.Status,
        profession = r.Profession,
        completedAt = r.CompletedAt,
        publishedAt = r.PublishedAt,
        writingRoute = r.WritingRoute,
        speakingRoute = r.SpeakingRoute,
        speakingStatus = r.SpeakingStatus,
        listening = new { raw = r.ListeningRaw, scaled = r.ListeningScaled, grade = r.ListeningGrade },
        reading = new { raw = r.ReadingRaw, scaled = r.ReadingScaled, grade = r.ReadingGrade },
        writing = new { scaled = r.WritingScaled, grade = r.WritingGrade },
        speaking = new { scaled = r.SpeakingScaled, grade = r.SpeakingGrade },
        isFullStatement = r.Status == MockExamResultStatuses.Complete,
        label = r.Status == MockExamResultStatuses.Complete
            ? "Mock Statement of Results - practice mock only, not an official OET result"
            : "Incomplete Mock summary - not a full statement of results",
    };

    // ── Sitting lifecycle (before the timed start) ─────────────────────────────────────────────────────────────

    public async Task<object> CreateSittingAsync(string userId, MockExamCreateSittingRequest request, CancellationToken ct)
    {
        var writingRoute = NormalizeWritingRoute(request.WritingRoute);
        var speakingRoute = NormalizeSpeakingRoute(request.SpeakingRoute);
        var (profession, targetCountry) = await MockExamCommerce.LearnerProfessionAsync(db, userId, ct);
        if (string.IsNullOrWhiteSpace(profession))
        {
            throw ApiException.Validation("mock_exam_profession_required", "Choose your profession in your profile first.");
        }

        var acknowledged = await db.MockExamCandidateProfiles.AsNoTracking()
            .AnyAsync(p => p.UserId == userId && p.ComputerBasedAcknowledgedAt != null, ct);
        if (!acknowledged)
        {
            throw ApiException.Validation("mock_exam_computer_based_ack_required", "Please confirm that you understand the Mock is computer-based only.");
        }

        var timezone = NormalizeTimezone(request.Timezone)
            ?? await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Timezone).FirstOrDefaultAsync(ct)
            ?? "UTC";

        await using var tx = await MockExamLedger.BeginUserLockAsync(db, userId, ct);
        var open = await db.MockExamSittings.AsNoTracking().AnyAsync(s => s.UserId == userId
            && (s.State == MockExamSittingStates.Selected || s.State == MockExamSittingStates.InProgress), ct);
        if (open)
        {
            throw ApiException.Conflict("mock_exam_sitting_open", "Finish or cancel your current Mock before starting another.");
        }

        var picked = await MockExamContentService.PickUnseenSetAsync(db, userId, profession, ct)
            ?? throw ApiException.Conflict("mock_exam_no_unseen_set", "There is no unseen Mock paper for your profession right now. Please contact support.");

        var now = DateTimeOffset.UtcNow;
        var sitting = new MockExamSitting
        {
            Id = NewId("msit_"),
            Reference = NewReference(),
            UserId = userId,
            Profession = profession,
            TargetCountry = targetCountry,
            SetId = picked.Set.Id,
            SetCode = picked.Set.Code,
            SetVersion = picked.Set.Version,
            WritingScenarioId = picked.Form.WritingScenarioId,
            SpeakingMockSetId = picked.Form.SpeakingMockSetId,
            WritingRoute = writingRoute,
            SpeakingRoute = speakingRoute,
            State = MockExamSittingStates.Selected,
            CandidateTimezone = timezone,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.MockExamSittings.Add(sitting);

        var uses = new List<MockExamEntitlementUse>
        {
            await MockExamLedger.ReserveAsync(db, userId, MockExamEntitlementKinds.FullMock, sitting.Id, now, ct),
        };
        if (writingRoute == MockExamRoutes.WritingPersonal)
            uses.Add(await MockExamLedger.ReserveAsync(db, userId, MockExamEntitlementKinds.WritingPersonal, sitting.Id, now, ct));
        if (speakingRoute == MockExamRoutes.SpeakingMentor)
            uses.Add(await MockExamLedger.ReserveAsync(db, userId, MockExamEntitlementKinds.SpeakingMentor, sitting.Id, now, ct));

        sitting.StartBy = await ComputeStartByAsync(uses, now, ct);

        var order = 1;
        foreach (var component in MockExamComponents.Ordered)
        {
            db.MockExamSections.Add(new MockExamSection
            {
                Id = NewId("msec_"),
                SittingId = sitting.Id,
                UserId = userId,
                Component = component,
                SequenceOrder = order++,
                Route = component switch
                {
                    MockExamComponents.Writing => writingRoute,
                    MockExamComponents.Speaking => speakingRoute,
                    _ => null,
                },
                State = component == MockExamComponents.Listening ? MockExamSectionStates.Ready : MockExamSectionStates.Locked,
                ContentPaperId = component switch
                {
                    MockExamComponents.Listening => picked.Set.ListeningPaperId,
                    MockExamComponents.Reading => picked.Set.ReadingPaperId,
                    _ => null,
                },
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        AddEvent(sitting.Id, "routes_selected", "info", userId, new { writingRoute, speakingRoute, set = $"{picked.Set.Code} v{picked.Set.Version}" });
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return await SittingViewAsync(sitting, forCandidate: true, ct);
    }

    private async Task<DateTimeOffset?> ComputeStartByAsync(IEnumerable<MockExamEntitlementUse> uses, DateTimeOffset now, CancellationToken ct)
    {
        var lotIds = uses.Select(u => u.LotId).Distinct().ToList();
        var expiries = await db.MockExamEntitlementLots.AsNoTracking()
            .Where(l => lotIds.Contains(l.Id) && l.ExpiresAt != null)
            .Select(l => l.ExpiresAt!.Value)
            .ToListAsync(ct);
        DateTimeOffset? startBy = expiries.Count == 0 ? null : expiries.Min();
        var windowDays = Tunables.MockExamsCompletionWindowDays.Value;
        if (windowDays > 0)
        {
            var window = now.AddDays(windowDays);
            startBy = startBy is null || window < startBy ? window : startBy;
        }
        return startBy;
    }

    private static string? NormalizeTimezone(string? tz)
    {
        if (string.IsNullOrWhiteSpace(tz) || tz.Length > 64) return null;
        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(tz.Trim());
            return tz.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task<object> ChangeRoutesAsync(string userId, string sittingId, MockExamRoutesRequest request, CancellationToken ct)
    {
        var writingRoute = NormalizeWritingRoute(request.WritingRoute);
        var speakingRoute = NormalizeSpeakingRoute(request.SpeakingRoute);
        await using var tx = await MockExamLedger.BeginUserLockAsync(db, userId, ct);
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        if (sitting.State != MockExamSittingStates.Selected || sitting.StartedAt is not null)
        {
            throw ApiException.Conflict("mock_exam_routes_locked", "Routes can only be changed before the timed exam starts.");
        }

        var now = DateTimeOffset.UtcNow;
        var hasBooking = await db.MockExamBookings.AnyAsync(b => b.SittingId == sitting.Id && b.Status == MockExamBookingStatuses.Confirmed, ct);
        if (sitting.SpeakingRoute == MockExamRoutes.SpeakingMentor && speakingRoute != MockExamRoutes.SpeakingMentor && hasBooking)
        {
            throw ApiException.Conflict("mock_exam_routes_booking", "You have a Speaking appointment. Reschedule or forfeit it instead of changing the route.");
        }

        if (writingRoute != sitting.WritingRoute)
        {
            if (writingRoute == MockExamRoutes.WritingPersonal)
                await MockExamLedger.ReserveAsync(db, userId, MockExamEntitlementKinds.WritingPersonal, sitting.Id, now, ct);
            else
                await MockExamLedger.ReleaseReservedAsync(db, sitting.Id, MockExamEntitlementKinds.WritingPersonal, "route changed before start", now, ct);
        }
        if (speakingRoute != sitting.SpeakingRoute)
        {
            if (speakingRoute == MockExamRoutes.SpeakingMentor)
                await MockExamLedger.ReserveAsync(db, userId, MockExamEntitlementKinds.SpeakingMentor, sitting.Id, now, ct);
            else
                await MockExamLedger.ReleaseReservedAsync(db, sitting.Id, MockExamEntitlementKinds.SpeakingMentor, "route changed before start", now, ct);
        }

        sitting.WritingRoute = writingRoute;
        sitting.SpeakingRoute = speakingRoute;
        sitting.UpdatedAt = now;
        foreach (var s in await db.MockExamSections.Where(s => s.SittingId == sitting.Id).ToListAsync(ct))
        {
            if (s.Component == MockExamComponents.Writing) s.Route = writingRoute;
            if (s.Component == MockExamComponents.Speaking) s.Route = speakingRoute;
            s.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        var activeUses = await db.MockExamEntitlementUses.AsNoTracking()
            .Where(u => u.SittingId == sitting.Id && u.State == MockExamUseStates.Reserved).ToListAsync(ct);
        sitting.StartBy = await ComputeStartByAsync(activeUses, now, ct);
        AddEvent(sitting.Id, "routes_changed", "info", userId, new { writingRoute, speakingRoute });
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return await SittingViewAsync(sitting, forCandidate: true, ct);
    }

    public async Task<object> CancelBeforeStartAsync(string userId, string sittingId, CancellationToken ct)
    {
        await using var tx = await MockExamLedger.BeginUserLockAsync(db, userId, ct);
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        if (sitting.State != MockExamSittingStates.Selected || sitting.StartedAt is not null)
        {
            throw ApiException.Conflict("mock_exam_cancel_locked", "A Mock can only be cancelled before the timed exam starts.");
        }
        if (await db.MockExamBookings.AnyAsync(b => b.SittingId == sitting.Id && b.Status == MockExamBookingStatuses.Confirmed, ct))
        {
            throw ApiException.Conflict("mock_exam_cancel_booking", "You have a Speaking appointment. Reschedule it, or forfeit Speaking, instead.");
        }

        var now = DateTimeOffset.UtcNow;
        await MockExamLedger.ReleaseReservedAsync(db, sitting.Id, null, "cancelled by candidate before start", now, ct);
        sitting.State = MockExamSittingStates.Cancelled;
        sitting.ClosedAt = now;
        sitting.UpdatedAt = now;
        AddEvent(sitting.Id, "cancelled_before_start", "info", userId);
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return new { cancelled = true };
    }

    public async Task<object> RecordEquipmentCheckAsync(string userId, string sittingId, MockExamEquipmentRequest request, CancellationToken ct)
    {
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        if (sitting.State != MockExamSittingStates.Selected)
        {
            throw ApiException.Conflict("mock_exam_equipment_locked", "The equipment check is done before the exam starts.");
        }

        var passed = request.AudioPlayed && request.HeadphonesConfirmed && request.ScreenSizeOk && request.ConnectionOk
            && (sitting.SpeakingRoute != MockExamRoutes.SpeakingVirtual || request.MicrophoneWorking);
        var now = DateTimeOffset.UtcNow;
        AddEvent(sitting.Id, passed ? "equipment_check_passed" : "equipment_check_failed", passed ? "info" : "warning", userId, request);
        if (passed)
        {
            sitting.EquipmentCheckedAt = now;
            sitting.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        if (!passed)
        {
            throw ApiException.Validation("mock_exam_equipment_failed",
                "The equipment check did not pass. Use a computer with headphones, a working microphone and a stable connection, then try again.");
        }
        return new { passed = true, checkedAt = now };
    }

    /// <summary>
    /// The first timed start (brief sections 03-04): binds the hidden Listening/Reading mock attempt and consumes the
    /// reserved entitlements, exactly once.
    /// </summary>
    public async Task<object> StartAsync(string userId, string sittingId, CancellationToken ct)
    {
        await using var tx = await MockExamLedger.BeginUserLockAsync(db, userId, ct);
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        if (sitting.State != MockExamSittingStates.Selected)
        {
            if (sitting.State == MockExamSittingStates.InProgress) return await SittingViewAsync(sitting, true, ct);
            throw ApiException.Conflict("mock_exam_not_startable", "This Mock cannot be started.");
        }

        var now = DateTimeOffset.UtcNow;
        if (sitting.EquipmentCheckedAt is null || now - sitting.EquipmentCheckedAt > TimeSpan.FromHours(2))
        {
            throw ApiException.Validation("mock_exam_equipment_required", "Run the equipment check (within the last 2 hours) before you start.");
        }
        if (sitting.StartBy is { } startBy && now > startBy)
        {
            throw ApiException.Conflict("mock_exam_start_window_passed", "The time to start this Mock has passed.");
        }

        var booking = await db.MockExamBookings.AsNoTracking()
            .FirstOrDefaultAsync(b => b.SittingId == sitting.Id && b.Status == MockExamBookingStatuses.Confirmed, ct);
        if (booking is not null && now.AddMinutes(LrwMaxMinutes + Tunables.MockExamsMentorLeadMinutes.Value) > booking.StartUtc)
        {
            throw ApiException.Conflict("mock_exam_start_overlaps_speaking",
                "Your Speaking appointment is too soon to sit Listening, Reading and Writing first. Reschedule the appointment or start earlier another day.");
        }

        var set = await db.MockExamSets.AsNoTracking().FirstAsync(s => s.Id == sitting.SetId, ct);
        var manifest = MockExamContentService.ManifestOf(set);
        var fingerprint = await MockExamContentService.FingerprintAsync(db, manifest, ct);
        if (set.Status != MockExamSetStatuses.Published
            || !string.Equals(fingerprint, MockExamContentService.StoredFingerprint(set), StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(set.MockBundleId))
        {
            // The assigned paper changed or was withdrawn before the candidate saw it: give a different unseen paper.
            var replacement = await MockExamContentService.PickUnseenSetAsync(db, userId, sitting.Profession, ct);
            if (replacement is null || replacement.Value.Set.Id == set.Id)
            {
                AddEvent(sitting.Id, "assigned_set_unavailable", "error", userId, new { set.Code, set.Version });
                await db.SaveChangesAsync(ct);
                throw ApiException.Conflict("mock_exam_paper_unavailable", "Your Mock paper is being updated. Please try again later or contact support.");
            }
            set = replacement.Value.Set;
            sitting.SetId = set.Id;
            sitting.SetCode = set.Code;
            sitting.SetVersion = set.Version;
            sitting.WritingScenarioId = replacement.Value.Form.WritingScenarioId;
            sitting.SpeakingMockSetId = replacement.Value.Form.SpeakingMockSetId;
            foreach (var sec in await db.MockExamSections.Where(x => x.SittingId == sitting.Id).ToListAsync(ct))
            {
                if (sec.Component == MockExamComponents.Listening) sec.ContentPaperId = set.ListeningPaperId;
                if (sec.Component == MockExamComponents.Reading) sec.ContentPaperId = set.ReadingPaperId;
            }
            AddEvent(sitting.Id, "set_reassigned_before_start", "warning", userId, new { set.Code, set.Version });
        }

        var bundleSections = await db.MockBundleSections.AsNoTracking()
            .Where(b => b.MockBundleId == set.MockBundleId)
            .ToListAsync(ct);
        var attempt = new MockAttempt
        {
            Id = "mock-attempt-" + Guid.NewGuid().ToString("N"),
            UserId = userId,
            MockBundleId = set.MockBundleId,
            MockType = MockExamContentService.BundleMockType,
            Mode = "exam",
            Profession = MockExamLedger.Fit(sitting.Profession, 32),
            ReviewSelection = "none",
            StrictTimer = true,
            DeliveryMode = MockDeliveryModes.Computer,
            Strictness = MockStrictness.Exam,
            ConfigJson = JsonSerializer.Serialize(new { examCentre = true, sittingId = sitting.Id, reference = sitting.Reference }),
            State = AttemptState.InProgress,
            StartedAt = now,
        };
        db.MockAttempts.Add(attempt);
        var sections = await db.MockExamSections.Where(x => x.SittingId == sitting.Id).ToListAsync(ct);
        foreach (var bundleSection in bundleSections)
        {
            var sectionAttempt = new MockSectionAttempt
            {
                Id = $"mock-section-{Guid.NewGuid():N}",
                MockAttemptId = attempt.Id,
                MockBundleSectionId = bundleSection.Id,
                SubtestCode = bundleSection.SubtestCode,
                ContentPaperId = bundleSection.ContentPaperId,
                State = AttemptState.NotStarted,
                LaunchRoute = "/mock-exams",
            };
            db.MockSectionAttempts.Add(sectionAttempt);
            var mine = sections.FirstOrDefault(s => s.Component == bundleSection.SubtestCode);
            if (mine is not null) mine.MockSectionAttemptId = sectionAttempt.Id;
        }

        await MockExamLedger.ConsumeAsync(db, sitting.Id, now, ct);
        sitting.MockAttemptId = attempt.Id;
        sitting.State = MockExamSittingStates.InProgress;
        sitting.StartedAt = now;
        sitting.UpdatedAt = now;
        AddEvent(sitting.Id, "timed_exam_started", "info", userId, new { set = $"{set.Code} v{set.Version}" });
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return await SittingViewAsync(sitting, true, ct);
    }

    /// <summary>Opens Listening or Reading in the existing exam player, bound to this sitting (strict order, one attempt).</summary>
    public async Task<object> LaunchObjectiveAsync(string userId, string sittingId, string component, CancellationToken ct)
    {
        component = (component ?? string.Empty).Trim().ToLowerInvariant();
        if (component is not (MockExamComponents.Listening or MockExamComponents.Reading))
        {
            throw ApiException.Validation("mock_exam_component", "Unknown component.");
        }

        await SyncSittingAsync(sittingId, ct);
        var sitting = await OwnedSittingAsync(userId, sittingId, ct);
        if (sitting.State != MockExamSittingStates.InProgress || string.IsNullOrWhiteSpace(sitting.MockAttemptId))
        {
            throw ApiException.Conflict("mock_exam_not_in_progress", "Start the Mock first.");
        }

        var section = await db.MockExamSections.FirstAsync(s => s.SittingId == sitting.Id && s.Component == component, ct);
        if (section.State is not (MockExamSectionStates.Ready or MockExamSectionStates.InProgress))
        {
            throw ApiException.Conflict("mock_exam_section_not_open",
                section.State == MockExamSectionStates.Locked ? "Finish the previous part first." : "This part is already finished.");
        }
        if (string.IsNullOrWhiteSpace(section.MockSectionAttemptId))
        {
            throw ApiException.Conflict("mock_exam_section_unbound", "This part is not ready. Please contact support.");
        }

        await mockService.StartMockSectionAsync(userId, sitting.MockAttemptId, section.MockSectionAttemptId,
            new MockSectionStartRequest(new Dictionary<string, object?> { ["preflight"] = "passed" }), ct);
        var now = DateTimeOffset.UtcNow;
        if (section.State == MockExamSectionStates.Ready)
        {
            section.State = MockExamSectionStates.InProgress;
            section.StartedAt = now;
            section.UpdatedAt = now;
            AddEvent(sitting.Id, component + "_started", "info", userId);
        }
        await db.SaveChangesAsync(ct);

        var mockSection = await db.MockSectionAttempts.AsNoTracking().FirstAsync(s => s.Id == section.MockSectionAttemptId, ct);
        var query = $"mockAttemptId={Uri.EscapeDataString(sitting.MockAttemptId)}&mockSectionId={Uri.EscapeDataString(mockSection.Id)}";
        if (!string.IsNullOrWhiteSpace(mockSection.ContentAttemptId)) query += $"&attemptId={Uri.EscapeDataString(mockSection.ContentAttemptId)}";
        query += $"&paperId={Uri.EscapeDataString(mockSection.ContentPaperId)}&mockMode=exam&strictness={MockStrictness.Exam}&deliveryMode={MockDeliveryModes.Computer}&strictTimer=true";
        query += $"&examCentre=1&sittingId={Uri.EscapeDataString(sitting.Id)}";
        var route = component == MockExamComponents.Listening
            ? $"/listening/paper/{Uri.EscapeDataString(mockSection.ContentPaperId)}?{query}"
            : $"/reading/paper/{Uri.EscapeDataString(mockSection.ContentPaperId)}?{query}";
        return new { launchRoute = route };
    }

    // ── Sync (called by reads and by the worker) ─────────────────────────────────────────────────────────────────

    /// <summary>Advances one sitting from the authoritative engines. Safe to call repeatedly; never invents a score.</summary>
    public async Task SyncSittingAsync(string sittingId, CancellationToken ct)
    {
        var sitting = await db.MockExamSittings.FirstOrDefaultAsync(s => s.Id == sittingId, ct);
        if (sitting is null || !MockExamSittingStates.Active.Contains(sitting.State)) return;
        var sections = await SectionsAsync(sitting.Id, ct);
        var now = DateTimeOffset.UtcNow;

        if (sitting.State == MockExamSittingStates.Selected)
        {
            if (sitting.StartBy is { } startBy && now > startBy)
            {
                await MockExamLedger.ReleaseReservedAsync(db, sitting.Id, null, "start window passed", now, ct);
                sitting.State = MockExamSittingStates.Cancelled;
                sitting.ClosedAt = now;
                sitting.UpdatedAt = now;
                AddEvent(sitting.Id, "start_window_passed", "warning", null);
                await db.SaveChangesAsync(ct);
            }
            return;
        }

        foreach (var section in sections.Where(s => s.Component is MockExamComponents.Listening or MockExamComponents.Reading))
        {
            if (section.State == MockExamSectionStates.InProgress) await SyncObjectiveAsync(sitting, section, now, ct);
        }

        UnlockNext(sections, now);
        var writing = sections.First(s => s.Component == MockExamComponents.Writing);
        if (writing.State == MockExamSectionStates.InProgress && writing.DeadlineAt is { } deadline
            && now > deadline.AddSeconds(Tunables.MockExamsSubmitGraceSeconds.Value))
        {
            await SubmitWritingCoreAsync(sitting, writing, writing.ResponseText ?? string.Empty, "timer_expired_server", now, ct);
        }
        if (writing.State == MockExamSectionStates.Assessing && writing.Route == MockExamRoutes.WritingStandard)
        {
            await SyncStandardWritingAsync(sitting, writing, now, ct);
        }

        var speaking = sections.First(s => s.Component == MockExamComponents.Speaking);
        if (speaking.Route == MockExamRoutes.SpeakingVirtual && speaking.State is MockExamSectionStates.InProgress or MockExamSectionStates.Assessing)
        {
            await SyncVirtualSpeakingAsync(sitting, speaking, now, ct);
        }

        UnlockNext(sections, now);
        await db.SaveChangesAsync(ct);
        await TryCompleteSittingAsync(sitting, sections, now, ct);
    }

    private static bool Resolved(MockExamSection s)
        => s.State is MockExamSectionStates.Scored or MockExamSectionStates.NotCompleted or MockExamSectionStates.Forfeited;

    private static bool Submitted(MockExamSection s)
        => Resolved(s) || s.State == MockExamSectionStates.Assessing;

    private void UnlockNext(List<MockExamSection> sections, DateTimeOffset now)
    {
        for (var i = 1; i < sections.Count; i++)
        {
            var previous = sections[i - 1];
            var current = sections[i];
            if (current.State == MockExamSectionStates.Locked && Submitted(previous))
            {
                current.State = MockExamSectionStates.Ready;
                current.UpdatedAt = now;
            }
        }
    }

    private async Task SyncObjectiveAsync(MockExamSitting sitting, MockExamSection section, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(section.MockSectionAttemptId)) return;
        var mockSection = await db.MockSectionAttempts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == section.MockSectionAttemptId, ct);
        if (mockSection is null) return;
        var contentAttemptId = mockSection.ContentAttemptId;
        section.ContentAttemptId = contentAttemptId;

        if (string.IsNullOrWhiteSpace(contentAttemptId))
        {
            var limit = section.Component == MockExamComponents.Listening ? MockExamContentService.ListeningMinutes : MockExamContentService.ReadingMinutes;
            if (section.StartedAt is { } started && now > started.AddMinutes(limit + 10))
            {
                section.State = MockExamSectionStates.NotCompleted;
                section.FailureReason = "The section was opened but no answers were ever recorded.";
                section.UpdatedAt = now;
                AddEvent(sitting.Id, section.Component + "_no_attempt", "error", null);
            }
            return;
        }

        int? raw = null;
        int? scaled = null;
        var rawMax = 42;
        string? scoringVersion = null;
        DateTimeOffset? submittedAt = null;
        var finished = false;
        if (section.Component == MockExamComponents.Reading)
        {
            var a = await db.ReadingAttempts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == contentAttemptId, ct);
            if (a is null) return;
            section.DeadlineAt = a.DeadlineAt;
            finished = a.Status is ReadingAttemptStatus.Submitted or ReadingAttemptStatus.Expired;
            raw = a.RawScore;
            scaled = a.ScaledScore;
            scoringVersion = a.ScoreConversionTableVersionKey;
            submittedAt = a.SubmittedAt;
            if (a.Status == ReadingAttemptStatus.Abandoned) finished = true;
        }
        else
        {
            var a = await db.ListeningAttempts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == contentAttemptId, ct);
            if (a is null) return;
            section.DeadlineAt = a.DeadlineAt;
            finished = a.Status is ListeningAttemptStatus.Submitted or ListeningAttemptStatus.Expired or ListeningAttemptStatus.Abandoned;
            raw = a.RawScore;
            scaled = a.ScaledScore;
            rawMax = a.MaxRawScore > 0 ? a.MaxRawScore : 42;
            scoringVersion = a.ScoreConversionTableVersionKey;
            submittedAt = a.SubmittedAt;
        }

        if (!finished) return;
        if (raw is null)
        {
            if (section.FailureReason is null)
            {
                section.FailureReason = "Submitted; waiting for the score from the marking engine.";
                AddEvent(sitting.Id, section.Component + "_score_pending", "warning", null, new { contentAttemptId });
            }
            return;
        }

        var exactScaled = scaled ?? OetScoring.OetRawToScaled(raw.Value);
        section.RawScore = raw;
        section.RawMax = rawMax;
        section.ScaledScore = OetScoring.OetReportedScaledScore(exactScaled);
        section.Grade = OetScoring.OetReportedGradeLetter(exactScaled);
        section.ScoreSource = "engine";
        section.ScoringVersion = MockExamLedger.Fit(scoringVersion ?? "oet-scoring.30-of-42-is-350", 64);
        section.SubmittedAt = submittedAt ?? now;
        section.ScoredAt = now;
        section.FailureReason = null;
        section.State = MockExamSectionStates.Scored;
        section.UpdatedAt = now;
        AddEvent(sitting.Id, section.Component + "_scored", "info", null, new { raw, section.ScaledScore });

        if (mockSection.State is not (AttemptState.Completed or AttemptState.Abandoned) && !string.IsNullOrWhiteSpace(sitting.MockAttemptId))
        {
            try
            {
                await mockService.CompleteMockSectionAsync(sitting.UserId, sitting.MockAttemptId, mockSection.Id,
                    new MockSectionCompleteRequest(contentAttemptId, null, null, null, null, new Dictionary<string, object?> { ["source"] = "mock_exam_centre" }), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The Centre's own section row is authoritative; the hidden mock attempt row is bookkeeping only.
                logger.LogWarning(ex, "Mock Exam Centre could not close mock section {SectionId}.", mockSection.Id);
            }
        }
    }
}
