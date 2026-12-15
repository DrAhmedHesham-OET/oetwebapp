using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Writing;

public sealed record WritingOnboardingState(
    string UserId,
    string CurrentStage,
    bool HasProfile,
    bool DiagnosticCompleted,
    bool ProfileSubStepProfession,
    bool ProfileSubStepGoals,
    bool ProfileSubStepFocus,
    bool ProfileSubStepConfirm,
    int CompletionPercent);

public sealed record WritingOnboardingProfile(
    string Profession,
    string? SubDiscipline,
    int? YearsExperience,
    string TargetBand,
    DateTimeOffset? ExamDate,
    int DaysPerWeek,
    int MinutesPerDay,
    string TargetCountry,
    IReadOnlyList<string> LetterTypeFocus,
    bool OptInCommunity,
    bool OptInLeaderboard,
    bool OptInDataForTraining,
    WritingAccommodationProfileDto? Accommodations);

public sealed record WritingBudgetAssessment(
    int MinutesAvailablePerDay,
    int RecommendedMinutesPerDay,
    int DaysPerWeek,
    int? WeeksToExam,
    int TotalMinutes,
    IReadOnlyList<string> ConflictsWithOtherModules,
    string? Warning);

public interface IWritingOnboardingService
{
    Task<WritingOnboardingState> GetStateAsync(string userId, CancellationToken ct);
    Task<WritingOnboardingState> SaveProfileAsync(string userId, WritingOnboardingProfile profile, CancellationToken ct);
    Task<WritingBudgetAssessment> AssessBudgetAsync(string userId, CancellationToken ct);
    Task<bool> CanProceedToDiagnosticAsync(string userId, CancellationToken ct);

    // V2 endpoint contract adapters (WritingV2Contracts shapes)
    Task<WritingProfileResponseV2> GetProfileAsync(string userId, CancellationToken ct);
    Task<WritingProfileResponseV2> SaveProfileAsync(string userId, WritingProfileUpdateRequest request, CancellationToken ct);
    Task<WritingBudgetAssessmentResponse> GetBudgetResponseAsync(string userId, CancellationToken ct);
    Task<WritingProfileResponseV2> CompleteOnboardingAsync(string userId, CancellationToken ct);
}

public sealed class WritingOnboardingService(
    LearnerDbContext db,
    TimeProvider clock,
    IWritingSubmissionEvaluationPipeline pipeline,
    IWritingPathwayServiceV2 pathwayService,
    ILogger<WritingOnboardingService> logger,
    IWritingAttemptEventService? attemptEvents = null)
    : IWritingOnboardingService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<WritingOnboardingState> GetStateAsync(string userId, CancellationToken ct)
    {
        var profile = await db.LearnerWritingProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        var diagnosticDone = profile is not null && await DiagnosticCompletedAsync(userId, ct);
        return BuildState(userId, profile, diagnosticDone);
    }

    public async Task<WritingOnboardingState> SaveProfileAsync(string userId, WritingOnboardingProfile profile, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = clock.GetUtcNow();
        var entity = await db.LearnerWritingProfiles.FirstOrDefaultAsync(p => p.UserId == userId, ct);
        if (entity is null)
        {
            entity = new LearnerWritingProfile
            {
                Id = Guid.NewGuid(),
                UserId = userId,
            };
            db.LearnerWritingProfiles.Add(entity);
        }

        entity.Profession = NormalizeProfession(profile.Profession);
        entity.SubDiscipline = string.IsNullOrWhiteSpace(profile.SubDiscipline) ? null : profile.SubDiscipline.Trim();
        entity.YearsExperience = profile.YearsExperience is null ? null : Math.Clamp(profile.YearsExperience.Value, 0, 70);
        entity.TargetBand = NormalizeTargetBand(profile.TargetBand);
        entity.ExamDate = profile.ExamDate;
        entity.DaysPerWeek = Math.Clamp(profile.DaysPerWeek, 1, 7);
        entity.MinutesPerDay = Math.Clamp(profile.MinutesPerDay, 15, 180);
        entity.TargetCountry = NormalizeCountry(profile.TargetCountry);
        entity.LetterTypeFocusJson = JsonSerializer.Serialize(NormalizeLetterTypes(profile.LetterTypeFocus), JsonOptions);
        entity.OptInCommunity = profile.OptInCommunity;
        entity.OptInLeaderboard = profile.OptInLeaderboard;
        entity.OptInDataForTraining = profile.OptInDataForTraining;
        entity.AccommodationProfileJson = profile.Accommodations is null
            ? "{}"
            : JsonSerializer.Serialize(profile.Accommodations, JsonOptions);
        if (entity.OnboardingCompletedAt is null && IsProfileComplete(entity))
        {
            entity.OnboardingCompletedAt = now;
            entity.CurrentStage = "foundation";
        }
        entity.UpdatedAt = now;

        await db.SaveChangesAsync(ct);
        var diagnosticDone = await DiagnosticCompletedAsync(userId, ct);
        return BuildState(userId, entity, diagnosticDone);
    }

    public async Task<WritingBudgetAssessment> AssessBudgetAsync(string userId, CancellationToken ct)
    {
        var profile = await db.LearnerWritingProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        var minutesPerDay = profile?.MinutesPerDay ?? 45;
        var daysPerWeek = profile?.DaysPerWeek ?? 5;
        var weeksToExam = WeeksRemaining(profile?.ExamDate, clock.GetUtcNow());
        var totalMinutes = (weeksToExam ?? 10) * daysPerWeek * minutesPerDay;

        var conflicts = new List<string>();
        try
        {
            var todayUtc = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var studyPlanMinutesToday = await db.StudyPlanItems.AsNoTracking()
                .Where(i => i.DueDate == todayUtc)
                .SumAsync(i => (int?)i.DurationMinutes ?? 0, ct);
            if (studyPlanMinutesToday + minutesPerDay > 240)
            {
                conflicts.Add("study_plan_overlap");
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Writing budget assess: study plan integration unavailable.");
        }

        var recommended = (weeksToExam, minutesPerDay) switch
        {
            (<= 4, < 60) => 60,
            (<= 8, < 45) => 45,
            _ => minutesPerDay,
        };

        string? warning = null;
        if (recommended > minutesPerDay)
        {
            warning = $"Recommended at least {recommended} minutes per day to reach your target band before the exam.";
        }

        return new WritingBudgetAssessment(
            MinutesAvailablePerDay: minutesPerDay,
            RecommendedMinutesPerDay: recommended,
            DaysPerWeek: daysPerWeek,
            WeeksToExam: weeksToExam,
            TotalMinutes: totalMinutes,
            ConflictsWithOtherModules: conflicts,
            Warning: warning);
    }

    public async Task<bool> CanProceedToDiagnosticAsync(string userId, CancellationToken ct)
    {
        var profile = await db.LearnerWritingProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        return profile is not null && IsProfileComplete(profile);
    }

    private static WritingOnboardingState BuildState(string userId, LearnerWritingProfile? profile, bool diagnosticDone)
    {
        if (profile is null)
        {
            return new WritingOnboardingState(userId, "onboarding", false, false, false, false, false, false, 0);
        }

        var professionDone = !string.IsNullOrWhiteSpace(profile.Profession);
        var goalsDone = !string.IsNullOrWhiteSpace(profile.TargetBand) && profile.DaysPerWeek > 0 && profile.MinutesPerDay > 0;
        var focusDone = !string.Equals(profile.LetterTypeFocusJson, "[]", StringComparison.Ordinal);
        var confirmDone = profile.OnboardingCompletedAt is not null;
        var completion = 100 * (
            (professionDone ? 1 : 0)
            + (goalsDone ? 1 : 0)
            + (focusDone ? 1 : 0)
            + (confirmDone ? 1 : 0)) / 4;

        var stage = profile.CurrentStage;
        if (string.IsNullOrWhiteSpace(stage))
        {
            stage = confirmDone ? "foundation" : "onboarding";
        }
        return new WritingOnboardingState(userId, stage, true, diagnosticDone,
            professionDone, goalsDone, focusDone, confirmDone, completion);
    }

    private async Task<bool> DiagnosticCompletedAsync(string userId, CancellationToken ct)
    {
        return await db.WritingSubmissions.AsNoTracking()
            .AnyAsync(s => s.UserId == userId && s.Mode == "diagnostic" && s.Status == "graded", ct);
    }

    private static bool IsProfileComplete(LearnerWritingProfile profile)
        => !string.IsNullOrWhiteSpace(profile.Profession)
           && !string.IsNullOrWhiteSpace(profile.TargetBand)
           && profile.DaysPerWeek > 0
           && profile.MinutesPerDay > 0
           && !string.Equals(profile.LetterTypeFocusJson, "[]", StringComparison.Ordinal);

    private static int? WeeksRemaining(DateTimeOffset? examDate, DateTimeOffset now)
    {
        if (examDate is null) return null;
        var diff = (examDate.Value - now).TotalDays / 7.0;
        return Math.Max(0, (int)Math.Ceiling(diff));
    }

    private static string NormalizeProfession(string value)
    {
        var v = (value ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_');
        return v switch
        {
            "medicine" or "pharmacy" or "nursing" or "other" => v,
            _ => "medicine",
        };
    }

    private static string NormalizeTargetBand(string value)
        => (value ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "A" => "A",
            "C+" => "C+",
            "C" => "C",
            // OET has no "B+" grade; a legacy "B+" (and anything unknown) is "B".
            _ => "B",
        };

    private static string NormalizeCountry(string value)
        => string.IsNullOrWhiteSpace(value) ? "GB" : value.Trim().ToUpperInvariant();

    private static List<string> NormalizeLetterTypes(IReadOnlyList<string>? focus)
    {
        // Catalogue taxonomy gate (see WritingLetterTypeTaxonomy): retired
        // Response (LT-RP) is rejected; Other Letters (LT-OT) is accepted.
        var allowed = new HashSet<string>(
            WritingLetterTypeTaxonomy.ValidCatalogueLetterTypes,
            StringComparer.OrdinalIgnoreCase);
        return (focus ?? Array.Empty<string>())
            .Select(v => v.Trim().ToUpperInvariant())
            .Where(allowed.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToList();
    }

    // V2 endpoint adapters — translate to/from WritingV2Contracts shapes.

    public async Task<WritingProfileResponseV2> GetProfileAsync(string userId, CancellationToken ct)
    {
        var profile = await db.LearnerWritingProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, ct);
        var diagnosticDone = profile is not null && await DiagnosticCompletedAsync(userId, ct);
        return BuildProfileResponse(userId, profile, diagnosticDone);
    }

    public async Task<WritingProfileResponseV2> SaveProfileAsync(string userId, WritingProfileUpdateRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        DateTimeOffset? examDate = null;
        if (!string.IsNullOrWhiteSpace(request.ExamDate)
            && DateTimeOffset.TryParse(request.ExamDate, out var parsed))
        {
            examDate = parsed;
        }
        var profile = new WritingOnboardingProfile(
            Profession: request.Profession,
            SubDiscipline: request.SubDiscipline,
            YearsExperience: request.YearsExperience,
            TargetBand: request.TargetBand,
            ExamDate: examDate,
            DaysPerWeek: request.DaysPerWeek,
            MinutesPerDay: request.MinutesPerDay,
            TargetCountry: string.IsNullOrWhiteSpace(request.TargetCountry) ? "GB" : request.TargetCountry,
            LetterTypeFocus: request.LetterTypeFocus ?? Array.Empty<string>(),
            OptInCommunity: request.OptInCommunity ?? false,
            OptInLeaderboard: request.OptInLeaderboard ?? false,
            OptInDataForTraining: request.OptInDataForTraining ?? false,
            Accommodations: null);
        await SaveProfileAsync(userId, profile, ct);
        return await GetProfileAsync(userId, ct);
    }

    public async Task<WritingBudgetAssessmentResponse> GetBudgetResponseAsync(string userId, CancellationToken ct)
    {
        var legacy = await AssessBudgetAsync(userId, ct);
        var min = Math.Max(15, legacy.MinutesAvailablePerDay - 15);
        var max = Math.Min(180, legacy.RecommendedMinutesPerDay + 30);
        return new WritingBudgetAssessmentResponse(
            MinutesAvailablePerDay: legacy.MinutesAvailablePerDay,
            MinutesPerDayMin: min,
            MinutesPerDayMax: max,
            DaysPerWeek: legacy.DaysPerWeek,
            WeeksToExam: legacy.WeeksToExam,
            TotalMinutes: legacy.TotalMinutes,
            ConflictsWithOtherModules: legacy.ConflictsWithOtherModules);
    }

    public async Task<WritingProfileResponseV2> CompleteOnboardingAsync(string userId, CancellationToken ct)
    {
        var profile = await db.LearnerWritingProfiles.FirstOrDefaultAsync(p => p.UserId == userId, ct)
            ?? throw ApiException.NotFound("writing_profile_missing", "Complete Writing onboarding first.");
        if (profile.OnboardingCompletedAt is null)
        {
            profile.OnboardingCompletedAt = clock.GetUtcNow();
            profile.CurrentStage = "foundation";
            profile.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }
        return await GetProfileAsync(userId, ct);
    }

    private WritingProfileResponseV2 BuildProfileResponse(string userId, LearnerWritingProfile? profile, bool diagnosticDone)
    {
        if (profile is null)
        {
            return new WritingProfileResponseV2(
                UserId: userId,
                CurrentStage: "onboarding",
                Profession: string.Empty,
                SubDiscipline: null,
                YearsExperience: null,
                TargetBand: "B",
                ExamDate: null,
                DaysPerWeek: 5,
                MinutesPerDay: 45,
                TargetCountry: "GB",
                LetterTypeFocus: Array.Empty<string>(),
                ReadinessScore: null,
                PredictedScore: null,
                OnboardingCompletedAt: null,
                PathwayGeneratedAt: null,
                WeeksRemaining: null,
                DiagnosticCompleted: false,
                OptInCommunity: false,
                OptInLeaderboard: false,
                OptInDataForTraining: false,
                AccommodationProfile: null,
                CanonVersionPinned: null);
        }

        var focus = DeserializeStringList(profile.LetterTypeFocusJson);
        WritingAccommodationProfileDto? accommodations = null;
        if (!string.IsNullOrWhiteSpace(profile.AccommodationProfileJson) && profile.AccommodationProfileJson != "{}")
        {
            try
            {
                accommodations = JsonSerializer.Deserialize<WritingAccommodationProfileDto>(profile.AccommodationProfileJson, JsonOptions);
            }
            catch (JsonException)
            {
                accommodations = null;
            }
        }
        int? weeksRemaining = profile.ExamDate is null ? null : Math.Max(0, (int)Math.Ceiling((profile.ExamDate.Value - clock.GetUtcNow()).TotalDays / 7.0));
        return new WritingProfileResponseV2(
            UserId: userId,
            CurrentStage: string.IsNullOrWhiteSpace(profile.CurrentStage) ? "onboarding" : profile.CurrentStage,
            Profession: profile.Profession,
            SubDiscipline: profile.SubDiscipline,
            YearsExperience: profile.YearsExperience,
            TargetBand: profile.TargetBand,
            ExamDate: profile.ExamDate?.ToString("O"),
            DaysPerWeek: profile.DaysPerWeek,
            MinutesPerDay: profile.MinutesPerDay,
            TargetCountry: profile.TargetCountry,
            LetterTypeFocus: focus,
            ReadinessScore: profile.CurrentReadinessScore,
            PredictedScore: profile.PredictedScore,
            OnboardingCompletedAt: profile.OnboardingCompletedAt,
            PathwayGeneratedAt: profile.PathwayGeneratedAt,
            WeeksRemaining: weeksRemaining,
            DiagnosticCompleted: diagnosticDone,
            OptInCommunity: profile.OptInCommunity,
            OptInLeaderboard: profile.OptInLeaderboard,
            OptInDataForTraining: profile.OptInDataForTraining,
            AccommodationProfile: accommodations,
            CanonVersionPinned: profile.CanonVersionPinned);
    }

    private static List<string> DeserializeStringList(string json)
    {
        try { return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? new(); }
        catch (JsonException) { return new(); }
    }

    // One submission mapper (WritingV2ResponseMapper) so every surface gets the recovery fields.
    private static WritingSubmissionResponse ToSubmissionResponse(WritingSubmission s)
        => WritingV2ResponseMapper.ToSubmissionResponse(s);

}
