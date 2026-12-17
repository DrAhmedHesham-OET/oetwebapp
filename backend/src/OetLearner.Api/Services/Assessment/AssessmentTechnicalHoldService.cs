using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Assessment;

/// <summary>
/// Server-authoritative pause for a confirmed technical loading failure during a
/// timed Listening or Reading attempt.
///
/// The hold is stored as paired audit events (no schema change): a started event
/// and an ended event carrying the duration actually paused. At start the
/// attempt's clocks are shifted forward by the bounded hold allowance, so no
/// expiry worker or auto-submit can expire the attempt while content is genuinely
/// unavailable. At end the unused part is trimmed back, so the net extension is
/// exactly the confirmed pause, capped per interruption and per attempt. Shifting
/// StartedAt / PartALockedAt / PartBCTimerPausedAt as well as DeadlineAt keeps
/// Reading's Part A boundary and Part B/C windows aligned with the paused clock.
/// </summary>
public sealed class AssessmentTechnicalHoldService(
    LearnerDbContext db,
    TimeProvider clock)
{
    public const string Listening = "listening";
    public const string Reading = "reading";
    public const string StartedAction = "assessment.technical_hold_started";
    public const string EndedAction = "assessment.technical_hold_ended";

    public sealed record TechnicalHoldState(
        string Kind,
        string AttemptId,
        string? HoldId,
        bool Active,
        DateTimeOffset? StartedAt,
        DateTimeOffset? EndsAt,
        DateTimeOffset? DeadlineAt,
        int PlannedExtensionSeconds,
        int PausedSeconds,
        int CommittedPausedSeconds,
        int MaxTotalSeconds);

    private sealed record HoldEvent(
        string EventId,
        DateTimeOffset OccurredAt,
        bool IsStart,
        string HoldId,
        int PlannedExtensionSeconds,
        int PausedSeconds);

    public static bool TryNormalizeKind(string? value, out string kind)
    {
        kind = (value ?? string.Empty).Trim().ToLowerInvariant();
        return kind is Listening or Reading;
    }

    public async Task<TechnicalHoldState> StartAsync(
        string kind, string attemptId, string userId, string? reason, string? evidence, CancellationToken ct)
    {
        if (!TryNormalizeKind(kind, out var normalized))
            throw ApiException.Validation("technical_hold_kind_invalid", "The attempt type must be listening or reading.");
        var safeReason = Fit(string.IsNullOrWhiteSpace(reason) ? "technical_loading_failure" : reason.Trim(), 64);
        var safeEvidence = Fit(string.IsNullOrWhiteSpace(evidence) ? "client_reported_loading_failure" : evidence.Trim(), 400);
        var now = clock.GetUtcNow();
        var maxTotal = Math.Max(60, Tunables.AssessmentTechnicalHoldMaxTotalSeconds.Value);
        var maxPerHold = Math.Max(30, Tunables.AssessmentTechnicalHoldMaxSeconds.Value);

        if (normalized == Listening)
        {
            var attempt = await db.ListeningAttempts.FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
                ?? throw ApiException.NotFound("listening_attempt_not_found", "Listening attempt was not found.");
            if (attempt.Status != ListeningAttemptStatus.InProgress)
                throw ApiException.Conflict("technical_hold_attempt_not_in_progress", "This attempt has already ended, so a technical hold cannot be started.");
            RefuseAfterTimeRanOut(attempt.DeadlineAt, now);

            var events = await LoadEventsAsync(Listening, attemptId, ct);
            CloseStaleActive(Listening, attemptId, userId, events, now);
            await db.SaveChangesAsync(ct);
            var active = ActiveHold(events);
            var committed = CommittedPausedSeconds(events);
            if (active is not null)
                return new TechnicalHoldState(Listening, attemptId, active.HoldId, true, active.OccurredAt,
                    active.OccurredAt.AddSeconds(active.PlannedExtensionSeconds), attempt.DeadlineAt,
                    active.PlannedExtensionSeconds, committed, committed, maxTotal);

            var planned = Math.Min(maxPerHold, maxTotal - committed);
            if (planned < 30)
                throw ApiException.Conflict("technical_hold_budget_exhausted", "The technical-failure pause allowance for this attempt has been used.");

            var holdId = $"th-{Guid.NewGuid():N}";
            db.AuditEvents.Add(StartEvent(Listening, attemptId, userId, now, holdId, safeReason, safeEvidence, planned));
            var delta = TimeSpan.FromSeconds(planned);
            attempt.StartedAt += delta;
            if (attempt.DeadlineAt is { } deadline) attempt.DeadlineAt = deadline + delta;
            attempt.LastActivityAt = now;
            attempt.RowVersion++;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException)
            {
                throw ApiException.Conflict("technical_hold_attempt_changed", "The attempt changed while the technical hold was starting. Please retry.");
            }
            return new TechnicalHoldState(Listening, attemptId, holdId, true, now, now.AddSeconds(planned),
                attempt.DeadlineAt, planned, committed, committed, maxTotal);
        }
        else
        {
            var attempt = await db.ReadingAttempts.FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
                ?? throw ApiException.NotFound("reading_attempt_not_found", "Reading attempt was not found.");
            if (attempt.Status != ReadingAttemptStatus.InProgress)
                throw ApiException.Conflict("technical_hold_attempt_not_in_progress", "This attempt has already ended, so a technical hold cannot be started.");
            RefuseAfterTimeRanOut(attempt.DeadlineAt, now);
            // Moving StartedAt would reopen a locked Part A, so an exam hold is only possible while Part A is still running.
            // ponytail: no screen requests a Reading hold today; extend Parts B and C on their own if one ever does.
            if (attempt.Mode == ReadingAttemptMode.Exam
                && now >= OetLearner.Api.Services.Reading.ReadingAttemptService.ResolvePartADeadline(attempt, OetLearner.Api.Services.Reading.ReadingAttemptService.ResolvePolicySnapshot(attempt.PolicySnapshotJson)))
                throw ApiException.Conflict("technical_hold_section_closed", "Part A has already closed, so a technical hold cannot be started.");

            var events = await LoadEventsAsync(Reading, attemptId, ct);
            CloseStaleActive(Reading, attemptId, userId, events, now);
            await db.SaveChangesAsync(ct);
            var active = ActiveHold(events);
            var committed = CommittedPausedSeconds(events);
            if (active is not null)
                return new TechnicalHoldState(Reading, attemptId, active.HoldId, true, active.OccurredAt,
                    active.OccurredAt.AddSeconds(active.PlannedExtensionSeconds), attempt.DeadlineAt,
                    active.PlannedExtensionSeconds, committed, committed, maxTotal);

            var planned = Math.Min(maxPerHold, maxTotal - committed);
            if (planned < 30)
                throw ApiException.Conflict("technical_hold_budget_exhausted", "The technical-failure pause allowance for this attempt has been used.");

            var holdId = $"th-{Guid.NewGuid():N}";
            db.AuditEvents.Add(StartEvent(Reading, attemptId, userId, now, holdId, safeReason, safeEvidence, planned));
            var delta = TimeSpan.FromSeconds(planned);
            attempt.StartedAt += delta;
            if (attempt.DeadlineAt is { } deadline) attempt.DeadlineAt = deadline + delta;
            if (attempt.PartALockedAt is { } partALockedAt) attempt.PartALockedAt = partALockedAt + delta;
            if (attempt.PartBCTimerPausedAt is { } partBCTimerPausedAt) attempt.PartBCTimerPausedAt = partBCTimerPausedAt + delta;
            attempt.LastActivityAt = now;
            attempt.RowVersion++;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException)
            {
                throw ApiException.Conflict("technical_hold_attempt_changed", "The attempt changed while the technical hold was starting. Please retry.");
            }
            return new TechnicalHoldState(Reading, attemptId, holdId, true, now, now.AddSeconds(planned),
                attempt.DeadlineAt, planned, committed, committed, maxTotal);
        }
    }

    public async Task<TechnicalHoldState?> EndAsync(
        string kind, string attemptId, string userId, string? holdId, CancellationToken ct)
    {
        if (!TryNormalizeKind(kind, out var normalized)) return null;
        var now = clock.GetUtcNow();
        var maxTotal = Math.Max(60, Tunables.AssessmentTechnicalHoldMaxTotalSeconds.Value);

        if (normalized == Listening)
        {
            var attempt = await db.ListeningAttempts.FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct);
            if (attempt is null) return null;
            var events = await LoadEventsAsync(Listening, attemptId, ct);
            CloseStaleActive(Listening, attemptId, userId, events, now);
            var active = ActiveHold(events);
            var committed = CommittedPausedSeconds(events);
            if (active is null || (!string.IsNullOrWhiteSpace(holdId) && !string.Equals(holdId, active.HoldId, StringComparison.Ordinal)))
            {
                await db.SaveChangesAsync(ct);
                return new TechnicalHoldState(Listening, attemptId, active?.HoldId, active is not null, active?.OccurredAt, active is null ? null : active.OccurredAt.AddSeconds(active.PlannedExtensionSeconds),
                    attempt.DeadlineAt, active?.PlannedExtensionSeconds ?? 0, committed, committed, maxTotal);
            }

            var elapsed = Math.Clamp((int)Math.Floor((now - active.OccurredAt).TotalSeconds), 0, active.PlannedExtensionSeconds);
            var unused = active.PlannedExtensionSeconds - elapsed;
            if (unused > 0)
            {
                var delta = TimeSpan.FromSeconds(unused);
                attempt.StartedAt -= delta;
                if (attempt.DeadlineAt is { } deadline) attempt.DeadlineAt = deadline - delta;
            }
            attempt.LastActivityAt = now;
            attempt.RowVersion++;
            db.AuditEvents.Add(EndEvent(Listening, attemptId, userId, now, active.HoldId, elapsed, unused));
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException)
            {
                throw ApiException.Conflict("technical_hold_attempt_changed", "The attempt changed while the technical hold was ending. Please retry.");
            }
            return new TechnicalHoldState(Listening, attemptId, active.HoldId, false, active.OccurredAt, now,
                attempt.DeadlineAt, active.PlannedExtensionSeconds, committed + elapsed, committed + elapsed, maxTotal);
        }
        else
        {
            var attempt = await db.ReadingAttempts.FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct);
            if (attempt is null) return null;
            var events = await LoadEventsAsync(Reading, attemptId, ct);
            CloseStaleActive(Reading, attemptId, userId, events, now);
            var active = ActiveHold(events);
            var committed = CommittedPausedSeconds(events);
            if (active is null || (!string.IsNullOrWhiteSpace(holdId) && !string.Equals(holdId, active.HoldId, StringComparison.Ordinal)))
            {
                await db.SaveChangesAsync(ct);
                return new TechnicalHoldState(Reading, attemptId, active?.HoldId, active is not null, active?.OccurredAt, active is null ? null : active.OccurredAt.AddSeconds(active.PlannedExtensionSeconds),
                    attempt.DeadlineAt, active?.PlannedExtensionSeconds ?? 0, committed, committed, maxTotal);
            }

            var elapsed = Math.Clamp((int)Math.Floor((now - active.OccurredAt).TotalSeconds), 0, active.PlannedExtensionSeconds);
            var unused = active.PlannedExtensionSeconds - elapsed;
            if (unused > 0)
            {
                var delta = TimeSpan.FromSeconds(unused);
                attempt.StartedAt -= delta;
                if (attempt.DeadlineAt is { } deadline) attempt.DeadlineAt = deadline - delta;
                if (attempt.PartALockedAt is { } partALockedAt) attempt.PartALockedAt = partALockedAt - delta;
                if (attempt.PartBCTimerPausedAt is { } partBCTimerPausedAt) attempt.PartBCTimerPausedAt = partBCTimerPausedAt - delta;
            }
            attempt.LastActivityAt = now;
            attempt.RowVersion++;
            db.AuditEvents.Add(EndEvent(Reading, attemptId, userId, now, active.HoldId, elapsed, unused));
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException)
            {
                throw ApiException.Conflict("technical_hold_attempt_changed", "The attempt changed while the technical hold was ending. Please retry.");
            }
            return new TechnicalHoldState(Reading, attemptId, active.HoldId, false, active.OccurredAt, now,
                attempt.DeadlineAt, active.PlannedExtensionSeconds, committed + elapsed, committed + elapsed, maxTotal);
        }
    }

    // The failure is reported by the learner's own device and cannot be checked here, so a hold may only pause a clock
    // that is still running: it never revives time that has already run out.
    private static void RefuseAfterTimeRanOut(DateTimeOffset? deadline, DateTimeOffset now)
    {
        if (deadline is { } due && now >= due)
            throw ApiException.Conflict("technical_hold_attempt_expired", "The time for this attempt has ended, so a technical hold cannot be started.");
    }

    /// <summary>True when at least one technical hold was recorded for this attempt. Used by the admin recovery gate.</summary>
    public async Task<bool> HasRecordedFailureAsync(string kind, string attemptId, CancellationToken ct)
    {
        if (!TryNormalizeKind(kind, out var normalized)) return false;
        var resourceType = ResourceType(normalized);
        return await db.AuditEvents.AsNoTracking().AnyAsync(
            e => e.ResourceType == resourceType && e.ResourceId == attemptId && e.Action == StartedAction, ct);
    }

    private static string ResourceType(string kind) => kind == Listening ? "listening-attempt" : "reading-attempt";

    private async Task<List<HoldEvent>> LoadEventsAsync(string kind, string attemptId, CancellationToken ct)
    {
        var resourceType = ResourceType(kind);
        var rows = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ResourceType == resourceType && e.ResourceId == attemptId
                && (e.Action == StartedAction || e.Action == EndedAction))
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.Id)
            .Select(e => new { e.Id, e.OccurredAt, e.Action, e.Details })
            .ToListAsync(ct);
        var events = new List<HoldEvent>(rows.Count);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Details)) continue;
            try
            {
                using var doc = JsonDocument.Parse(row.Details);
                var root = doc.RootElement;
                if (!root.TryGetProperty("holdId", out var holdIdEl) || holdIdEl.GetString() is not { Length: > 0 } holdId) continue;
                var planned = root.TryGetProperty("plannedExtensionSeconds", out var plannedEl) && plannedEl.TryGetInt32(out var p) ? Math.Max(0, p) : 0;
                var paused = root.TryGetProperty("pausedSeconds", out var pausedEl) && pausedEl.TryGetInt32(out var s) ? Math.Max(0, s) : 0;
                events.Add(new HoldEvent(row.Id, row.OccurredAt, row.Action == StartedAction, holdId, planned, paused));
            }
            catch (JsonException)
            {
                // Ignore malformed historical audit details; they cannot open a hold.
            }
        }
        return events;
    }

    private static HoldEvent? ActiveHold(List<HoldEvent> events)
    {
        var open = new Dictionary<string, HoldEvent>(StringComparer.Ordinal);
        foreach (var item in events)
        {
            if (item.IsStart) open[item.HoldId] = item;
            else open.Remove(item.HoldId);
        }
        return open.Count == 0 ? null : open.Values.OrderBy(e => e.OccurredAt).Last();
    }

    private static int CommittedPausedSeconds(List<HoldEvent> events)
        => events.Where(e => !e.IsStart).Sum(e => e.PausedSeconds);

    private void CloseStaleActive(string kind, string attemptId, string userId, List<HoldEvent> events, DateTimeOffset now)
    {
        var active = ActiveHold(events);
        if (active is null) return;
        if (now < active.OccurredAt.AddSeconds(active.PlannedExtensionSeconds)) return;
        // The client never came back to end this hold. Keep the full bounded
        // allowance (the clock was already shifted by it) and close the hold so
        // the budget accounting stays exact.
        var ended = new HoldEvent($"tha-end-{active.HoldId}", now, false, active.HoldId, active.PlannedExtensionSeconds, active.PlannedExtensionSeconds);
        events.Add(ended);
        db.AuditEvents.Add(EndEvent(kind, attemptId, userId, now, active.HoldId, active.PlannedExtensionSeconds, 0));
    }

    private static AuditEvent StartEvent(string kind, string attemptId, string userId, DateTimeOffset now, string holdId, string reason, string evidence, int planned)
        => new()
        {
            Id = $"tha-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = userId,
            ActorName = "Learner",
            Action = StartedAction,
            ResourceType = ResourceType(kind),
            ResourceId = attemptId,
            Details = JsonSerializer.Serialize(new { holdId, reason, evidence, plannedExtensionSeconds = planned }),
        };

    private static AuditEvent EndEvent(string kind, string attemptId, string userId, DateTimeOffset now, string holdId, int pausedSeconds, int unusedSeconds)
        => new()
        {
            Id = $"tha-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = userId,
            ActorName = "Learner",
            Action = EndedAction,
            ResourceType = ResourceType(kind),
            ResourceId = attemptId,
            Details = JsonSerializer.Serialize(new { holdId, pausedSeconds, unusedSeconds }),
        };

    private static string Fit(string value, int max) => value.Length <= max ? value : value[..max];
}
