using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Does the recording continue after the last words of a stored script? (owner brief, 23 Oct 2026: Atlas 15 Part A Extract 2
// ends "So, what I'll ask you to do now".)
//
// Read-only and free: it compares the stored script of each section with the independent reading of the same audio that
// is already kept (the final ~30-second piece the second recogniser read; ListeningWhisperSectionReader keeps every piece's
// text as an audit event). No audio is opened, no recogniser or generation model is called, nothing is written. It reports
// what the kept reading hears after the script's last words; whether those words belong in the script is a decision for a
// person who listens, never for this check.
// ═════════════════════════════════════════════════════════════════════════════

public sealed record ListeningScriptTailSection(
    string Code,
    int TranscriptWords,
    string TranscriptEnd,
    double? RecogniserSeconds,
    string? RecogniserFinalPiece,
    int? RecogniserWordsAfterTranscriptEnd,
    string? RecogniserWordsAfter,
    string Verdict);

public sealed record ListeningScriptTailReport(
    int Atlas,
    string? Paper,
    IReadOnlyList<ListeningScriptTailSection> Sections,
    string Note);

public interface IListeningScriptTailCheck
{
    Task<ListeningScriptTailReport> CheckAsync(int atlas, CancellationToken ct);
}

public sealed class ListeningScriptTailCheck(LearnerDbContext db) : IListeningScriptTailCheck
{
    public const string RecordingEndsWithScript = "recording_ends_with_script";
    public const string RecordingContinues = "recording_continues_after_script";
    public const string NotComparable = "script_end_not_found_in_reading";
    public const string NoReading = "no_independent_reading_kept";

    private const string Note =
        "Read-only: compares the stored script with the independent reading already kept for the same audio. No audio is sent anywhere. "
        + "Words listed as heard after the script ends still need a person to listen before anything is added.";

    private static readonly Regex AtlasTitle = new(
        @"Atlas\b.*\bSample Test (?<n>\d+)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromSeconds(2));

    private static readonly Regex PieceId = new(
        @"^(?<tag>[a-z]?)(?<index>\d{2}):[0-9A-Fa-f]{8}$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));

    private sealed record Piece(string Tag, int Index, double Seconds, string Text);

    public async Task<ListeningScriptTailReport> CheckAsync(int atlas, CancellationToken ct)
    {
        var papers = await db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "listening" && p.Status != ContentStatus.Archived && p.Title.Contains("Atlas"))
            .Select(p => new { p.Id, p.Title, p.ExtractedTextJson })
            .ToListAsync(ct);
        var paper = papers
            .OrderBy(p => p.Title, StringComparer.Ordinal)
            .FirstOrDefault(p =>
            {
                var match = AtlasTitle.Match(p.Title);
                return match.Success
                    && int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                    && number == atlas;
            });
        if (paper is null) return new ListeningScriptTailReport(atlas, null, [], $"No Atlas Sample Test {atlas} paper was found.");

        var assetId = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.PaperId == paper.Id && a.Role == PaperAssetRole.AudioScript && a.IsPrimary)
            .Select(a => a.Id)
            .FirstOrDefaultAsync(ct);
        var document = ListeningScriptParser.Parse(
            assetId is null ? null : ListeningScriptRepairService.ReadAssetText(paper.ExtractedTextJson, assetId));
        if (document.Status != ListeningScriptStatus.Verified)
        {
            return new ListeningScriptTailReport(atlas, paper.Title, [], "The paper has no verified stored script.");
        }

        var sections = new List<ListeningScriptTailSection>();
        foreach (var section in document.Sections.OrderBy(s => s.Code, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var spoken = section.Lines.Where(line => line.Kind != "cue" && line.Kind != "heading").Select(line => line.Text);
            var words = ListeningScriptTranscriptChecks.Tokens(string.Join('\n', spoken));
            var pieces = await LoadPiecesAsync(paper.Id, section.Code, ct);
            sections.Add(Compare(section.Code, words, pieces));
        }

        return new ListeningScriptTailReport(atlas, paper.Title, sections, Note);
    }

    private async Task<IReadOnlyList<Piece>> LoadPiecesAsync(string paperId, string code, CancellationToken ct)
    {
        var prefix = $"{paperId}:{code}:";
        var rows = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ListeningWhisperSectionReader.ActorId
                && e.Action == ListeningWhisperSectionReader.TextAction
                && e.ResourceId != null
                && e.ResourceId.StartsWith(prefix))
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => new { e.ResourceId, e.Details })
            .ToListAsync(ct);

        var newest = new Dictionary<(string Tag, int Index), Piece>();
        foreach (var row in rows)
        {
            if (row.ResourceId is null || row.Details is null) continue;
            var match = PieceId.Match(row.ResourceId[prefix.Length..]);
            if (!match.Success) continue;
            WhisperPieceText? piece;
            try
            {
                piece = JsonSerializer.Deserialize<WhisperPieceText>(row.Details);
            }
            catch (JsonException)
            {
                continue;
            }

            if (piece is null) continue;
            var key = (match.Groups["tag"].Value, int.Parse(match.Groups["index"].Value, CultureInfo.InvariantCulture));
            newest.TryAdd(key, new Piece(key.Item1, key.Item2, piece.Seconds, piece.Text));
        }

        return newest.Values.ToList();
    }

    private static ListeningScriptTailSection Compare(string code, List<string> words, IReadOnlyList<Piece> pieces)
    {
        var end = string.Join(' ', words.Skip(Math.Max(0, words.Count - 40)));
        if (pieces.Count == 0)
        {
            return new(code, words.Count, end, null, null, null, null, NoReading);
        }

        // Every cut covers the whole recording; the finest one (most pieces) has the shortest final piece.
        var cut = pieces.GroupBy(p => p.Tag).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().ToList();
        var final = cut.OrderByDescending(p => p.Index).First();
        var heard = ListeningScriptTranscriptChecks.Tokens(final.Text);
        var seconds = Math.Round(cut.Sum(p => p.Seconds), 1);
        var finalText = string.Join(' ', heard);

        var tail = words.Skip(Math.Max(0, words.Count - 8)).ToList();
        if (tail.Count < 4 || heard.Count == 0)
        {
            return new(code, words.Count, end, seconds, finalText, null, null, NotComparable);
        }

        // Where in the final piece do the script's last words end? Smallest end position with the best in-order match.
        var bestEnd = 0;
        var bestScore = 0;
        for (var stop = 1; stop <= heard.Count; stop++)
        {
            var begin = Math.Max(0, stop - tail.Count - 3);
            var score = CommonInOrder(tail, heard.Skip(begin).Take(stop - begin).ToList());
            if (score > bestScore)
            {
                bestScore = score;
                bestEnd = stop;
            }
        }

        if (bestScore < Math.Max(5, (int)Math.Ceiling(tail.Count * 0.7)))
        {
            return new(code, words.Count, end, seconds, finalText, null, null, NotComparable);
        }

        var after = heard.Skip(bestEnd).ToList();
        return new(
            code,
            words.Count,
            end,
            seconds,
            finalText,
            after.Count,
            after.Count == 0 ? null : string.Join(' ', after),
            after.Count == 0 ? RecordingEndsWithScript : RecordingContinues);
    }

    /// <summary>Length of the longest common subsequence of two short word lists.</summary>
    private static int CommonInOrder(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var table = new int[a.Count + 1, b.Count + 1];
        for (var i = 1; i <= a.Count; i++)
        {
            for (var j = 1; j <= b.Count; j++)
            {
                table[i, j] = string.Equals(a[i - 1], b[j - 1], StringComparison.Ordinal)
                    ? table[i - 1, j - 1] + 1
                    : Math.Max(table[i - 1, j], table[i, j - 1]);
            }
        }

        return table[a.Count, b.Count];
    }
}
