using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Performance;

namespace OetLearner.Api.Services.Readiness;

/// <summary>One sub-test as the learner's Readiness page shows it: a status against the learner's own target, never a gauge.</summary>
public sealed record ReadinessSubtestView(
    string Code,
    string Name,
    string Status,
    string StatusLabel,
    int? Target,
    int? LatestScore,
    string? LatestDisplay,
    DateTimeOffset? LatestAt,
    int? BestScore,
    int Completed,
    int Scored,
    int Pending,
    bool Provisional,
    string PracticeHref);

/// <summary>One concrete next step that follows from a real gap, a missing measurement or a missing setting.</summary>
public sealed record ReadinessActionView(
    string Id,
    string Title,
    string Description,
    string ActionLabel,
    string ActionHref,
    string Severity);

/// <summary>
/// The learner-facing readiness. Version 2 retires the 0-100 gauge, the fixed 70% targets and the target-date probability: those
/// numbers were not validated, so every sub-test shows Target met / Below target / Insufficient evidence from the learner's own
/// Goals target and only valid scored evidence, until a numerical model has been independently validated.
/// </summary>
public sealed record ReadinessEvidenceView(
    int Version,
    string Mode,
    string? TargetDate,
    bool TargetDateConfirmed,
    int? WeeksRemaining,
    int? DaysToExam,
    string OverallStatus,
    string OverallStatusLabel,
    string Headline,
    string? WeakestSubtest,
    IReadOnlyList<ReadinessSubtestView> SubTests,
    WeeklyRecommendation WeeklyRecommendation,
    IReadOnlyList<ReadinessActionView> Actions,
    DailyLearningStreak Streak,
    DateTimeOffset ComputedAt);

/// <summary>
/// Builds the readiness from the one performance service and, for admin oversight and the weekly history, keeps a stored
/// <see cref="ReadinessSnapshot"/> in step with it. The learner's own view is always computed from the live evidence, so a
/// newly graded assessment is reflected the moment it exists; the stored snapshot is only a mirror for staff.
/// </summary>
public sealed class ReadinessComputationService(
    LearnerDbContext db,
    ILearnerPerformanceService performance)
{
    public const int PayloadVersion = 2;
    public const int VocabularyMasteryTarget = 600;
    public static TimeSpan SnapshotCacheTtl => TimeSpan.FromHours(OetLearner.Api.Services.TunableConfig.Tunables.EngagementReadinessSnapshotHours.Value);
    public static TimeSpan DebounceWindow => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.EngagementReadinessDebounceSeconds.Value);

    // Per-learner single-flight for the stale-snapshot path. Striped rather than one-semaphore-per-user so nothing has to be
    // cleaned up; a collision only makes two different learners wait for each other's compute, never skips one.
    // ponytail: process-local; the active API slot is the only one serving learners.
    private const int ComputeGateStripes = 64;
    private static readonly SemaphoreSlim[] ComputeGates = CreateComputeGates();

    private static SemaphoreSlim[] CreateComputeGates()
    {
        var gates = new SemaphoreSlim[ComputeGateStripes];
        for (var i = 0; i < gates.Length; i++)
        {
            gates[i] = new SemaphoreSlim(1, 1);
        }

        return gates;
    }

    private static SemaphoreSlim ComputeGateFor(string userId)
        => ComputeGates[(StringComparer.Ordinal.GetHashCode(userId) & int.MaxValue) % ComputeGateStripes];

    // ── The learner's live view ──────────────────────────────────────────────────────────────────

    /// <summary>Always computed from the live evidence. Refreshes the stored mirror at most once a minute, never blocking the read.</summary>
    public async Task<ReadinessEvidenceView> GetLiveAsync(string userId, string? clientTimeZone, CancellationToken ct)
    {
        var performanceView = await performance.GetAsync(userId, clientTimeZone, ct);
        var now = DateTimeOffset.UtcNow;
        var view = ToView(performanceView, now);

        try
        {
            var latest = await GetLatestSnapshotAsync(userId, ct, tracked: false);
            if (latest is null || now - latest.ComputedAt > DebounceWindow || !IsCurrentPayload(latest))
            {
                await PersistAsync(userId, now, performanceView, view, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The mirror is for staff; a failed refresh must never take the learner's own view down with it.
            db.ChangeTracker.Clear();
        }

        return view;
    }

    // ── The stored mirror (admin pages, bootstrap, background refresh) ───────────────────────────

    public async Task<ReadinessSnapshot> GetOrComputeAsync(string userId, CancellationToken ct)
    {
        var latest = await GetLatestSnapshotAsync(userId, ct);
        if (latest is not null && latest.ExpiresAt > DateTimeOffset.UtcNow && IsCurrentPayload(latest))
        {
            return latest;
        }

        var gate = ComputeGateFor(userId);
        await gate.WaitAsync(ct);
        try
        {
            // The learner's other request may have recomputed while this one waited. Re-read untracked: a tracked re-read
            // would hand back the stale entity this context already holds (EF never refreshes tracked values on a re-query).
            var recomputed = await GetLatestSnapshotAsync(userId, ct, tracked: false);
            if (recomputed is not null && recomputed.ExpiresAt > DateTimeOffset.UtcNow && IsCurrentPayload(recomputed))
            {
                return recomputed;
            }

            return await ComputeAsync(userId, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<ReadinessSnapshot> ForceRefreshAsync(string userId, CancellationToken ct)
        => await ComputeAsync(userId, ct);

    public async Task<ReadinessSnapshot> ComputeAsync(string userId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new ArgumentException("User id is required.", nameof(userId));
        }

        var now = DateTimeOffset.UtcNow;
        var performanceView = await performance.GetAsync(userId, null, ct);
        return await PersistAsync(userId, now, performanceView, ToView(performanceView, now), ct);
    }

    /// <summary>Marks the stored mirror stale so the next read recomputes it. Called when a graded result lands.</summary>
    public static async Task ExpireAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await db.ReadinessSnapshots
            .Where(s => s.UserId == userId && s.ExpiresAt > now)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.ExpiresAt, now), ct);
    }

    private static bool IsCurrentPayload(ReadinessSnapshot snapshot)
        => snapshot.PayloadJson.Contains($"\"version\":{PayloadVersion}", StringComparison.Ordinal);

    // ── View ─────────────────────────────────────────────────────────────────────────────────────

    private static ReadinessEvidenceView ToView(LearnerPerformance facts, DateTimeOffset now)
    {
        int? weeks = facts.DaysToExam.HasValue ? (int)Math.Ceiling(facts.DaysToExam.Value / 7.0) : null;
        var subtests = facts.Subtests
            .Select(s => new ReadinessSubtestView(
                s.Subtest,
                s.Label,
                s.Status,
                s.StatusLabel,
                s.Target,
                s.Latest?.Score,
                s.Latest?.Display,
                s.Latest?.At,
                s.Best?.Score,
                s.Completed,
                s.Scored,
                s.Pending,
                s.Provisional,
                s.PracticeHref))
            .ToList();

        return new ReadinessEvidenceView(
            PayloadVersion,
            "evidence_status",
            facts.ExamDate,
            facts.ExamDateConfirmed,
            weeks,
            facts.DaysToExam,
            facts.Readiness.Status,
            facts.Readiness.StatusLabel,
            facts.Readiness.Headline,
            facts.Readiness.WeakestSubtest,
            subtests,
            facts.WeeklyRecommendation,
            BuildActions(facts),
            facts.Streak,
            now);
    }

    private static IReadOnlyList<ReadinessActionView> BuildActions(LearnerPerformance facts)
    {
        var actions = new List<ReadinessActionView>();
        foreach (var subtest in facts.Subtests)
        {
            var basis = subtest.Recent.FirstOrDefault(r => !r.LowConfidence);
            switch (subtest.Status)
            {
                case PerformanceStatus.BelowTarget when basis is not null && subtest.Target is { } target:
                    actions.Add(new ReadinessActionView(
                        $"gap-{subtest.Subtest}",
                        $"Close the gap in {subtest.Label}",
                        $"Your latest {subtest.Label} result is {basis.Display} and your target is {target}/500.",
                        $"Practise {subtest.Label}",
                        subtest.PracticeHref,
                        "high"));
                    break;
                case PerformanceStatus.NoTarget:
                    actions.Add(new ReadinessActionView(
                        $"target-{subtest.Subtest}",
                        $"Set your {subtest.Label} target",
                        $"You have a {subtest.Label} result but no target to compare it with.",
                        "Open Goals",
                        "/goals",
                        "medium"));
                    break;
                case PerformanceStatus.InsufficientEvidence:
                    actions.Add(new ReadinessActionView(
                        $"measure-{subtest.Subtest}",
                        $"Measure your {subtest.Label} level",
                        $"There is no scored {subtest.Label} result yet. Complete a full test so your progress has a real result behind it.",
                        $"Open {subtest.Label}",
                        subtest.PracticeHref,
                        "medium"));
                    break;
            }
        }

        if (!facts.ExamDateConfirmed)
        {
            actions.Add(new ReadinessActionView(
                "exam-date",
                "Set your exam date",
                "Your weekly plan is sized from your exam date.",
                "Open Goals",
                "/goals",
                "medium"));
        }

        return actions;
    }

    // ── Stored mirror ────────────────────────────────────────────────────────────────────────────

    private async Task<ReadinessSnapshot?> GetLatestSnapshotAsync(string userId, CancellationToken ct, bool tracked = true)
    {
        IQueryable<ReadinessSnapshot> query = db.ReadinessSnapshots.Where(x => x.UserId == userId);
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        if (!db.Database.IsSqlite())
        {
            return await query.OrderByDescending(x => x.ComputedAt).FirstOrDefaultAsync(ct);
        }

        var list = await query.ToListAsync(ct);
        return list.OrderByDescending(x => x.ComputedAt).FirstOrDefault();
    }

    private async Task<ReadinessSnapshot> PersistAsync(
        string userId,
        DateTimeOffset now,
        LearnerPerformance facts,
        ReadinessEvidenceView view,
        CancellationToken ct)
    {
        var vocabulary = await ComputeVocabularyReadinessAsync(userId, now, ct);
        var existing = await GetLatestSnapshotAsync(userId, ct);
        var snapshot = existing ?? new ReadinessSnapshot
        {
            Id = $"rs-{Guid.NewGuid():N}",
            UserId = userId,
            Version = 0,
        };

        // Staff-facing columns hold the latest VALID scaled score on the 0-100 scale (score / 5), or 0 when there is none yet.
        // The learner never sees these numbers.
        decimal ScoreOf(string code)
        {
            var latest = facts.Subtests.First(s => s.Subtest == code).Latest;
            return latest is null ? 0m : Round2(latest.Score / 5m);
        }
        var evidenced = facts.Subtests.Where(s => s.Latest is not null).ToList();

        snapshot.ComputedAt = now;
        snapshot.ExpiresAt = now.Add(SnapshotCacheTtl);
        snapshot.Version += 1;
        snapshot.WritingReadiness = ScoreOf("writing");
        snapshot.SpeakingReadiness = ScoreOf("speaking");
        snapshot.ReadingReadiness = ScoreOf("reading");
        snapshot.ListeningReadiness = ScoreOf("listening");
        snapshot.OverallReadiness = evidenced.Count == 0
            ? 0m
            : Round2(evidenced.Average(s => (decimal)s.Latest!.Score / 5m));
        snapshot.VocabularyReadiness = vocabulary;
        snapshot.OverallRisk = facts.Readiness.BelowTargetCount switch
        {
            >= 2 => "High",
            1 => "Moderate",
            _ => facts.Readiness.TargetMetCount == facts.Subtests.Count ? "Low" : "Unknown",
        };
        snapshot.TargetDateProbability = null;
        snapshot.WeakestSubtest = facts.Readiness.WeakestSubtest?.ToLowerInvariant();
        snapshot.RecommendedStudyHoursPerWeek = (int)Math.Ceiling(facts.WeeklyRecommendation.HoursPerWeek ?? 0);
        snapshot.ConfidenceLevel = facts.Readiness.EvidencedCount switch
        {
            <= 1 => "Low",
            <= 3 => "Medium",
            _ => "High",
        };
        snapshot.DataPointCount = facts.Subtests.Sum(s => s.Scored);
        snapshot.PayloadJson = JsonSupport.Serialize(view);

        if (existing is null)
        {
            db.ReadinessSnapshots.Add(snapshot);
        }

        await db.SaveChangesAsync(ct);
        await AppendHistoryAsync(userId, now, snapshot, ct);
        return snapshot;
    }

    private async Task<decimal> ComputeVocabularyReadinessAsync(string userId, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff30 = now.AddDays(-30);
        var stats = await db.LearnerVocabularies.AsNoTracking()
            .Where(v => v.UserId == userId)
            .Select(v => new { v.Mastery, v.ReviewCount, v.CorrectCount, v.LastReviewedAt })
            .ToListAsync(ct);
        if (stats.Count == 0)
        {
            return 0m;
        }

        var mastered = 0;
        var reviewCount30d = 0;
        var correctCount30d = 0;
        foreach (var s in stats)
        {
            if (string.Equals(s.Mastery, "mastered", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Mastery, "review", StringComparison.OrdinalIgnoreCase))
            {
                mastered++;
            }

            if (s.LastReviewedAt.HasValue && s.LastReviewedAt.Value >= cutoff30)
            {
                reviewCount30d += s.ReviewCount;
                correctCount30d += s.CorrectCount;
            }
        }

        var masteredScore = Math.Min(100m, (decimal)mastered / VocabularyMasteryTarget * 100m);
        var accuracy = reviewCount30d == 0 ? 0m : (decimal)correctCount30d / reviewCount30d * 100m;
        return Math.Max(0m, Math.Min(100m, Round2(0.6m * masteredScore + 0.4m * accuracy)));
    }

    private async Task AppendHistoryAsync(string userId, DateTimeOffset now, ReadinessSnapshot snapshot, CancellationToken ct)
    {
        var weekStart = StartOfIsoWeek(DateOnly.FromDateTime(now.UtcDateTime));
        decimal? probability = null;

        if (db.Database.IsNpgsql())
        {
            // Atomic upsert: concurrent first-visit requests race on IX_ReadinessHistories_UserId_WeekStartDate. ON CONFLICT makes
            // the loser update the winner's row in the same statement instead of failing the request with 23505.
            var historyId = $"rh-{Guid.NewGuid():N}";
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "ReadinessHistories"
                    ("Id", "UserId", "WeekStartDate", "RecordedAt",
                     "Overall", "Writing", "Speaking", "Reading", "Listening", "Vocabulary",
                     "Risk", "TargetDateProbability")
                VALUES ({historyId}, {userId}, {weekStart}, {now},
                        {snapshot.OverallReadiness}, {snapshot.WritingReadiness}, {snapshot.SpeakingReadiness},
                        {snapshot.ReadingReadiness}, {snapshot.ListeningReadiness}, {snapshot.VocabularyReadiness},
                        {snapshot.OverallRisk}, {probability})
                ON CONFLICT ("UserId", "WeekStartDate") DO UPDATE SET
                    "RecordedAt" = EXCLUDED."RecordedAt",
                    "Overall" = EXCLUDED."Overall",
                    "Writing" = EXCLUDED."Writing",
                    "Speaking" = EXCLUDED."Speaking",
                    "Reading" = EXCLUDED."Reading",
                    "Listening" = EXCLUDED."Listening",
                    "Vocabulary" = EXCLUDED."Vocabulary",
                    "Risk" = EXCLUDED."Risk",
                    "TargetDateProbability" = EXCLUDED."TargetDateProbability";
                """,
                ct);
            return;
        }

        var existing = await db.ReadinessHistories
            .FirstOrDefaultAsync(h => h.UserId == userId && h.WeekStartDate == weekStart, ct);

        var entry = existing ?? new ReadinessHistory
        {
            Id = $"rh-{Guid.NewGuid():N}",
            UserId = userId,
            WeekStartDate = weekStart,
        };

        entry.RecordedAt = now;
        entry.Overall = snapshot.OverallReadiness;
        entry.Writing = snapshot.WritingReadiness;
        entry.Speaking = snapshot.SpeakingReadiness;
        entry.Reading = snapshot.ReadingReadiness;
        entry.Listening = snapshot.ListeningReadiness;
        entry.Vocabulary = snapshot.VocabularyReadiness;
        entry.Risk = snapshot.OverallRisk;
        entry.TargetDateProbability = probability;

        if (existing is null)
        {
            db.ReadinessHistories.Add(entry);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (existing is null)
        {
            // Concurrent first-visit requests race on IX_ReadinessHistories_UserId_WeekStartDate; the loser re-reads the
            // winner's row and applies its values instead of failing the request.
            db.Entry(entry).State = EntityState.Detached;
            var winner = await db.ReadinessHistories
                .FirstOrDefaultAsync(h => h.UserId == userId && h.WeekStartDate == weekStart, ct);
            if (winner is null)
            {
                throw;
            }

            winner.RecordedAt = entry.RecordedAt;
            winner.Overall = entry.Overall;
            winner.Writing = entry.Writing;
            winner.Speaking = entry.Speaking;
            winner.Reading = entry.Reading;
            winner.Listening = entry.Listening;
            winner.Vocabulary = entry.Vocabulary;
            winner.Risk = entry.Risk;
            winner.TargetDateProbability = entry.TargetDateProbability;
            await db.SaveChangesAsync(ct);
        }
    }

    private static decimal Round2(decimal value) => Math.Round(value, 2);

    private static DateOnly StartOfIsoWeek(DateOnly date)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue);
        var diff = (7 + (int)dt.DayOfWeek - (int)DayOfWeek.Monday) % 7;
        return DateOnly.FromDateTime(dt.AddDays(-diff));
    }
}
