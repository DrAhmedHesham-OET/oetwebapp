using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Companion;

/// <summary>
/// The companion memory spine (SAMI §3.2, F-041..F-047). Everything is namespaced to the
/// learner; consequential facts require explicit confirmation before they are marked
/// confirmed; superseded history is retained for the journey view, never replayed as current.
/// </summary>
public interface ICompanionMemoryService
{
    /// <summary>Records (or supersedes-and-replaces) one memory entry. Returns the stored entry.</summary>
    Task<CompanionMemoryEntry> RecordAsync(string userId, int layer, string kind, string subtest,
        string content, string? dataJson, string provenanceType, string? provenanceId,
        DateTimeOffset? confirmedAt, CancellationToken ct);

    /// <summary>Marks an existing pending entry confirmed (the learner agreed to the echoed values).</summary>
    Task<CompanionMemoryEntry?> ConfirmAsync(string userId, string entryId, CancellationToken ct);

    Task<IReadOnlyList<CompanionMemoryEntry>> GetCurrentAsync(string userId, int layer, CancellationToken ct);

    Task<IReadOnlyList<CompanionMemoryEntry>> ExportAsync(string userId, CancellationToken ct);

    /// <summary>Deletes one scoped entry (memory control, F-047). Academic history in OTHER entries is untouched.</summary>
    Task<bool> DeleteAsync(string userId, string entryId, CancellationToken ct);

    /// <summary>Supersedes every current entry of (layer, kind, subtest) — a scoped preference edit, not a wipe.</summary>
    Task<int> SupersedeScopedAsync(string userId, int layer, string kind, string subtest, CancellationToken ct);

    /// <summary>Compact prompt block: the current learning + journey facts, bounded.</summary>
    Task<string> BuildPromptSummaryAsync(string userId, CancellationToken ct);
}

public sealed class CompanionMemoryService(LearnerDbContext db, TimeProvider clock) : ICompanionMemoryService
{
    public async Task<CompanionMemoryEntry> RecordAsync(string userId, int layer, string kind, string subtest,
        string content, string? dataJson, string provenanceType, string? provenanceId,
        DateTimeOffset? confirmedAt, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        // A current entry of the same (layer, kind, subtest) is superseded, not deleted:
        // superseded scores remain historical (SAMI §3.3), never current.
        var existing = await db.CompanionMemoryEntries
            .Where(m => m.UserId == userId && m.Layer == layer && m.Kind == kind
                        && m.Subtest == subtest && m.SupersededAt == null)
            .ToListAsync(ct);
        foreach (var stale in existing)
        {
            stale.SupersededAt = now;
            stale.UpdatedAt = now;
        }

        var entry = new CompanionMemoryEntry
        {
            Id = Guid.NewGuid().ToString("N"),
            UserId = userId,
            Layer = layer,
            Kind = kind,
            Subtest = string.IsNullOrWhiteSpace(subtest) ? "general" : subtest.ToLowerInvariant(),
            Content = content.Length > 1024 ? content[..1024] : content,
            DataJson = dataJson,
            ProvenanceType = provenanceType,
            ProvenanceId = provenanceId,
            ConfirmedAt = confirmedAt,
            RecordedAt = now,
            UpdatedAt = now,
        };
        db.CompanionMemoryEntries.Add(entry);
        await db.SaveChangesAsync(ct);
        return entry;
    }

    public async Task<CompanionMemoryEntry?> ConfirmAsync(string userId, string entryId, CancellationToken ct)
    {
        var entry = await db.CompanionMemoryEntries
            .FirstOrDefaultAsync(m => m.UserId == userId && m.Id == entryId && m.SupersededAt == null, ct);
        if (entry is null) return null;
        entry.ConfirmedAt = clock.GetUtcNow();
        entry.UpdatedAt = entry.ConfirmedAt.Value;
        await db.SaveChangesAsync(ct);
        return entry;
    }

    public async Task<IReadOnlyList<CompanionMemoryEntry>> GetCurrentAsync(string userId, int layer, CancellationToken ct)
        => await db.CompanionMemoryEntries.AsNoTracking()
            .Where(m => m.UserId == userId && m.Layer == layer && m.SupersededAt == null)
            .OrderByDescending(m => m.RecordedAt)
            .Take(100)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<CompanionMemoryEntry>> ExportAsync(string userId, CancellationToken ct)
        => await db.CompanionMemoryEntries.AsNoTracking()
            .Where(m => m.UserId == userId)
            .OrderBy(m => m.RecordedAt)
            .ToListAsync(ct);

    public async Task<bool> DeleteAsync(string userId, string entryId, CancellationToken ct)
    {
        var entry = await db.CompanionMemoryEntries
            .FirstOrDefaultAsync(m => m.UserId == userId && m.Id == entryId, ct);
        if (entry is null) return false;
        db.CompanionMemoryEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> SupersedeScopedAsync(string userId, int layer, string kind, string subtest, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var current = await db.CompanionMemoryEntries
            .Where(m => m.UserId == userId && m.Layer == layer && m.Kind == kind
                        && m.Subtest == subtest && m.SupersededAt == null)
            .ToListAsync(ct);
        foreach (var entry in current)
        {
            entry.SupersededAt = now;
            entry.UpdatedAt = now;
        }
        if (current.Count > 0) await db.SaveChangesAsync(ct);
        return current.Count;
    }

    public async Task<string> BuildPromptSummaryAsync(string userId, CancellationToken ct)
    {
        var entries = await db.CompanionMemoryEntries.AsNoTracking()
            .Where(m => m.UserId == userId && m.SupersededAt == null
                        && (m.Layer == CompanionMemoryLayers.Learning || m.Layer == CompanionMemoryLayers.Journey)
                        && m.ConfirmedAt != null)
            .OrderByDescending(m => m.RecordedAt)
            .Take(OetLearner.Api.Services.TunableConfig.Tunables.SamiLeftMemoryPromptEntries.Value)
            .ToListAsync(ct);
        if (entries.Count == 0) return string.Empty;

        var sb = new StringBuilder();
        sb.AppendLine("## What you already know about this learner (confirmed memory)");
        foreach (var e in entries)
        {
            var layer = e.Layer == CompanionMemoryLayers.Journey ? "journey" : "learning";
            sb.AppendLine($"- [{layer}/{e.Kind}/{e.Subtest}] {e.Content} (recorded {e.RecordedAt:yyyy-MM-dd})");
        }
        sb.AppendLine("Never contradict or re-ask for these facts. Superseded values are history — quote only the newest.");
        return sb.ToString();
    }
}

/// <summary>
/// Error DNA (F-044) + spaced reinforcement (F-046): recurring evidenced weaknesses with
/// mastery tracking and scheduled re-tests. Recording is upsert-by-pattern; reviews follow a
/// simple expanding-interval ladder gated by mastery score.
/// </summary>
public interface IErrorDnaService
{
    Task<ErrorDnaEntry> RecordEvidenceAsync(string userId, string category, string pattern,
        string subtest, string? sourceKind, string? sourceId, CancellationToken ct);

    Task<IReadOnlyList<ErrorDnaEntry>> TopWeaknessesAsync(string userId, int take, CancellationToken ct);

    Task<IReadOnlyList<ErrorDnaEntry>?> GetByKeysAsync(string userId, IReadOnlyList<string> patternKeys, CancellationToken ct);

    /// <summary>Records one spaced-review outcome: correct raises mastery and pushes the next review out; a miss resets the ladder.</summary>
    Task<ErrorDnaEntry?> RecordReviewAsync(string userId, string entryId, bool correct, CancellationToken ct);

    Task<IReadOnlyList<ErrorDnaEntry>> DueReviewsAsync(string userId, int take, CancellationToken ct);

    /// <summary>Bounded prompt block of the learner's top evidenced error patterns.</summary>
    Task<string> BuildPromptSummaryAsync(string userId, CancellationToken ct);

    /// <summary>
    /// Total evidenced occurrences per pattern key (F-044 mark-impact provenance). A
    /// pattern's <see cref="ErrorDnaEntry.EvidenceCount"/> counts feeds; this counts the
    /// individual graded results behind them, which is what the learner sees.
    /// </summary>
    Task<Dictionary<string, int>> OccurrenceCountsAsync(string userId, IReadOnlyList<string> patternKeys, CancellationToken ct);

    /// <summary>
    /// The newest occurrences per pattern (F-044 mark-impact provenance), newest first.
    /// The unique (user, pattern, source) key makes feeding idempotent, so every row
    /// here is a genuinely distinct graded result the learner can recognise.
    /// </summary>
    Task<IReadOnlyList<ErrorDnaOccurrence>> RecentOccurrencesAsync(string userId, IReadOnlyList<string> patternKeys, int perKey, CancellationToken ct);
}

public sealed class ErrorDnaService(
    LearnerDbContext db,
    TimeProvider clock,
    ICompanionProgressNotificationService? progressNotifications = null) : IErrorDnaService
{
    private static readonly int[] DefaultReviewIntervalDays = [1, 3, 7, 14, 30];

    /// <summary>Review ladder in days (admin tunable <c>sami.error_review_intervals_days</c>); a malformed value falls back to 1,3,7,14,30.</summary>
    private static int[] ReviewIntervalDays
    {
        get
        {
            var raw = OetLearner.Api.Services.TunableConfig.Tunables.SamiErrorReviewIntervalsDays.Value;
            if (raw.Count < 2 || raw.Count > 12) return DefaultReviewIntervalDays;
            var days = new int[raw.Count];
            for (var i = 0; i < raw.Count; i++)
            {
                if (!int.TryParse(raw[i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var d)
                    || d < 1 || d > 365)
                {
                    return DefaultReviewIntervalDays;
                }

                days[i] = d;
            }

            return days;
        }
    }

    public static string PatternKeyOf(string category, string pattern)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{category.Trim().ToLowerInvariant()}|{pattern.Trim().ToLowerInvariant()}"));
        return Convert.ToHexString(bytes)[..64];
    }

    public async Task<ErrorDnaEntry> RecordEvidenceAsync(string userId, string category, string pattern,
        string subtest, string? sourceKind, string? sourceId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var key = PatternKeyOf(category, pattern);

        // Occurrence-level idempotency (P04/F-044): the same graded result —
        // identified by its source id — is recorded once per pattern. Replaying a
        // report or re-running a submit returns the entry untouched instead of
        // inflating EvidenceCount, while genuinely new evidence from a later
        // attempt still counts.
        if (!string.IsNullOrWhiteSpace(sourceKind) && !string.IsNullOrWhiteSpace(sourceId))
        {
            var alreadyFed = await db.ErrorDnaOccurrences
                .AnyAsync(o => o.UserId == userId && o.PatternKey == key
                               && o.SourceKind == sourceKind && o.SourceId == sourceId, ct);
            if (alreadyFed)
            {
                var existing = await db.ErrorDnaEntries
                    .FirstOrDefaultAsync(e => e.UserId == userId && e.PatternKey == key, ct);
                if (existing is not null) return existing;

                // The entry is gone but its occurrence survived (a scoped delete).
                // Drop the stale occurrence so this evidence can count again.
                await db.ErrorDnaOccurrences
                    .Where(o => o.UserId == userId && o.PatternKey == key
                                && o.SourceKind == sourceKind && o.SourceId == sourceId)
                    .ExecuteDeleteAsync(ct);
            }
        }

        var entry = await db.ErrorDnaEntries
            .FirstOrDefaultAsync(e => e.UserId == userId && e.PatternKey == key, ct);
        if (entry is null)
        {
            entry = new ErrorDnaEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                UserId = userId,
                Category = category.ToLowerInvariant(),
                Pattern = pattern.Length > 256 ? pattern[..256] : pattern,
                PatternKey = key,
                Subtest = string.IsNullOrWhiteSpace(subtest) ? "general" : subtest.ToLowerInvariant(),
                EvidenceCount = 1,
                FirstSeenAt = now,
                LastSeenAt = now,
                MasteryScore = 0,
                ReviewCount = 0,
                NextReviewAt = now.AddDays(ReviewIntervalDays[0]),
                SourceKind = sourceKind,
                SourceId = sourceId,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.ErrorDnaEntries.Add(entry);
        }
        else
        {
            entry.EvidenceCount += 1;
            entry.LastSeenAt = now;
            // New evidence of the same weakness means it is NOT mastered, even if reviews passed before.
            entry.MasteryScore = Math.Max(0, entry.MasteryScore - 10);
            entry.NextReviewAt = now.AddDays(ReviewIntervalDays[0]);
            entry.UpdatedAt = now;
            entry.SourceKind = sourceKind;
            entry.SourceId = sourceId;
        }

        if (!string.IsNullOrWhiteSpace(sourceKind) && !string.IsNullOrWhiteSpace(sourceId))
        {
            db.ErrorDnaOccurrences.Add(new ErrorDnaOccurrence
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                PatternKey = key,
                SourceKind = sourceKind!,
                SourceId = sourceId!,
                SubtestCode = string.IsNullOrWhiteSpace(subtest) ? "general" : subtest.ToLowerInvariant(),
                OccurredAt = now,
            });
        }

        await db.SaveChangesAsync(ct);
        return entry;
    }

    public async Task<IReadOnlyList<ErrorDnaEntry>> TopWeaknessesAsync(string userId, int take, CancellationToken ct)
        => await db.ErrorDnaEntries.AsNoTracking()
            .Where(e => e.UserId == userId && e.MasteryScore < 80)
            .OrderByDescending(e => e.EvidenceCount)
            .ThenByDescending(e => e.LastSeenAt)
            .Take(take)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ErrorDnaEntry>?> GetByKeysAsync(string userId, IReadOnlyList<string> patternKeys, CancellationToken ct)
    {
        if (patternKeys.Count == 0) return null;
        var keys = patternKeys.Take(50).ToHashSet(StringComparer.Ordinal);
        var rows = await db.ErrorDnaEntries.AsNoTracking()
            .Where(e => e.UserId == userId && keys.Contains(e.PatternKey))
            .ToListAsync(ct);
        return rows;
    }

    public async Task<ErrorDnaEntry?> RecordReviewAsync(string userId, string entryId, bool correct, CancellationToken ct)
    {
        var entry = await db.ErrorDnaEntries
            .FirstOrDefaultAsync(e => e.UserId == userId && e.Id == entryId, ct);
        if (entry is null) return null;
        var now = clock.GetUtcNow();
        entry.ReviewCount += 1;
        if (correct)
        {
            entry.MasteryScore = Math.Min(100, entry.MasteryScore + 20);
            var intervals = ReviewIntervalDays;
            var ladder = Math.Min(entry.MasteryScore / 20, intervals.Length - 1);
            entry.NextReviewAt = now.AddDays(intervals[ladder]);
        }
        else
        {
            entry.MasteryScore = Math.Max(0, entry.MasteryScore - 20);
            entry.NextReviewAt = now.AddDays(ReviewIntervalDays[0]);
        }
        var justMastered = entry.MasteryScore == 100;
        entry.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        // F-122 — a pattern mastered by the learner's OWN review outcome is a
        // genuinely qualifying positive event: consent-gated, cooldown-deduped.
        if (justMastered && progressNotifications is not null)
        {
            await progressNotifications.NotifyPositiveMomentAsync(
                userId,
                $"You mastered \"{entry.Pattern}\"",
                "Keep the streak going with a short review set.",
                ct);
        }

        return entry;
    }

    public async Task<IReadOnlyList<ErrorDnaEntry>> DueReviewsAsync(string userId, int take, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return await db.ErrorDnaEntries.AsNoTracking()
            .Where(e => e.UserId == userId && e.NextReviewAt != null && e.NextReviewAt <= now && e.MasteryScore < 100)
            .OrderBy(e => e.NextReviewAt)
            .Take(take)
            .ToListAsync(ct);
    }

    public async Task<string> BuildPromptSummaryAsync(string userId, CancellationToken ct)
    {
        var top = await TopWeaknessesAsync(userId, 8, ct);
        if (top.Count == 0) return string.Empty;
        var sb = new StringBuilder();
        sb.AppendLine("## This learner's evidenced recurring errors (Error DNA)");
        foreach (var e in top)
        {
            sb.AppendLine($"- [{e.Category}/{e.Subtest}] {e.Pattern} — seen {e.EvidenceCount}x, mastery {e.MasteryScore}/100");
        }
        sb.AppendLine("Use ONLY these evidenced patterns when the learner asks to train on their mistakes; never invent extra weaknesses.");
        return sb.ToString();
    }

    public async Task<Dictionary<string, int>> OccurrenceCountsAsync(string userId, IReadOnlyList<string> patternKeys, CancellationToken ct)
    {
        if (patternKeys.Count == 0) return new Dictionary<string, int>(StringComparer.Ordinal);
        var keys = patternKeys.ToHashSet(StringComparer.Ordinal);
        var rows = await db.ErrorDnaOccurrences.AsNoTracking()
            .Where(o => o.UserId == userId && keys.Contains(o.PatternKey))
            .GroupBy(o => o.PatternKey)
            .Select(g => new { PatternKey = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        return rows.ToDictionary(x => x.PatternKey, x => x.Count, StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<ErrorDnaOccurrence>> RecentOccurrencesAsync(string userId, IReadOnlyList<string> patternKeys, int perKey, CancellationToken ct)
    {
        if (patternKeys.Count == 0 || perKey <= 0) return Array.Empty<ErrorDnaOccurrence>();
        var keys = patternKeys.ToHashSet(StringComparer.Ordinal);
        var rows = await db.ErrorDnaOccurrences.AsNoTracking()
            .Where(o => o.UserId == userId && keys.Contains(o.PatternKey))
            .OrderByDescending(o => o.OccurredAt)
            .Take(perKey * patternKeys.Count)
            .ToListAsync(ct);
        // Group in memory so each pattern keeps its own newest `perKey`: a single
        // pattern with constant new evidence must not crowd the others out.
        return rows.GroupBy(o => o.PatternKey)
            .SelectMany(g => g.Take(perKey))
            .OrderByDescending(o => o.OccurredAt)
            .ToList();
    }
}

/// <summary>
/// F-080 — named, evidence-based mastery states over the existing Error-DNA
/// mastery/review data. Two rules, both derived and never stored:
///
/// <para>
/// <b>State</b> names the stored mastery score's band. <b>Decay</b> is applied at
/// read time only: a pattern left unreviewed past its <c>NextReviewAt</c> loses one
/// band per 14 overdue days (floored at <c>unfamiliar</c>), because a weakness you
/// have not rehearsed for months is not the one your last review said it was. The
/// stored score is never rewritten by a read — the next review or new evidence
/// updates it through the normal paths.
/// </para>
/// </summary>
public static class ErrorDnaMasteryStates
{
    public const string Unfamiliar = "unfamiliar";
    public const string Emerging = "emerging";
    public const string Developing = "developing";
    public const string Strengthening = "strengthening";
    public const string Mastered = "mastered";

    private static int DecayBandFloorDays => OetLearner.Api.Services.TunableConfig.Tunables.SamiErrorDecayBandDays.Value;

    public static string Name(int masteryScore) => masteryScore switch
    {
        >= 100 => Mastered,
        >= 80 => Strengthening,
        >= 50 => Developing,
        >= 25 => Emerging,
        _ => Unfamiliar,
    };

    /// <summary>The band the learner should be shown today, honouring overdue-review decay.</summary>
    public static (string State, int EffectiveScore, int DecayBands) Effective(
        int masteryScore, DateTimeOffset? nextReviewAt, DateTimeOffset now)
    {
        // One band (25 points) per 14 overdue days, capped at four bands (the full
        // scale). A mastered pattern holds its state until a review or new evidence
        // says otherwise.
        var bands = masteryScore < 100 && nextReviewAt is { } due && now > due
            ? Math.Min((int)((now - due).TotalDays / DecayBandFloorDays), 4)
            : 0;
        var effective = Math.Max(0, masteryScore - bands * 25);
        if (masteryScore >= 100) { effective = 100; bands = 0; }
        return (Name(effective), effective, bands);
    }
}

/// <summary>
/// Journeys (F-012/F-043): a resit opens a new active journey and the previous ones stay
/// readable for comparison. Starting a journey never overwrites academic history.
/// </summary>
public interface ICompanionJourneyService
{
    Task<CompanionJourney> GetCurrentAsync(string userId, CancellationToken ct);

    /// <summary>Starts a new journey (optionally subtest-focused) and closes the previous active one.</summary>
    Task<CompanionJourney> StartAsync(string userId, string label, DateOnly? examDate,
        IReadOnlyList<string>? focusSubtests, CancellationToken ct);

    Task<IReadOnlyList<CompanionJourney>> GetHistoryAsync(string userId, CancellationToken ct);
}

public sealed class CompanionJourneyService(LearnerDbContext db, TimeProvider clock) : ICompanionJourneyService
{
    public async Task<CompanionJourney> GetCurrentAsync(string userId, CancellationToken ct)
        => await db.CompanionJourneys.AsNoTracking()
            .Where(j => j.UserId == userId && j.IsActive)
            .OrderByDescending(j => j.StartedAt)
            .FirstOrDefaultAsync(ct)
            ?? new CompanionJourney { Id = string.Empty, UserId = userId, Label = "current preparation" };

    public async Task<CompanionJourney> StartAsync(string userId, string label, DateOnly? examDate,
        IReadOnlyList<string>? focusSubtests, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var current = await db.CompanionJourneys
            .Where(j => j.UserId == userId && j.IsActive)
            .ToListAsync(ct);
        foreach (var j in current)
        {
            j.IsActive = false;
            j.EndedAt = now;
            j.UpdatedAt = now;
        }
        var journey = new CompanionJourney
        {
            Id = Guid.NewGuid().ToString("N"),
            UserId = userId,
            Label = label.Length > 128 ? label[..128] : label,
            TargetExamDate = examDate,
            FocusSubtestsJson = JsonSerializer.Serialize(focusSubtests ?? []),
            StartedAt = now,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.CompanionJourneys.Add(journey);
        await db.SaveChangesAsync(ct);
        return journey;
    }

    public async Task<IReadOnlyList<CompanionJourney>> GetHistoryAsync(string userId, CancellationToken ct)
        => await db.CompanionJourneys.AsNoTracking()
            .Where(j => j.UserId == userId)
            .OrderByDescending(j => j.StartedAt)
            .Take(20)
            .ToListAsync(ct);
}

/// <summary>
/// Study availability (F-009): per-weekday minutes, shift days and travel mode. The planner
/// (Wave 1-PLANNER) and next-best-action engine read this before fitting tasks into days.
/// </summary>
public interface ICompanionAvailabilityService
{
    Task<CompanionAvailability> GetAsync(string userId, CancellationToken ct);

    Task<CompanionAvailability> UpsertAsync(string userId, int[]? dailyMinutes, int[]? nightShiftDays,
        int[]? longDayShiftDays, bool? travelMode, int? travelMinutesPerDay, DateOnly? travelUntil,
        string? preferredStudyTime, CancellationToken ct);

    /// <summary>Study minutes available TODAY, honouring shifts and travel mode.</summary>
    Task<int> MinutesAvailableOnAsync(string userId, DateOnly date, CancellationToken ct);
}

public sealed class CompanionAvailabilityService(
    LearnerDbContext db,
    TimeProvider clock,
    ICompanionCalendarService? calendar = null) : ICompanionAvailabilityService
{
    public async Task<CompanionAvailability> GetAsync(string userId, CancellationToken ct)
        => await db.CompanionAvailabilities.FindAsync([userId], ct)
           ?? new CompanionAvailability { UserId = userId };

    public async Task<CompanionAvailability> UpsertAsync(string userId, int[]? dailyMinutes, int[]? nightShiftDays,
        int[]? longDayShiftDays, bool? travelMode, int? travelMinutesPerDay, DateOnly? travelUntil,
        string? preferredStudyTime, CancellationToken ct)
    {
        var row = await db.CompanionAvailabilities.FirstOrDefaultAsync(a => a.UserId == userId, ct);
        if (row is null)
        {
            row = new CompanionAvailability { UserId = userId };
            db.CompanionAvailabilities.Add(row);
        }
        if (dailyMinutes is { Length: 7 })
        {
            if (dailyMinutes.Any(m => m is < 0 or > 600))
                throw new ArgumentException("dailyMinutes must be 7 values between 0 and 600.");
            row.DailyMinutesJson = JsonSerializer.Serialize(dailyMinutes);
        }
        if (nightShiftDays is not null)
        {
            if (nightShiftDays.Any(d => d is < 0 or > 6))
                throw new ArgumentException("nightShiftDays must be weekday indices 0-6 (Monday=0).");
            row.NightShiftDaysJson = JsonSerializer.Serialize(nightShiftDays.Distinct().OrderBy(d => d));
        }
        if (longDayShiftDays is not null)
        {
            if (longDayShiftDays.Any(d => d is < 0 or > 6))
                throw new ArgumentException("longDayShiftDays must be weekday indices 0-6 (Monday=0).");
            row.LongDayShiftDaysJson = JsonSerializer.Serialize(longDayShiftDays.Distinct().OrderBy(d => d));
        }
        if (travelMode is not null) row.TravelMode = travelMode.Value;
        if (travelMinutesPerDay is not null)
        {
            if (travelMinutesPerDay is < 0 or > 600)
                throw new ArgumentException("travelMinutesPerDay must be between 0 and 600.");
            row.TravelModeMinutesPerDay = travelMinutesPerDay.Value;
        }
        if (travelUntil is not null) row.TravelUntil = travelUntil;
        if (preferredStudyTime is not null)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(preferredStudyTime, @"^([01]\d|2[0-3]):[0-5]\d$"))
                throw new ArgumentException("preferredStudyTime must be hh:mm (24h).");
            row.PreferredStudyTime = preferredStudyTime;
        }
        row.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return row;
    }

    public async Task<int> MinutesAvailableOnAsync(string userId, DateOnly date, CancellationToken ct)
    {
        var declared = await DeclaredMinutesOnAsync(userId, date, ct);
        if (declared <= 0 || calendar is null) return declared;

        // A connected Google Calendar can only SHRINK the day (F-117): busy time never adds study time.
        var busy = await calendar.BusyMinutesOnAsync(userId, date, ct);
        return CompanionCalendarCapacity.Apply(declared, busy);
    }

    private async Task<int> DeclaredMinutesOnAsync(string userId, DateOnly date, CancellationToken ct)
    {
        var row = await GetAsync(userId, ct);
        var index = ((int)date.DayOfWeek + 6) % 7; // Monday=0
        if (row.TravelMode) return row.TravelModeMinutesPerDay;
        // No saved week: any day takes any task (the shift days below still apply).
        var minutes = row.DeclaredWeek() is { } week ? week[index] : 24 * 60;
        var nights = JsonSerializer.Deserialize<int[]>(row.NightShiftDaysJson) ?? [];
        var longDays = JsonSerializer.Deserialize<int[]>(row.LongDayShiftDaysJson) ?? [];
        if (nights.Contains(index)) return 0; // night shift: recovery day, not a study day
        if (longDays.Contains(index)) return minutes / 2; // long day shift: halve the capacity
        return minutes;
    }
}
