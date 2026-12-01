using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// EF Core / PostgreSQL implementation of <see cref="IPlacementSessionStore"/>. A session is one
/// jsonb document (the serialized <see cref="PlacementSessionState"/>) in <c>PlacementEngineSessions</c>,
/// guarded by an integer <c>Version</c> used as a compare-and-swap counter, exactly like the original
/// engine's sessions table. Scoped: it shares the request's DbContext.
///
/// <para>
/// The change tracker is never left holding a row: reads are AsNoTracking, writes are
/// ExecuteUpdate / ExecuteDelete, and the two inserts detach the entity they added. A non-relational
/// provider (the InMemory development option) has no ExecuteUpdate, so it takes a tracked
/// load-compare-save path that is detached again afterwards; production (Npgsql) always takes the
/// single-statement path.
/// </para>
/// </summary>
public sealed class EfPlacementSessionStore : IPlacementSessionStore
{
    private const string StatusOpen = "open";
    private const string StatusComplete = "complete";
    private const int MaxSessionIdLength = 64;
    private const int MaxCandidateUidLength = 128;
    private const int MaxFlagSessionIdLength = 64;
    private const int MaxFlagTaskIdLength = 64;
    private const int MaxFlagTypeLength = 64;
    private const int MaxFlagModuleLength = 16;
    private const int MaxFlagDetailsLength = 2000;

    private readonly LearnerDbContext _db;

    public EfPlacementSessionStore(LearnerDbContext db)
    {
        _db = db;
    }

    public async Task<PlacementLoadedSession?> GetAsync(string sessionId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return null;

        var row = await _db.PlacementEngineSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == sessionId, ct);
        if (row == null) return null;

        PlacementSessionState? state;
        try
        {
            state = PlacementJson.Deserialize<PlacementSessionState>(row.DataJson);
        }
        catch (System.Text.Json.JsonException)
        {
            throw PlacementEngineException.Unavailable("The stored placement session could not be read");
        }
        if (state == null)
        {
            throw PlacementEngineException.Unavailable("The stored placement session could not be read");
        }
        return new PlacementLoadedSession(state, row.Version);
    }

    public async Task CreateAsync(PlacementSessionState session, CancellationToken ct)
    {
        var id = session.SessionId;
        if (string.IsNullOrWhiteSpace(id) || id.Length > MaxSessionIdLength)
        {
            throw PlacementEngineException.Invalid("A valid session id is required");
        }
        if (string.IsNullOrWhiteSpace(session.CandidateUid) || session.CandidateUid.Length > MaxCandidateUidLength)
        {
            throw PlacementEngineException.Invalid("A valid candidate id is required");
        }

        var alreadyThere = await _db.PlacementEngineSessions
            .AsNoTracking()
            .AnyAsync(x => x.Id == id, ct);
        if (alreadyThere)
        {
            throw PlacementEngineException.Conflict("A placement session with this id already exists");
        }

        var now = DateTimeOffset.UtcNow;
        var hasResult = HasFullResult(session);
        var row = new PlacementEngineSession
        {
            Id = id,
            CandidateUid = session.CandidateUid,
            DataJson = PlacementJson.Serialize(session),
            Version = 1,
            CreatedAt = ParseTimestamp(session.CreatedAt, now),
            UpdatedAt = now,
            HasResult = hasResult,
            Status = hasResult ? StatusComplete : StatusOpen,
        };

        _db.PlacementEngineSessions.Add(row);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A concurrent create with the same id lands here (primary key violation).
            _db.Entry(row).State = EntityState.Detached;
            var duplicate = false;
            try
            {
                duplicate = await _db.PlacementEngineSessions.AsNoTracking().AnyAsync(x => x.Id == id, ct);
            }
            catch (Exception)
            {
                duplicate = false;
            }
            if (duplicate)
            {
                throw PlacementEngineException.Conflict("A placement session with this id already exists");
            }
            throw;
        }
        finally
        {
            // Whatever happened, the context must not keep tracking the inserted row.
            _db.Entry(row).State = EntityState.Detached;
        }
    }

    public async Task SaveAsync(PlacementSessionState session, long expectedVersion, CancellationToken ct)
    {
        var id = session.SessionId;
        var json = PlacementJson.Serialize(session);
        var now = DateTimeOffset.UtcNow;
        var hasResult = HasFullResult(session);
        var status = hasResult ? StatusComplete : StatusOpen;
        var newVersion = expectedVersion + 1;

        if (!_db.Database.IsRelational())
        {
            await SaveTrackedAsync(id, json, expectedVersion, newVersion, now, hasResult, status, ct);
            return;
        }

        // Compare-and-swap in one statement: the row is rewritten only while its stored version is
        // still the one this request read. Zero rows means somebody else saved first (or the row is gone).
        var affected = await _db.PlacementEngineSessions
            .Where(x => x.Id == id && x.Version == expectedVersion)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.DataJson, _ => json)
                .SetProperty(x => x.Version, _ => newVersion)
                .SetProperty(x => x.UpdatedAt, _ => now)
                .SetProperty(x => x.HasResult, _ => hasResult)
                .SetProperty(x => x.Status, _ => status),
                ct);
        if (affected == 0)
        {
            throw PlacementEngineException.Conflict("Session was updated concurrently - please retry");
        }
    }

    public async Task<bool> DeleteAsync(string sessionId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return false;

        if (!_db.Database.IsRelational())
        {
            var tracked = await _db.PlacementEngineSessions.FirstOrDefaultAsync(x => x.Id == sessionId, ct);
            if (tracked == null) return false;
            _db.PlacementEngineSessions.Remove(tracked);
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            finally
            {
                _db.Entry(tracked).State = EntityState.Detached;
            }
            return true;
        }

        var deleted = await _db.PlacementEngineSessions
            .Where(x => x.Id == sessionId)
            .ExecuteDeleteAsync(ct);
        return deleted > 0;
    }

    public async Task<IReadOnlyList<PlacementSessionState>> ListForCandidateAsync(
        string candidateUid, int take, CancellationToken ct)
    {
        var result = new List<PlacementSessionState>();
        if (string.IsNullOrWhiteSpace(candidateUid) || take <= 0) return result;

        var documents = await _db.PlacementEngineSessions
            .AsNoTracking()
            .Where(x => x.CandidateUid == candidateUid)
            .OrderByDescending(x => x.CreatedAt)
            .Take(take)
            .Select(x => x.DataJson)
            .ToListAsync(ct);

        foreach (var json in documents)
        {
            var state = TryDeserialize(json);
            if (state != null) result.Add(state);
        }
        return result;
    }

    public async Task<IReadOnlyList<PlacementSessionState>> ListAllAsync(CancellationToken ct)
    {
        var result = new List<PlacementSessionState>();

        var documents = await _db.PlacementEngineSessions
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => x.DataJson)
            .ToListAsync(ct);

        foreach (var json in documents)
        {
            var state = TryDeserialize(json);
            if (state != null) result.Add(state);
        }
        return result;
    }

    public async Task<IReadOnlyList<PlacementSessionState>> ListUpdatedSinceAsync(
        DateTimeOffset since, CancellationToken ct)
    {
        var result = new List<PlacementSessionState>();
        var sinceUtc = since.ToUniversalTime();

        var documents = await _db.PlacementEngineSessions
            .AsNoTracking()
            .Where(x => x.UpdatedAt >= sinceUtc)
            .OrderByDescending(x => x.UpdatedAt)
            .Select(x => x.DataJson)
            .ToListAsync(ct);

        foreach (var json in documents)
        {
            var state = TryDeserialize(json);
            if (state != null) result.Add(state);
        }
        return result;
    }

    public async Task<int> ResolveReviewFlagsAsync(string sessionId, string? taskId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return 0;
        var task = string.IsNullOrWhiteSpace(taskId) ? null : taskId;

        if (!_db.Database.IsRelational())
        {
            var tracked = await _db.PlacementEngineReviewFlags
                .Where(x => x.SessionId == sessionId && (task == null || x.TaskId == task))
                .ToListAsync(ct);
            _db.PlacementEngineReviewFlags.RemoveRange(tracked);
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            finally
            {
                foreach (var row in tracked) _db.Entry(row).State = EntityState.Detached;
            }
            return tracked.Count;
        }

        return await _db.PlacementEngineReviewFlags
            .Where(x => x.SessionId == sessionId && (task == null || x.TaskId == task))
            .ExecuteDeleteAsync(ct);
    }

    public Task<int> DeleteReviewFlagsForSessionAsync(string sessionId, CancellationToken ct) =>
        ResolveReviewFlagsAsync(sessionId, null, ct);

    public async Task PushReviewFlagAsync(PlacementReviewFlag flag, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var row = new PlacementEngineReviewFlag
        {
            Id = "rq_" + Guid.NewGuid().ToString("N")[..16],
            SessionId = Clip(flag.SessionId, MaxFlagSessionIdLength),
            TaskId = string.IsNullOrWhiteSpace(flag.TaskId) ? null : Clip(flag.TaskId, MaxFlagTaskIdLength),
            FlagType = Clip(flag.FlagType, MaxFlagTypeLength),
            Module = Clip(flag.Module, MaxFlagModuleLength),
            Details = Clip(flag.Details, MaxFlagDetailsLength),
            CreatedAt = ParseTimestamp(flag.Timestamp, now),
        };

        _db.PlacementEngineReviewFlags.Add(row);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        finally
        {
            _db.Entry(row).State = EntityState.Detached;
        }
    }

    public async Task<IReadOnlyList<PlacementReviewFlag>> ListReviewFlagsAsync(CancellationToken ct)
    {
        var rows = await _db.PlacementEngineReviewFlags
            .AsNoTracking()
            .OrderBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .ToListAsync(ct);

        var result = new List<PlacementReviewFlag>(rows.Count);
        foreach (var row in rows)
        {
            result.Add(new PlacementReviewFlag
            {
                SessionId = row.SessionId,
                TaskId = row.TaskId,
                FlagType = row.FlagType,
                Module = row.Module,
                Details = row.Details,
                Timestamp = row.CreatedAt.ToString("o", CultureInfo.InvariantCulture),
            });
        }
        return result;
    }

    public async Task<bool> ReviewFlagExistsAsync(string sessionId, string flagType, CancellationToken ct)
    {
        return await _db.PlacementEngineReviewFlags
            .AsNoTracking()
            .AnyAsync(x => x.SessionId == sessionId && x.FlagType == flagType, ct);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    /// <summary>Non-relational path (InMemory development provider): tracked load, version check, save,
    /// detach. Same conflict semantics as the single-statement path.</summary>
    private async Task SaveTrackedAsync(
        string id, string json, long expectedVersion, long newVersion,
        DateTimeOffset now, bool hasResult, string status, CancellationToken ct)
    {
        var row = await _db.PlacementEngineSessions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null || row.Version != expectedVersion)
        {
            if (row != null) _db.Entry(row).State = EntityState.Detached;
            throw PlacementEngineException.Conflict("Session was updated concurrently - please retry");
        }

        row.DataJson = json;
        row.Version = newVersion;
        row.UpdatedAt = now;
        row.HasResult = hasResult;
        row.Status = status;
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        finally
        {
            _db.Entry(row).State = EntityState.Detached;
        }
    }

    /// <summary>True when the stored report is a finished result: the complete test's profile or the result of a
    /// stand-alone skill test (a progress report does not count).</summary>
    private static bool HasFullResult(PlacementSessionState session) =>
        PlacementAssessmentService.IsResultProfile(session.ResultReport);

    private static PlacementSessionState? TryDeserialize(string json)
    {
        try
        {
            return PlacementJson.Deserialize<PlacementSessionState>(json);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Parses an RFC 3339 timestamp to UTC (Npgsql only accepts offset 0); falls back to
    /// <paramref name="fallback"/> when the text is empty or not a date.</summary>
    private static DateTimeOffset ParseTimestamp(string? text, DateTimeOffset fallback)
    {
        if (!string.IsNullOrWhiteSpace(text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return parsed.ToUniversalTime();
        }
        return fallback;
    }

    private static string Clip(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= max ? value : value.Substring(0, max);
    }
}
