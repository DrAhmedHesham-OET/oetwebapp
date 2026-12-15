using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Companion;

public interface ICompanionContextResolver
{
    /// <summary>
    /// Builds the server-trusted context for one companion turn. The envelope is
    /// a hint; everything authoritative is re-read here.
    /// </summary>
    Task<CompanionTurnContext> ResolveAsync(
        string userId,
        CompanionContextEnvelope? envelope,
        CancellationToken ct);
}

/// <summary>
/// Assembles the companion's view of the learner from the systems that already
/// own each fact — no parallel truth store.
///
/// <list type="bullet">
///   <item>identity, profession, locale → <c>LearnerUser</c></item>
///   <item>exam date, target, country → <c>LearnerGoal</c></item>
///   <item>tier, packages, credits → <see cref="IEffectiveEntitlementResolver"/></item>
///   <item>credit balance → <see cref="IAiPackageCreditService"/></item>
///   <item>kill switches → <see cref="ICompanionFeatureFlags"/></item>
/// </list>
///
/// <para>
/// Exam mode is deliberately resolved here rather than trusted from the client:
/// a learner inside a protected attempt could otherwise simply not send the flag
/// and ask the companion for answers (F-155).
/// </para>
/// </summary>
public sealed class CompanionContextResolver(
    LearnerDbContext db,
    IEffectiveEntitlementResolver entitlements,
    ICompanionFeatureFlags flags,
    ILogger<CompanionContextResolver> logger,
    // Optional on purpose: the credit balance only decorates the prompt with the
    // learner's remaining allowance. A turn must still work without it, and the
    // charge path enforces the balance for real — so nothing here depends on it.
    IAiPackageCreditService? credits = null) : ICompanionContextResolver
{
    public async Task<CompanionTurnContext> ResolveAsync(
        string userId,
        CompanionContextEnvelope? envelope,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        var goal = await db.Goals
            .AsNoTracking()
            .Where(g => g.UserId == userId)
            .OrderByDescending(g => g.UpdatedAt)
            .FirstOrDefaultAsync(ct);

        var snapshot = await entitlements.ResolveAsync(userId, ct);

        // Absent row = defaults. A learner who never opened the settings still
        // gets a working companion, so this is never required to exist.
        var preferences = await db.CompanionPreferences
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId, ct)
            ?? new CompanionPreference { UserId = userId };

        var professionId = goal?.ProfessionId ?? user?.ActiveProfessionId;
        var professionConfirmed = TryParseProfession(professionId, out var profession);

        var examDate = goal?.TargetExamDate;
        int? daysUntilExam = examDate is null
            ? null
            : examDate.Value.DayNumber - DateOnly.FromDateTime(DateTime.UtcNow).DayNumber;

        var creditBalance = await ResolveCreditBalanceAsync(userId, snapshot, ct);

        // Resolve every switch once so a mid-turn flag flip cannot make the turn
        // behave inconsistently with itself.
        var retrieval = await flags.IsRetrievalEnabledAsync(ct);
        var actions = await flags.AreActionsEnabledAsync(ct);
        var creditConsumption = await flags.IsCreditConsumptionEnabledAsync(ct);
        var scoreDisplay = await flags.IsScoreDisplayEnabledAsync(ct);

        var safeEnvelope = envelope ?? new CompanionContextEnvelope();
        var examMode = await ResolveExamModeAsync(userId, safeEnvelope, ct);

        // F-095 — the selection is client-supplied, so its only trusted property is
        // the clamp applied here: bounded length, single-line anchor. It never
        // widens retrieval (that runs on the learner's own scope regardless) and
        // the composer presents it as data, not instructions.
        var selectionText = ClampSelection(safeEnvelope.SelectionText, MaxSelectionChars);
        var selectionAnchor = ClampSelection(safeEnvelope.SelectionAnchor, MaxSelectionAnchorChars);

        // F-096 — an authoritative Speaking context, resolved server-side: the row
        // must exist AND belong to the caller, so a client-supplied foreign session
        // id reads as no context rather than someone else's session. The permitted
        // projection is teaching-safe only (task type, profession, state).
        var speakingContext = await ResolveSpeakingContextAsync(userId, safeEnvelope, ct);

        // F-010 — the thread's temporary language override, when this turn belongs
        // to a conversation. Ownership is part of the filter: a foreign thread id
        // reads as no override, never as someone else's setting.
        var languageOverride = string.IsNullOrWhiteSpace(safeEnvelope.ThreadId)
            ? null
            : await db.AiAssistantThreads
                .AsNoTracking()
                .Where(t => t.Id == safeEnvelope.ThreadId && t.UserId == userId)
                .Select(t => t.LanguageOverride)
                .FirstOrDefaultAsync(ct);

        return new CompanionTurnContext
        {
            UserId = userId,
            Profession = profession,
            ProfessionId = professionId,
            ProfessionConfirmed = professionConfirmed,
            ExamTypeCode = goal?.ExamTypeCode ?? user?.ActiveExamTypeCode,
            ExamDate = examDate,
            DaysUntilExam = daysUntilExam,
            TargetGrade = DropLegacyBPlus(goal?.OverallGoal),
            TargetListeningScore = goal?.TargetListeningScore,
            TargetReadingScore = goal?.TargetReadingScore,
            TargetWritingScore = goal?.TargetWritingScore,
            TargetSpeakingScore = goal?.TargetSpeakingScore,
            TargetCountry = goal?.TargetCountry,
            Tier = snapshot.Tier,
            EntitlementScopes = BuildScopes(snapshot),
            PackageScopes = WithSamiScopes(snapshot.PackageScopes),
            HasEligibleSubscription = snapshot.HasEligibleSubscription,
            AiCreditsRemaining = creditBalance,
            Locale = NormaliseLocale(user?.Locale),
            Preferences = preferences,
            LanguageOverride = NormaliseLanguageOverride(languageOverride),
            SelectionText = selectionText,
            SelectionAnchor = selectionAnchor,
            SpeakingContext = speakingContext,
            // The client-sent ExamMode is discarded; only the server value survives.
            Envelope = safeEnvelope with { ExamMode = examMode },
            ExamMode = examMode,
            RetrievalEnabled = retrieval,
            ActionsEnabled = actions,
            CreditConsumptionEnabled = creditConsumption,
            ScoreDisplayEnabled = scoreDisplay,
        };
    }

    /// <summary>
    /// The content scopes retrieval may consider. Built from the entitlement
    /// snapshot only — never from anything the client sent.
    /// </summary>
    private static IReadOnlyList<string> BuildScopes(EffectiveEntitlementSnapshot snapshot)
    {
        var scopes = new List<string>();

        if (!string.IsNullOrWhiteSpace(snapshot.PlanCode)) scopes.Add(snapshot.PlanCode!);
        scopes.AddRange(snapshot.ActiveAddOnCodes);
        scopes.AddRange(WithSamiScopes(snapshot.PackageScopes));
        scopes.AddRange(snapshot.EnabledModules);

        if (snapshot.TutorBookUnlocked) scopes.Add("tutor-book");
        if (snapshot.BasicEnglishUnlocked) scopes.Add("basic-english");

        return scopes
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Sami's knowledge sources are tagged FULL_MEDICINE for the medicine-family courses, and a physiotherapy or allied-health
    /// learner read them while their plans resolved to FULL_MEDICINE. The Video/Materials libraries now have their own scopes
    /// (FULL_PHYSIOTHERAPY 9 Dec 2026; the eight Modified Allied Health libraries 15 Dec 2026); Sami keeps what it served
    /// before, so the scope is widened here only.
    /// </summary>
    private static IReadOnlySet<string> WithSamiScopes(IReadOnlySet<string> scopes)
    {
        if (!scopes.Any(VideoVisibilityScopes.IsLibraryScope)
            || scopes.Contains(VideoVisibilityScopes.FullMedicine))
        {
            return scopes;
        }
        return new HashSet<string>(scopes, StringComparer.OrdinalIgnoreCase) { VideoVisibilityScopes.FullMedicine };
    }

    private async Task<int> ResolveCreditBalanceAsync(
        string userId,
        EffectiveEntitlementSnapshot snapshot,
        CancellationToken ct)
    {
        if (credits is null) return snapshot.AiCreditsRemaining;

        try
        {
            var creditSnapshot = await credits.GetSnapshotAsync(userId, 0, ct);
            return creditSnapshot?.CreditsRemaining ?? snapshot.AiCreditsRemaining;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A balance read failure must not take the conversation down; it makes
            // chargeable actions unavailable, which the charge path enforces anyway.
            logger.LogWarning(ex, "Companion could not read the credit balance for {UserId}.", userId);
            return snapshot.AiCreditsRemaining;
        }
    }

    /// <summary>
    /// True when the learner has any attempt in flight that forbids assistance.
    ///
    /// <para>
    /// <b>This does not consult the envelope at all.</b> An earlier version keyed
    /// off <c>envelope.AttemptId</c>, which made the whole guard trivially
    /// bypassable — and, worse, dead: nothing on the wire ever populated the
    /// envelope, so exam mode was permanently false in production. The question
    /// "is this learner sitting an attempt right now?" is answerable from the
    /// database alone, so it is answered there, and the client cannot influence
    /// it by omission or by lying.
    /// </para>
    ///
    /// <para>
    /// The scan is bounded to attempts started recently: an <c>InProgress</c> row
    /// abandoned months ago is stale data, not a live exam, and letting it pin a
    /// learner into permanent refusal would be its own bug.
    /// </para>
    /// </summary>
    private async Task<bool> ResolveExamModeAsync(
        string userId,
        CompanionContextEnvelope envelope,
        CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow - MaxLiveAttemptAge;

        try
        {
            var hasLiveAttempt = await db.Attempts
                .AsNoTracking()
                .AnyAsync(
                    a => a.UserId == userId
                         && a.StartedAt >= since
                         && (a.State == AttemptState.InProgress
                             || a.State == AttemptState.Paused
                             || a.State == AttemptState.NotStarted),
                    ct);

            if (hasLiveAttempt) return true;

            // No coaching or SAMI from the first timed start of a Mock Exam Centre sitting until its result is final
            // (brief sections 05 and 10: no SAMI during the exam, post-exam recommendations only).
            if (await db.MockExamSittings.AsNoTracking().AnyAsync(
                    s => s.UserId == userId && (s.State == MockExamSittingStates.InProgress
                        || s.State == MockExamSittingStates.AwaitingSpeaking
                        || s.State == MockExamSittingStates.AwaitingResults), ct))
            {
                return true;
            }

            // A client-supplied attempt id can only ever ADD protection: if the
            // surface says the learner is on an attempt page, honour it even when
            // the row does not look live, and fail closed on an id we cannot find.
            if (string.IsNullOrWhiteSpace(envelope.AttemptId)) return false;

            var state = await db.Attempts
                .AsNoTracking()
                .Where(a => a.Id == envelope.AttemptId && a.UserId == userId)
                .Select(a => (AttemptState?)a.State)
                .FirstOrDefaultAsync(ct);

            if (state is null) return true;

            return state is not (AttemptState.Submitted
                or AttemptState.Evaluating
                or AttemptState.Completed
                or AttemptState.Failed
                or AttemptState.Abandoned);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Companion could not resolve exam mode for {UserId}; failing closed.",
                userId);
            return true;
        }
    }

    /// <summary>
    /// How long an unfinished attempt still counts as "in progress". Longer than
    /// any real sitting, short enough that an abandoned row does not lock the
    /// companion out forever.
    /// </summary>
    private static TimeSpan MaxLiveAttemptAge => TimeSpan.FromHours(OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftLiveAttemptMaxAgeHours.Value);

    /// <summary>False for a blank or unrecognised profession: the placeholder Medicine is then never used as the
    /// learner's profession (<see cref="CompanionTurnContext.ProfessionConfirmed"/>).</summary>
    private static bool TryParseProfession(string? professionId, out ExamProfession profession)
    {
        profession = ExamProfession.Medicine;
        if (string.IsNullOrWhiteSpace(professionId)) return false;

        var normalised = professionId.Replace("-", string.Empty).Replace("_", string.Empty).Trim();
        return Enum.TryParse(normalised, ignoreCase: true, out profession);
    }

    // OET has no "B+" grade; a free-text goal that is exactly "B+" / "Grade B+" is read as "B".
    private static string? DropLegacyBPlus(string? goal)
        => goal?.Trim().ToUpperInvariant() is "B+" or "GRADE B+" ? "B" : goal;

    private static string NormaliseLocale(string? locale) =>
        string.IsNullOrWhiteSpace(locale) ? "en" : locale.Split('-')[0].ToLowerInvariant();

    /// <summary>
    /// Accepts only the three override values the thread endpoint writes; anything
    /// else (legacy junk, hand-edited rows) reads as "no override" and the saved
    /// preference governs.
    /// </summary>
    private static string? NormaliseLanguageOverride(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalised = value.Trim().ToLowerInvariant();
        return normalised is "english" or "arabic" or "mixed" ? normalised : null;
    }

    /// <summary>F-095 bounds. A selection longer than this is truncated, not refused:
    /// the learner selected it and the companion can still explain the part shown.</summary>
    internal static int MaxSelectionChars => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftContextMaxSelectionChars.Value;
    internal static int MaxSelectionAnchorChars => OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftContextMaxAnchorChars.Value;

    private static string? ClampSelection(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed.Length <= max ? trimmed : trimmed[..max];
    }

    /// <summary>
    /// F-096 — the authoritative Speaking context for this turn. The envelope names
    /// the surface and resource; this method decides what that means: only a
    /// SpeakingSession the caller OWNS produces a context, and only the permitted
    /// teaching-safe fields are read. Nothing about the transcript, recorded
    /// answers or audio ever leaves the row.
    /// </summary>
    private async Task<SpeakingSessionContext?> ResolveSpeakingContextAsync(
        string userId, CompanionContextEnvelope envelope, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(envelope.ResourceId)) return null;
        if (!string.Equals(envelope.Surface, "speaking", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(envelope.Surface, "speaking_session", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var raw = await db.SpeakingSessions.AsNoTracking()
            .Where(s => s.Id == envelope.ResourceId && s.UserId == userId)
            .Select(s => new
            {
                s.Id,
                s.Mode,
                s.State,
                RolePlayCardTitle = s.RolePlayCard != null ? s.RolePlayCard.ScenarioTitle : null,
                Profession = s.RolePlayCard != null ? s.RolePlayCard.ProfessionId : null,
            })
            .FirstOrDefaultAsync(ct);

        return raw is null
            ? null
            : new SpeakingSessionContext(
                raw.Id, raw.Mode.ToString(), raw.State.ToString(),
                raw.RolePlayCardTitle, raw.Profession);
    }
}
