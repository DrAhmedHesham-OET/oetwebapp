using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Common;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Recalls;

/// <summary>
/// Listening Recalls "Resume Learning" (owner brief 28 Nov 2026). Each learner's saved place and unique studied words
/// per recall set, stored on the server so web, iOS, Android, Windows and macOS show the same position.
/// <list type="bullet">
/// <item>Words are identified by term id only. Order, totals and "next" are computed live from the words the learner
/// can access now, in the catalogue's own (Term, Id) order, so locked words are never counted or shown and saved
/// history survives expired access, added, corrected, merged or deleted words.</item>
/// <item>Counting is "studied", never "mastered": one row per (learner, set, word), so replays never inflate it.</item>
/// <item>Writes are idempotent. One device's writes are ordered by its own save counter; across devices by server time
/// (the client sends only how long ago the action happened), so a queued write from another device can neither move a
/// newer place back nor undo a reset.</item>
/// </list>
/// No AI and no credits are involved.
/// </summary>
public sealed class RecallProgressService(LearnerDbContext db, VocabularyService vocabulary)
{
    private const string ExamType = "oet";
    private const int MaxPageSize = 500;

    // Two actions closer together than network jitter are treated as in order.
    private static readonly TimeSpan OrderTolerance = TimeSpan.FromSeconds(2);
    // Guard against a broken client clock overflowing the date arithmetic.
    private const long MaxAgeMs = 10L * 365 * 24 * 60 * 60 * 1000;

    public static class Kinds
    {
        public const string Audio = "audio";
        public const string Spelling = "spelling";
        /// <summary>A mini spelling test answer: the words are random, so it counts the word and never moves the saved
        /// place (owner decision 28 Nov 2026).</summary>
        public const string SpellingTest = "spelling_test";
        public const string Marked = "marked";
        public const string Bookmark = "bookmark";
        public const string BookmarkUndo = "bookmark_undo";
        public static readonly IReadOnlyList<string> All = [Audio, Spelling, SpellingTest, Marked, Bookmark, BookmarkUndo];
    }

    private sealed record WordKey(string Id, string Term);

    /// <summary>When and where a study action happened, for ordering it against the saved place.</summary>
    private sealed record Moment(DateTimeOffset At, string? DeviceId, long Seq);

    public async Task<RecallProgressOverviewResponse> GetOverviewAsync(string userId, bool fullAccess, CancellationToken ct)
    {
        if (!Tunables.RecallResumeLearningEnabled.Value)
            return new RecallProgressOverviewResponse(false, fullAccess, []);

        var sets = await SetsAsync(ct);
        var rows = await db.RecallStudyProgress.AsNoTracking()
            .Where(p => p.UserId == userId)
            .ToListAsync(ct);

        var result = new List<RecallSetProgressResponse>(sets.Count);
        foreach (var set in sets)
        {
            var code = set.Code.ToLowerInvariant();
            var (summary, _) = await SummariseAsync(userId, set, rows.FirstOrDefault(r => r.SetCode == code), fullAccess, ct);
            // Only ids of words the learner can access now; locked history stays on the server.
            var studiedIds = await AccessibleStudied(userId, code, fullAccess).Select(t => t.Id).ToListAsync(ct);
            result.Add(summary with { StudiedTermIds = studiedIds });
        }

        return new RecallProgressOverviewResponse(true, fullAccess, result);
    }

    /// <summary>The next word to study in a set and the catalogue page it is on.</summary>
    public async Task<RecallResumeResponse> GetResumeAsync(
        string userId, string setCode, int pageSize, bool fullAccess, CancellationToken ct)
    {
        EnsureEnabled();
        var set = await RequireSetAsync(setCode, ct);
        var code = set.Code.ToLowerInvariant();
        var row = await db.RecallStudyProgress.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId && p.SetCode == code, ct);
        var (summary, next) = await SummariseAsync(userId, set, row, fullAccess, ct);
        if (next is null) return new RecallResumeResponse(summary, null, 1);

        // Position inside the full catalogue list of the set (locked words are listed there too).
        var nextId = next.Id;
        var nextTerm = next.Term;
        var before = await VocabularyService.CatalogScope(db, ExamType, code, userId)
            .CountAsync(t => t.Term.CompareTo(nextTerm) < 0 || (t.Term == nextTerm && t.Id.CompareTo(nextId) < 0), ct);
        var size = Math.Clamp(pageSize, 1, MaxPageSize);
        return new RecallResumeResponse(summary, summary.Next, before / size + 1);
    }

    /// <summary>Record one study action or bookmark change. Safe to repeat.</summary>
    public async Task<RecallStudyEventResponse> RecordAsync(
        string userId, RecallStudyEventRequest request, bool fullAccess, CancellationToken ct)
    {
        var termId = request.TermId?.Trim();
        var kind = request.Kind?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(termId))
            throw ApiException.Validation("TERM_ID_REQUIRED", "Term id is required.");
        if (kind is null || !Kinds.All.Contains(kind))
            throw ApiException.Validation("INVALID_STUDY_KIND", $"Kind must be one of: {string.Join(", ", Kinds.All)}.");
        if (!Tunables.RecallResumeLearningEnabled.Value) return Skipped("disabled");
        // A page or offline queue from before a duplicate merge: the action belongs to the kept word.
        termId = await RecallMergedForms.CurrentIdAsync(db, termId, ct);

        // The age is fixed on arrival, so a retry after a concurrent write keeps the same action time.
        var now = DateTimeOffset.UtcNow;
        var deviceId = request.DeviceId is { Length: > 0 and <= 64 } id ? id : null;
        var moment = new Moment(
            now - TimeSpan.FromMilliseconds(Math.Clamp(request.AgeMs, 0, MaxAgeMs)), deviceId, request.Seq);

        return await RetryOnConflictAsync(
            () => ApplyAsync(userId, termId, request.SetCode, kind, moment, now, fullAccess, ct));
    }

    /// <summary>Clear the saved place and studied words of ONE set. Favourites and spelling history are untouched.</summary>
    public async Task<RecallSetProgressResponse> ResetAsync(string userId, string setCode, bool fullAccess, CancellationToken ct)
    {
        EnsureEnabled();
        var set = await RequireSetAsync(setCode, ct);
        return await RetryOnConflictAsync(() => ResetOnceAsync(userId, set, fullAccess, ct));
    }

    /// <summary>Two devices writing at once: the unique indexes and the version token reject the loser, which re-reads.</summary>
    private async Task<T> RetryOnConflictAsync<T>(Func<Task<T>> write)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await write();
            }
            catch (DbUpdateException) when (attempt < 3)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<RecallSetProgressResponse> ResetOnceAsync(
        string userId, RecallSetSummaryResponse set, bool fullAccess, CancellationToken ct)
    {
        var code = set.Code.ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await db.RecallStudyProgress.FirstOrDefaultAsync(p => p.UserId == userId && p.SetCode == code, ct);
        if (row is null)
        {
            row = NewRow(userId, code, now);
            db.RecallStudyProgress.Add(row);
        }

        MovePointer(row, null, null, null);
        ClearBookmark(row);
        row.ResetAt = now;
        row.PointerAt = now;
        row.PointerDeviceId = null;
        row.PointerDeviceSeq = 0;
        row.Version++;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await db.RecallStudiedTerms.Where(s => s.UserId == userId && s.SetCode == code).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);

        var (summary, _) = await SummariseAsync(userId, set, row, fullAccess, ct);
        return summary with { StudiedTermIds = [] };
    }

    private async Task<RecallStudyEventResponse> ApplyAsync(
        string userId, string termId, string? requestedSet, string kind,
        Moment moment, DateTimeOffset now, bool fullAccess, CancellationToken ct)
    {
        var term = await db.VocabularyTerms.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == termId && t.Status == "active", ct);
        if (term is null) return Skipped("not_found");
        var codes = ParseCodes(term.RecallSetCodesJson);
        if (codes.Count == 0) return Skipped("not_recall_word");
        if (!fullAccess && !term.IsFreePreview) return Skipped("locked");
        var allowed = await db.UserRecallSetAccesses.AsNoTracking()
            .Where(x => x.UserId == userId)
            .Select(x => x.RecallSetCode.ToLower())
            .ToListAsync(ct);
        if (allowed.Count > 0 && !codes.Any(allowed.Contains)) return Skipped("locked");

        // The set being browsed when the word belongs to it; otherwise (All, Free Preview, spelling test, queue) the
        // word's most recently studied set, then its first set in display order.
        var sets = await SetsAsync(ct);
        var visible = sets.Select(s => s.Code.ToLowerInvariant()).ToList();
        var code = requestedSet?.Trim().ToLowerInvariant();
        if (code is null || !codes.Contains(code) || !visible.Contains(code))
        {
            var candidates = visible.Where(codes.Contains).ToList();
            if (allowed.Count > 0 && candidates.Any(allowed.Contains)) candidates = candidates.Where(allowed.Contains).ToList();
            if (candidates.Count == 0) return Skipped("not_recall_word");
            code = await db.RecallStudyProgress.AsNoTracking()
                       .Where(p => p.UserId == userId && candidates.Contains(p.SetCode) && p.LastStudiedAt != null)
                       .OrderByDescending(p => p.LastStudiedAt)
                       .Select(p => p.SetCode)
                       .FirstOrDefaultAsync(ct)
                   ?? candidates[0];
        }

        var set = sets.First(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase));
        var row = await db.RecallStudyProgress.FirstOrDefaultAsync(p => p.UserId == userId && p.SetCode == code, ct);
        if (row?.ResetAt is { } resetAt && moment.At <= resetAt) return Skipped("before_reset");

        var studied = await db.RecallStudiedTerms
            .FirstOrDefaultAsync(s => s.UserId == userId && s.SetCode == code && s.TermId == term.Id, ct);
        var isCurrentBookmark = row is not null && row.BookmarkTermId == term.Id && row.LastTermId == term.Id;
        string? removedTermId = null;

        if (kind == Kinds.BookmarkUndo)
        {
            // Only while the bookmark is still the saved place; anything studied since wins.
            if (row is null || !isCurrentBookmark || !IsNewer(row, moment)) return Skipped("not_bookmarked");
            if (row.BookmarkAddedStudy && studied is not null)
            {
                db.RecallStudiedTerms.Remove(studied);
                removedTermId = studied.TermId;
            }

            MovePointer(row, row.BookmarkPreviousTermId, row.BookmarkPreviousSortKey, row.BookmarkPreviousStudiedAt);
            ClearBookmark(row);
            Stamp(row, moment);
        }
        else
        {
            if (row is null)
            {
                row = NewRow(userId, code, now);
                db.RecallStudyProgress.Add(row);
            }

            var added = studied is null;
            if (added)
            {
                db.RecallStudiedTerms.Add(new RecallStudiedTerm
                {
                    Id = Guid.NewGuid().ToString("N"),
                    UserId = userId,
                    SetCode = code,
                    TermId = term.Id,
                    FirstStudiedAt = moment.At,
                });
            }

            var newest = kind != Kinds.SpellingTest && IsNewer(row, moment);
            if (kind == Kinds.Bookmark)
            {
                // A repeated bookmark keeps the original undo target.
                if (newest && !isCurrentBookmark)
                {
                    var standingId = row.BookmarkTermId == row.LastTermId ? row.BookmarkTermId : null;
                    if (standingId is null)
                    {
                        row.BookmarkPreviousTermId = row.LastTermId;
                        row.BookmarkPreviousSortKey = row.LastTermSortKey;
                        row.BookmarkPreviousStudiedAt = row.LastStudiedAt;
                    }
                    else if (row.BookmarkAddedStudy)
                    {
                        // Moving the bookmark takes back the mark it added; undo still returns to the place before it.
                        var old = await db.RecallStudiedTerms.FirstOrDefaultAsync(
                            s => s.UserId == userId && s.SetCode == code && s.TermId == standingId, ct);
                        if (old is not null)
                        {
                            db.RecallStudiedTerms.Remove(old);
                            removedTermId = old.TermId;
                        }
                    }

                    row.BookmarkAddedStudy = added;
                    row.BookmarkTermId = term.Id;
                    MovePointer(row, term.Id, term.Term, moment.At);
                    Stamp(row, moment);
                }
            }
            else if (newest)
            {
                // A real study makes this the saved place in its own right: no bookmark is left to undo.
                ClearBookmark(row);
                MovePointer(row, term.Id, term.Term, moment.At);
                Stamp(row, moment);
            }
            else if (row.BookmarkTermId == term.Id)
            {
                // A genuine study of the bookmarked word that does not move the place (older, or a spelling test):
                // undo must no longer remove it.
                row.BookmarkAddedStudy = false;
            }
        }

        row.Version++;
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        var (summary, _) = await SummariseAsync(userId, set, row, fullAccess, ct);
        return new RecallStudyEventResponse(true, null, summary, removedTermId);
    }

    /// <summary>The set's catalogue words this learner can open.</summary>
    private IQueryable<VocabularyTerm> Accessible(string userId, string setCode, bool fullAccess)
    {
        var query = VocabularyService.CatalogScope(db, ExamType, setCode, userId);
        return fullAccess ? query : query.Where(t => t.IsFreePreview);
    }

    private IQueryable<VocabularyTerm> AccessibleStudied(string userId, string setCode, bool fullAccess)
    {
        var studiedRows = db.RecallStudiedTerms.Where(s => s.UserId == userId && s.SetCode == setCode);
        return Accessible(userId, setCode, fullAccess).Where(t => studiedRows.Any(s => s.TermId == t.Id));
    }

    private async Task<(RecallSetProgressResponse Summary, WordKey? Next)> SummariseAsync(
        string userId, RecallSetSummaryResponse set, RecallStudyProgress? row, bool fullAccess, CancellationToken ct)
    {
        var code = set.Code.ToLowerInvariant();
        var accessible = Accessible(userId, code, fullAccess);
        var studiedRows = db.RecallStudiedTerms.Where(s => s.UserId == userId && s.SetCode == code);

        var total = await accessible.CountAsync(ct);
        var studied = total == 0 ? 0 : await AccessibleStudied(userId, code, fullAccess).CountAsync(ct);

        var ordered = accessible.OrderBy(t => t.Term).ThenBy(t => t.Id);
        WordKey? last = null;
        WordKey? next = null;
        var state = "empty";

        if (total > 0)
        {
            var lastId = row?.LastTermId;
            if (lastId is not null)
            {
                last = await accessible.Where(t => t.Id == lastId)
                    .Select(t => new WordKey(t.Id, t.Term))
                    .FirstOrDefaultAsync(ct);

                // The nearest surviving word after the saved one, even if the saved one is gone or locked.
                var anchor = last?.Term ?? row!.LastTermSortKey ?? string.Empty;
                next = await ordered
                    .Where(t => t.Term.CompareTo(anchor) > 0 || (t.Term == anchor && t.Id.CompareTo(lastId) > 0))
                    .Select(t => new WordKey(t.Id, t.Term))
                    .FirstOrDefaultAsync(ct);
            }

            state = studied >= total ? "review" : lastId is null ? "start" : "resume";

            // First visit, or the end of the set with gaps left: the first unstudied word.
            if (next is null && state != "review")
            {
                next = await ordered
                    .Where(t => !studiedRows.Any(s => s.TermId == t.Id))
                    .Select(t => new WordKey(t.Id, t.Term))
                    .FirstOrDefaultAsync(ct);
            }

            next ??= await ordered.Select(t => new WordKey(t.Id, t.Term)).FirstOrDefaultAsync(ct);
        }

        var summary = new RecallSetProgressResponse(
            SetCode: code,
            Label: set.ShortLabel,
            SortOrder: set.SortOrder,
            Total: total,
            Studied: studied,
            State: state,
            LastStudied: Word(last),
            Next: Word(next),
            LastStudiedAt: row?.LastStudiedAt,
            BookmarkTermId: last is not null && row?.BookmarkTermId == last.Id ? last.Id : null,
            Version: row?.Version ?? 0,
            StudiedTermIds: null);
        return (summary, next);
    }

    private Task<IReadOnlyList<RecallSetSummaryResponse>> SetsAsync(CancellationToken ct)
        => vocabulary.GetRecallSetDefinitionsAsync(ExamCodes.DefaultCode, ct);

    private async Task<RecallSetSummaryResponse> RequireSetAsync(string setCode, CancellationToken ct)
        => (await SetsAsync(ct)).FirstOrDefault(s => string.Equals(s.Code, setCode?.Trim(), StringComparison.OrdinalIgnoreCase))
           ?? throw ApiException.NotFound("RECALL_SET_NOT_FOUND", "Recall set not found.");

    private static void EnsureEnabled()
    {
        if (!Tunables.RecallResumeLearningEnabled.Value)
            throw ApiException.NotFound("RECALL_PROGRESS_DISABLED", "Resume Learning is not available.");
    }

    private static RecallStudyEventResponse Skipped(string reason) => new(false, reason, null, null);

    /// <summary>One device orders its own saves by its counter; across devices the server-derived time decides.</summary>
    private static bool IsNewer(RecallStudyProgress row, Moment moment)
    {
        if (row.PointerAt is not { } pointerAt) return true;
        if (moment.DeviceId is not null && moment.DeviceId == row.PointerDeviceId) return moment.Seq > row.PointerDeviceSeq;
        return moment.At >= pointerAt - OrderTolerance;
    }

    private static void Stamp(RecallStudyProgress row, Moment moment)
    {
        row.PointerAt = row.PointerAt is { } current && current > moment.At ? current : moment.At;
        row.PointerDeviceId = moment.DeviceId;
        row.PointerDeviceSeq = moment.Seq;
    }

    private static RecallProgressWord? Word(WordKey? key)
        => key is null ? null : new RecallProgressWord(key.Id, RecallCanonicalSpelling.Canonical(key.Term));

    private static RecallStudyProgress NewRow(string userId, string setCode, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        UserId = userId,
        SetCode = setCode,
        CreatedAt = now,
        UpdatedAt = now,
    };

    private static void MovePointer(RecallStudyProgress row, string? termId, string? sortKey, DateTimeOffset? studiedAt)
    {
        row.LastTermId = termId;
        row.LastTermSortKey = sortKey;
        row.LastStudiedAt = studiedAt;
    }

    private static void ClearBookmark(RecallStudyProgress row)
    {
        row.BookmarkTermId = null;
        row.BookmarkPreviousTermId = null;
        row.BookmarkPreviousSortKey = null;
        row.BookmarkPreviousStudiedAt = null;
        row.BookmarkAddedStudy = false;
    }

    private static List<string> ParseCodes(string? json)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<string>>(json ?? "[]") ?? [])
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim().ToLowerInvariant())
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

// ── DTOs ────────────────────────────────────────────────────────────────

/// <summary><c>AgeMs</c>: how long ago the action happened on the device (0 when sent at once, larger when it waited
/// in the offline queue); the server derives the action time from its own clock. <c>Seq</c> is the device's own save
/// counter.</summary>
public record RecallStudyEventRequest(
    string? TermId, string? SetCode, string? Kind, long AgeMs = 0, string? DeviceId = null, long Seq = 0);

/// <summary><c>RemovedTermId</c>: a word that is no longer counted as studied (bookmark undone or moved).</summary>
public record RecallStudyEventResponse(
    bool Recorded,
    string? Reason,
    RecallSetProgressResponse? Set,
    string? RemovedTermId);

public record RecallProgressWord(string TermId, string Term);

/// <summary><c>State</c>: start | resume | review | empty. <c>StudiedTermIds</c> is sent by the overview and reset only.</summary>
public record RecallSetProgressResponse(
    string SetCode,
    string Label,
    int SortOrder,
    int Total,
    int Studied,
    string State,
    RecallProgressWord? LastStudied,
    RecallProgressWord? Next,
    DateTimeOffset? LastStudiedAt,
    string? BookmarkTermId,
    long Version,
    IReadOnlyList<string>? StudiedTermIds);

public record RecallProgressOverviewResponse(
    bool Enabled,
    bool FullAccess,
    IReadOnlyList<RecallSetProgressResponse> Sets);

/// <summary><c>Target</c> is null when the set has no word the learner can access.</summary>
public record RecallResumeResponse(RecallSetProgressResponse Set, RecallProgressWord? Target, int Page);
