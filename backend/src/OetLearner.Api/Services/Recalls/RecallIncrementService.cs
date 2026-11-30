using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Common;

namespace OetLearner.Api.Services.Recalls;

/// <summary>
/// Adds NEW recall occurrences for one recall set (owner request 1 Dec 2026,
/// <c>docs/LISTENING-RECALLS-WORD-LISTS-2026-12-01.md</c>): each row is a word, how many more times it was
/// recalled, and the date it was last recalled. Unlike the CSV import (which REPLACES a set's count), this ADDS:
/// an existing word (same duplicate key, a merged-away form, or a word the admin chose) gains the count; any other
/// word is created once, as a draft until its audio is recorded. Nothing is counted twice: each applied file is
/// recorded with its date range, and a file whose range overlaps one already applied to that set is refused.
/// Preview and apply run the same plan. No AI call, no learner row is touched.
/// </summary>
public sealed class RecallIncrementService(LearnerDbContext db)
{
    private const string LedgerScope = "recall-increment";
    private const int MaxRows = 2000;

    public static class Outcomes
    {
        public const string Increase = "increase";
        public const string New = "new";
        /// <summary>The word looks like another form of an existing one: the admin says which.</summary>
        public const string Decide = "decide";
        public const string Invalid = "invalid";
    }

    public async Task<RecallIncrementReport> RunAsync(
        RecallIncrementRequest request, bool apply, string adminId, string adminName, CancellationToken ct)
    {
        var rows = request.Rows ?? [];
        if (rows.Count == 0 || rows.Count > MaxRows)
            throw ApiException.Validation("RECALL_INCREMENT_ROWS", $"Send between 1 and {MaxRows} rows.");
        var set = await RequireSetAsync(request.RecallSet, ct);
        var from = rows.Min(r => r.LastDate);
        var to = rows.Max(r => r.LastDate);

        var tx = apply && db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var words = await db.VocabularyTerms.Where(t => t.Status != "archived").ToListAsync(ct);
            words = words.Where(t => IsOet(t.ExamTypeCode)).ToList();
            var recall = words.Where(IsRecall).ToList();
            var setBefore = recall.Sum(t => (long)Occurrences(t).GetValueOrDefault(set));
            var setWordsBefore = recall.Count(t => Occurrences(t).ContainsKey(set));

            var problems = new List<string>();
            var warnings = new List<string>();
            await CheckLedgerAsync(set, from, to, problems, ct);
            var lastBulkImport = await db.IdempotencyRecords.AsNoTracking()
                .Where(r => r.Scope == "admin-vocabulary-import-commit")
                .OrderByDescending(r => r.CreatedAt).Select(r => (DateTimeOffset?)r.CreatedAt).FirstOrDefaultAsync(ct);
            if (lastBulkImport is { } imported && DateOnly.FromDateTime(imported.UtcDateTime) >= from)
                warnings.Add($"A bulk import was committed on {imported:d MMM yyyy}, after this file's first date ({from:d MMM yyyy}). Check it did not already include these occurrences.");
            else if (lastBulkImport is { } earlier)
                warnings.Add($"The last bulk import was on {earlier:d MMM yyyy}, before this file's first date: none of these occurrences were imported by it.");

            var lines = await PlanAsync(set, rows, words, problems, warnings, ct);
            var undecided = lines.Count(l => l.Outcome == Outcomes.Decide);
            if (lines.Any(l => l.Problem is not null)) problems.Add("Some lines need attention (see the line list).");

            var increases = lines.Where(l => l.Outcome == Outcomes.Increase).ToList();
            var created = lines.Where(l => l.Outcome == Outcomes.New).ToList();
            if (apply)
            {
                if (problems.Count > 0 || undecided > 0)
                    throw ApiException.Conflict("RECALL_INCREMENT_NOT_CLEAN",
                        $"Nothing was changed. {string.Join(" ", problems)}{(undecided > 0 ? $" {undecided} word(s) need a decision." : string.Empty)}");
                lines = await ApplyAsync(set, from, to, lines, rows, words, adminId, adminName, ct);
                var after = (await db.VocabularyTerms.AsNoTracking().Where(t => t.Status != "archived").ToListAsync(ct))
                    .Where(t => IsOet(t.ExamTypeCode) && IsRecall(t)).ToList();
                var setAfter = after.Sum(t => (long)Occurrences(t).GetValueOrDefault(set));
                var expected = setBefore + rows.Sum(r => (long)r.Count);
                var duplicates = after.GroupBy(t => RecallCanonicalSpelling.DuplicateKey(t.Term)).Count(g => g.Count() > 1);
                if (setAfter != expected || duplicates > 0)
                    throw ApiException.Conflict("RECALL_INCREMENT_CHECK_FAILED",
                        $"Nothing was changed: expected {expected} occurrences in the set, found {setAfter}; duplicate words: {duplicates}.");
                if (tx is not null) await tx.CommitAsync(ct);
                db.ChangeTracker.Clear();
                return Report(true, set, from, to, rows, lines, setBefore, setAfter, setWordsBefore,
                    after.Count(t => Occurrences(t).ContainsKey(set)), problems, warnings);
            }

            var projected = setBefore + rows.Sum(r => (long)r.Count);
            var newToSet = increases.Where(l => l.SetBefore == 0).Select(l => l.TermId).Distinct().Count() + created.Count;
            db.ChangeTracker.Clear();
            return Report(false, set, from, to, rows, lines, setBefore, projected, setWordsBefore, setWordsBefore + newToSet, problems, warnings);
        }
        finally
        {
            if (tx is not null) await tx.DisposeAsync();
        }
    }

    private async Task<List<RecallIncrementLine>> PlanAsync(
        string set, IReadOnlyList<RecallIncrementRow> rows, List<VocabularyTerm> words,
        List<string> problems, List<string> warnings, CancellationToken ct)
    {
        var byKey = words.GroupBy(t => RecallCanonicalSpelling.DuplicateKey(t.Term), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g
                .OrderByDescending(IsRecall).ThenByDescending(t => t.Status == "active")
                .ThenByDescending(t => t.ExamFrequencyCount).ThenBy(t => t.Id, StringComparer.Ordinal).First(), StringComparer.Ordinal);
        var byId = words.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var merged = await RecallMergedForms.LoadAsync(db, ct);
        var tokens = words.Select(t => (Term: t, Tokens: RecallCanonicalSpelling.VariantTokens(t.Term))).ToList();
        var today = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        // Occurrences already planned per word, so two rows reaching one word show a running total.
        var planned = new Dictionary<string, int>(StringComparer.Ordinal);
        var lines = new List<RecallIncrementLine>(rows.Count);

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var word = RecallCanonicalSpelling.Canonical(row.Word);
            var key = RecallCanonicalSpelling.DuplicateKey(word);
            var line = new RecallIncrementLine(i + 1, (row.Word ?? string.Empty).Trim(), row.Count, row.LastDate, Outcomes.Invalid,
                null, null, null, string.Empty, 0, 0, 0, 0, [], null);

            string? problem = key.Length == 0 || word.Length > 128 ? "The word is empty or too long."
                : row.Count is < 1 or > 1000 ? "The count must be between 1 and 1000."
                : row.LastDate > today ? "The date is in the future."
                : null;
            if (problem is null && !seen.TryAdd(key, i + 1)) problem = $"The same word is on line {seen[key]}.";
            if (problem is not null)
            {
                lines.Add(line with { Problem = problem });
                continue;
            }

            VocabularyTerm? target = null;
            var matchedBy = string.Empty;
            var sameWord = byKey.GetValueOrDefault(key);
            if (sameWord is not null && IsRecall(sameWord)) (target, matchedBy) = (sameWord, "same-word");
            else if (merged.TryGetValue(("oet", key), out var kept) && byId.TryGetValue(kept.Id, out var live)) (target, matchedBy) = (live, "merged-form");
            else if (sameWord is not null)
            {
                // Counting on it would put a second copy or an unrecorded word into the set without anyone deciding.
                lines.Add(line with { Problem = $"'{sameWord.Term}' exists outside the recall sets. Edit that word and add this set to it first." });
                continue;
            }
            else if (!string.IsNullOrWhiteSpace(row.CountOnTermId))
            {
                if (!byId.TryGetValue(row.CountOnTermId.Trim(), out var chosen))
                {
                    lines.Add(line with { Problem = "The chosen word no longer exists." });
                    continue;
                }

                (target, matchedBy) = (chosen, "chosen");
            }

            if (target is not null)
            {
                if (target.Status != "active")
                {
                    lines.Add(line with { Problem = $"'{target.Term}' is a draft. Publish it first, then import." });
                    continue;
                }

                var occurrences = Occurrences(target);
                var already = planned.GetValueOrDefault(target.Id);
                planned[target.Id] = already + row.Count;
                var setNow = occurrences.GetValueOrDefault(set) + already;
                var totalNow = occurrences.Values.Sum() + already;
                lines.Add(line with
                {
                    Outcome = Outcomes.Increase, TermId = target.Id, Term = target.Term, Category = target.Category,
                    MatchedBy = matchedBy, SetBefore = setNow, SetAfter = setNow + row.Count,
                    TotalBefore = totalNow, TotalAfter = totalNow + row.Count,
                });
                continue;
            }

            var wordTokens = RecallCanonicalSpelling.VariantTokens(word);
            var options = tokens.Where(t => IsRecall(t.Term) && RecallCanonicalSpelling.IsSameWordVariant(wordTokens, t.Tokens))
                .Select(t => new RecallIncrementOption(t.Term.Id, t.Term.Term, t.Term.Category)).ToList();
            if (options.Count > 0 && !row.CreateNew)
            {
                lines.Add(line with { Outcome = Outcomes.Decide, Options = options });
                continue;
            }

            var category = row.Category?.Trim();
            lines.Add(line with
            {
                Outcome = Outcomes.New, Term = word, Category = category, SetAfter = row.Count, TotalAfter = row.Count,
                Options = options,
                Problem = string.IsNullOrEmpty(category) || category.Length > 64 ? "Choose a category for this new word."
                    : row.Compound == true && !RecallWordTags.CanBeCompound(word) ? "A compound word is written as one word."
                    : row.Definition?.Trim().Length > 1024 ? "The definition is too long." : null,
            });
        }

        var fresh = lines.Where(l => l.Outcome == Outcomes.New && l.Term is not null).ToList();
        for (var a = 0; a < fresh.Count; a++)
            for (var b = a + 1; b < fresh.Count; b++)
                if (RecallCanonicalSpelling.IsSameWordVariant(fresh[a].Term, fresh[b].Term))
                    warnings.Add($"'{fresh[a].Term}' and '{fresh[b].Term}' look like one word and would both be created.");
        if (rows.Any(r => r.LastDate == default)) problems.Add("Every row needs a date.");
        return lines;
    }

    private async Task<List<RecallIncrementLine>> ApplyAsync(
        string set, DateOnly from, DateOnly to, List<RecallIncrementLine> lines, IReadOnlyList<RecallIncrementRow> rows,
        List<VocabularyTerm> words, string adminId, string adminName, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        // Written first: the unique key makes a second apply of the same range fail instead of counting twice.
        var ledger = new IdempotencyRecord
        {
            Id = $"{LedgerScope}:{set}:{from:yyyyMMdd}-{to:yyyyMMdd}",
            Scope = LedgerScope,
            Key = $"{set}|{from:yyyy-MM-dd}|{to:yyyy-MM-dd}",
            CreatedAt = now,
        };
        db.IdempotencyRecords.Add(ledger);

        var byId = words.ToDictionary(t => t.Id, StringComparer.Ordinal);
        foreach (var group in lines.Where(l => l.Outcome == Outcomes.Increase).GroupBy(l => l.TermId!))
        {
            var term = byId[group.Key];
            var map = Occurrences(term);
            map[set] = map.GetValueOrDefault(set) + group.Sum(l => l.Count);
            Store(term, map);
            // "Last repeated" on the learner's badge: the date of the newest recall.
            term.UpdatedAt = Noon(group.Max(l => l.LastDate));
        }

        var profession = words.Where(IsRecall).GroupBy(t => t.ProfessionId)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Outcome != Outcomes.New) continue;
            var row = rows[line.Line - 1];
            var typed = row.Word.Trim();
            var term = new VocabularyTerm
            {
                Id = $"VOC-{Guid.NewGuid():N}"[..12],
                Term = line.Term!,
                Definition = string.IsNullOrWhiteSpace(row.Definition) ? null : row.Definition.Trim(),
                ExamTypeCode = ExamCodes.Normalize("oet"),
                ProfessionId = profession,
                Category = line.Category!,
                AmericanSpelling = RecallCanonicalSpelling.NeedsBritishFix(typed) ? typed : null,
                IsCompoundWord = row.Compound == true,
                SourceProvenance = $"{LedgerScope}:{set}:{from:yyyy-MM-dd}..{to:yyyy-MM-dd}",
                // Learners see it once its pronunciation is recorded and it is published.
                Status = "draft",
                CreatedAt = now,
                UpdatedAt = Noon(row.LastDate),
            };
            Store(term, new Dictionary<string, int>(StringComparer.Ordinal) { [set] = row.Count });
            db.VocabularyTerms.Add(term);
            lines[i] = line with { TermId = term.Id };
        }

        var record = lines.Select(l => new { l.TermId, l.Term, l.Word, l.Count, l.LastDate, l.Outcome }).ToList();
        ledger.ResponseJson = JsonSerializer.Serialize(record);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = now,
            ActorId = adminId,
            ActorAuthAccountId = adminId,
            ActorName = adminName,
            Action = "Recall increment import",
            ResourceType = "VocabularyTerm",
            ResourceId = ledger.Id.Length > 64 ? ledger.Id[..64] : ledger.Id,
            Details = JsonSerializer.Serialize(new { set, from, to, rows = record }),
        });
        await db.SaveChangesAsync(ct);
        return lines;
    }

    private async Task CheckLedgerAsync(string set, DateOnly from, DateOnly to, List<string> problems, CancellationToken ct)
    {
        var prefix = $"{set}|";
        var keys = await db.IdempotencyRecords.AsNoTracking()
            .Where(r => r.Scope == LedgerScope && r.Key.StartsWith(prefix))
            .Select(r => r.Key).ToListAsync(ct);
        foreach (var parts in keys.Select(k => k.Split('|')).Where(p => p.Length == 3))
        {
            if (!DateOnly.TryParse(parts[1], out var start) || !DateOnly.TryParse(parts[2], out var end)) continue;
            if (start <= to && from <= end)
                problems.Add($"Occurrences from {start:d MMM yyyy} to {end:d MMM yyyy} were already added to this set; this file overlaps them, so nothing is counted again.");
        }
    }

    private async Task<string> RequireSetAsync(string? code, CancellationToken ct)
    {
        var set = code?.Trim().ToLowerInvariant() ?? string.Empty;
        if (set.Length > 0 && (await db.RecallSetTags.AsNoTracking().AnyAsync(t => t.Code == set && t.IsActive, ct)
                               || RecallSetCodes.IsKnown(set)))
            return set;
        throw ApiException.Validation("RECALL_SET_CODE_UNKNOWN", $"'{code}' is not an active recall set.");
    }

    private static RecallIncrementReport Report(
        bool applied, string set, DateOnly from, DateOnly to, IReadOnlyList<RecallIncrementRow> rows,
        List<RecallIncrementLine> lines, long setBefore, long setAfter, int wordsBefore, int wordsAfter,
        List<string> problems, List<string> warnings)
    {
        var increases = lines.Where(l => l.Outcome == Outcomes.Increase).ToList();
        var created = lines.Where(l => l.Outcome == Outcomes.New).ToList();
        return new RecallIncrementReport(
            applied, set, from, to,
            rows.Count, rows.Sum(r => r.Count),
            increases.Select(l => l.TermId).Distinct().Count(), increases.Sum(l => l.Count),
            created.Count, created.Sum(l => l.Count),
            lines.Count(l => l.Outcome == Outcomes.Decide),
            setBefore, setAfter, wordsBefore, wordsAfter, problems, warnings, lines);
    }

    private static bool IsOet(string? examTypeCode) => string.Equals(examTypeCode?.Trim(), "oet", StringComparison.OrdinalIgnoreCase);

    private static bool IsRecall(VocabularyTerm t)
        => !string.IsNullOrWhiteSpace(t.RecallSetCodesJson) && t.RecallSetCodesJson.Trim() != "[]";

    private static DateTimeOffset Noon(DateOnly date) => new(date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

    /// <summary>The stored per-set counts; a set listed without a count is worth one.</summary>
    private static Dictionary<string, int> Occurrences(VocabularyTerm t)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (code, n) in JsonSupport.Deserialize(t.RecallSetOccurrencesJson, new Dictionary<string, int>()))
            if (n > 0) map[code.Trim().ToLowerInvariant()] = n;
        foreach (var code in JsonSupport.Deserialize(t.RecallSetCodesJson, new List<string>()))
            map.TryAdd(code.Trim().ToLowerInvariant(), 1);
        return map;
    }

    private static void Store(VocabularyTerm t, Dictionary<string, int> map)
    {
        t.RecallSetOccurrencesJson = JsonSerializer.Serialize(map);
        t.RecallSetCodesJson = JsonSerializer.Serialize(map.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        t.ExamFrequencyCount = Math.Max(1, map.Values.Sum());
    }
}

// ── DTOs ────────────────────────────────────────────────────────────────────

/// <param name="Count">NEW recalls of this word, added to what the set already holds.</param>
/// <param name="CountOnTermId">Add the count to this existing word (when the file's spelling is another form of it).</param>
/// <param name="CreateNew">Create the word although it looks like another form of an existing one.</param>
public sealed record RecallIncrementRow(
    string Word,
    int Count,
    DateOnly LastDate,
    string? Category = null,
    string? Definition = null,
    bool? Compound = null,
    string? CountOnTermId = null,
    bool CreateNew = false);

public sealed record RecallIncrementRequest(string RecallSet, IReadOnlyList<RecallIncrementRow>? Rows);

public sealed record RecallIncrementOption(string TermId, string Term, string Category);

public sealed record RecallIncrementLine(
    int Line,
    string Word,
    int Count,
    DateOnly LastDate,
    string Outcome,
    string? TermId,
    string? Term,
    string? Category,
    string MatchedBy,
    int SetBefore,
    int SetAfter,
    int TotalBefore,
    int TotalAfter,
    IReadOnlyList<RecallIncrementOption> Options,
    string? Problem);

public sealed record RecallIncrementReport(
    bool Applied,
    string RecallSet,
    DateOnly From,
    DateOnly To,
    int Rows,
    int Occurrences,
    int ExistingWords,
    int ExistingOccurrences,
    int NewWords,
    int NewOccurrences,
    int Undecided,
    long SetOccurrencesBefore,
    long SetOccurrencesAfter,
    int SetWordsBefore,
    int SetWordsAfter,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<RecallIncrementLine> Lines);
