using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Per-part script PDFs (owner brief, 21 Oct 2026): for each Atlas exam, one clearly named readable file per part,
//   "Atlas 11 — Part A Script (A1, A2)", "Atlas 11 — Part B Script (B1–B6)", "Atlas 11 — Part C Script (C1, C2)".
//
// They are rendered from the SAME verified, parsed script text a candidate reads after submitting (the structured text
// stays the source of truth), so a PDF can never say something the review page does not. Nothing is generated here:
// a paper whose script is not verified gets no PDF. A part is re-rendered only when its text changes.
//
// The files are written through IFileStorage under listening-script-pdfs/{paperId}/ and each render is an audit event.
// They are not attached to the paper's assets: a paper has exactly one Audio Script asset and the learner review reads
// it by role.
// ═════════════════════════════════════════════════════════════════════════════

public sealed record ListeningScriptPdfFile(
    string PaperId,
    string PaperTitle,
    string Part,
    string DisplayName,
    string StorageKey,
    int Bytes,
    string Sha256,
    string Fingerprint);

/// <summary>One PDF of the admin transcript export (file name inside the ZIP, and its bytes).</summary>
public sealed record ListeningScriptExportFile(string FileName, byte[] Content);

/// <summary>
/// One planned PDF of the export. <see cref="Fingerprint"/> is a hash of the stored text and the file name it is made from, so it
/// changes exactly when the PDF would; <see cref="Render"/> makes the bytes only when called.
/// </summary>
/// <param name="Part"><c>complete</c> | <c>A</c> | <c>B</c> | <c>C</c>.</param>
public sealed record ListeningScriptExportItem(
    int Atlas,
    string Exam,
    string Part,
    string FileName,
    string Fingerprint,
    Func<byte[]> Render);

public interface IListeningScriptPdfService
{
    /// <summary>Renders the per-part PDFs of every Atlas paper whose verified script changed since they were last rendered.</summary>
    Task<IReadOnlyList<ListeningScriptPdfFile>> RenderPendingAsync(CancellationToken ct);

    /// <summary>
    /// Renders, in memory only, the complete and per-part transcript PDFs of Atlas papers <paramref name="fromAtlas"/>..<paramref name="toAtlas"/>
    /// from their stored verified script. Throws <see cref="InvalidOperationException"/> naming every Atlas number that has no verified script.
    /// </summary>
    Task<IReadOnlyList<ListeningScriptExportFile>> ExportAsync(int fromAtlas, int toAtlas, CancellationToken ct);

    /// <summary>
    /// The same files as <see cref="ExportAsync"/>, planned but not rendered. With <paramref name="failOnMissing"/> a missing script throws
    /// as there; without it the Atlas numbers that have no verified script are simply absent from the result.
    /// </summary>
    Task<IReadOnlyList<ListeningScriptExportItem>> PlanExportAsync(int fromAtlas, int toAtlas, bool failOnMissing, CancellationToken ct);
}

public sealed class ListeningScriptPdfService(
    LearnerDbContext db,
    IFileStorage storage,
    ILogger<ListeningScriptPdfService> logger) : IListeningScriptPdfService
{
    internal const string ActorId = "system:listening-script-pdf";
    internal const string RenderedAction = "listening.script.pdf_rendered";

    /// <summary>Bump when the layout changes, so every PDF is rendered again.</summary>
    internal const int PdfRevision = 2;

    /// <summary>The recovery brief covers Atlas 8 onward (8 is cleaned, 9 has no Part C Extract 2, 10-15 were missing).</summary>
    private const int FirstAtlasNumber = 8;

    private static readonly Regex AtlasTitle = new(
        @"Atlas\b.*\bSample Test (?<n>\d+)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromSeconds(2));

    static ListeningScriptPdfService()
    {
        // QuestPDF Community licence is free for organisations under USD 1M ARR (accepted explicitly, as elsewhere here).
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public async Task<IReadOnlyList<ListeningScriptPdfFile>> RenderPendingAsync(CancellationToken ct)
    {
        // Only the Atlas collection is rendered, so only its papers' (large) cached text is loaded.
        var papers = await db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "listening" && p.Status != ContentStatus.Archived && p.Title.Contains("Atlas"))
            .Select(p => new { p.Id, p.Title, p.ExtractedTextJson })
            .ToListAsync(ct);
        var scriptAssets = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.Role == PaperAssetRole.AudioScript && a.IsPrimary)
            .Select(a => new { a.PaperId, a.Id })
            .ToListAsync(ct);

        var rendered = new List<ListeningScriptPdfFile>();
        foreach (var paper in papers.OrderBy(p => p.Title, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var match = AtlasTitle.Match(paper.Title);
            if (!match.Success) continue;

            var number = match.Groups["n"].Value;
            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var atlasNumber) || atlasNumber < FirstAtlasNumber)
            {
                continue;
            }

            var asset = scriptAssets.FirstOrDefault(a => a.PaperId == paper.Id);
            if (asset is null) continue;

            var document = ListeningScriptParser.Parse(ListeningScriptRepairService.ReadAssetText(paper.ExtractedTextJson, asset.Id));
            if (document.Status != ListeningScriptStatus.Verified) continue;

            foreach (var group in document.Sections.GroupBy(s => s.Part, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var sections = group.ToList();
                var fingerprint = Fingerprint(paper.Id, number, group.Key, sections);
                var resourceId = $"{paper.Id}:{group.Key}";
                if (await db.AuditEvents.AsNoTracking().AnyAsync(
                        e => e.ActorId == ActorId
                            && e.Action == RenderedAction
                            && e.ResourceId == resourceId
                            && e.Details != null
                            && e.Details.Contains(fingerprint),
                        ct))
                {
                    continue;
                }

                try
                {
                    var displayName = DisplayName(number, group.Key, sections);
                    var bytes = Render(displayName, $"OET Listening · Practice test transcript · {paper.Title}", sections);
                    var key = $"listening-script-pdfs/{paper.Id}/atlas-{number}-part-{group.Key.ToLowerInvariant()}-script.pdf";
                    using (var stream = new MemoryStream(bytes))
                    {
                        await storage.WriteAsync(key, stream, ct);
                    }

                    var file = new ListeningScriptPdfFile(
                        paper.Id, paper.Title, group.Key, displayName, key, bytes.Length,
                        Convert.ToHexString(SHA256.HashData(bytes)), fingerprint);
                    rendered.Add(file);
                    db.AuditEvents.Add(new AuditEvent
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        OccurredAt = DateTimeOffset.UtcNow,
                        ActorId = ActorId,
                        ActorName = nameof(ListeningScriptPdfService),
                        Action = RenderedAction,
                        ResourceType = "ContentPaper",
                        ResourceId = resourceId,
                        Details = JsonSerializer.Serialize(file),
                    });
                    await db.SaveChangesAsync(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Rendering the Part {Part} script PDF failed for paper {PaperId}.", group.Key, paper.Id);
                    db.ChangeTracker.Clear();
                }
            }
        }

        return rendered;
    }

    public async Task<IReadOnlyList<ListeningScriptExportFile>> ExportAsync(int fromAtlas, int toAtlas, CancellationToken ct) =>
        (await PlanExportAsync(fromAtlas, toAtlas, failOnMissing: true, ct))
            .Select(item => new ListeningScriptExportFile(item.FileName, item.Render()))
            .ToList();

    public async Task<IReadOnlyList<ListeningScriptExportItem>> PlanExportAsync(int fromAtlas, int toAtlas, bool failOnMissing, CancellationToken ct)
    {
        // Same paper, asset and parse logic as RenderPendingAsync, restricted to the requested numbers. Pure read.
        var papers = await db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "listening" && p.Status != ContentStatus.Archived && p.Title.Contains("Atlas"))
            .Select(p => new { p.Id, p.Title, p.ExtractedTextJson })
            .ToListAsync(ct);
        var scriptAssets = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.Role == PaperAssetRole.AudioScript && a.IsPrimary)
            .Select(a => new { a.PaperId, a.Id })
            .ToListAsync(ct);

        var files = new List<ListeningScriptExportItem>();
        var missing = new List<int>();
        for (var atlas = fromAtlas; atlas <= toAtlas; atlas++)
        {
            ct.ThrowIfCancellationRequested();
            var paper = papers.OrderBy(p => p.Title, StringComparer.Ordinal).FirstOrDefault(p =>
            {
                var m = AtlasTitle.Match(p.Title);
                return m.Success && int.TryParse(m.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n == atlas;
            });
            var asset = paper is null ? null : scriptAssets.FirstOrDefault(a => a.PaperId == paper.Id);
            if (paper is null || asset is null)
            {
                missing.Add(atlas);
                continue;
            }

            var document = ListeningScriptParser.Parse(ListeningScriptRepairService.ReadAssetText(paper.ExtractedTextJson, asset.Id));
            if (document.Status != ListeningScriptStatus.Verified)
            {
                missing.Add(atlas);
                continue;
            }

            var testName = ExportTestName(atlas);
            const string subtitle = "OET Listening · Practice test transcript";
            var ordered = document.Sections.OrderBy(s => s.Part, StringComparer.Ordinal).ThenBy(s => s.Code, StringComparer.Ordinal).ToList();
            var number = atlas.ToString(CultureInfo.InvariantCulture);
            var completeName = $"{testName}.pdf";
            files.Add(new ListeningScriptExportItem(
                atlas, testName, "complete", completeName,
                Fingerprint(paper.Id, number, $"export|{completeName}", ordered),
                () => Render($"{testName} — Complete Transcript", subtitle, ordered)));
            foreach (var group in ordered.GroupBy(s => s.Part, StringComparer.Ordinal))
            {
                var sections = group.ToList();
                var name = $"{testName} — Part {group.Key} Transcript";
                var codes = PartCodes(group.Key, sections);
                var partName = $"{testName} - Part {group.Key}.pdf";
                files.Add(new ListeningScriptExportItem(
                    atlas, testName, group.Key, partName,
                    Fingerprint(paper.Id, number, $"export|{partName}", sections),
                    () => Render(codes is null ? name : $"{name} ({codes})", subtitle, sections)));
            }
        }

        if (missing.Count > 0 && failOnMissing)
        {
            throw new InvalidOperationException(
                $"No verified stored transcript for Atlas {string.Join(", ", missing)}. Nothing was exported; fix or re-read those scripts first.");
        }

        return files;
    }

    /// <summary>
    /// Atlas 10 → "Jahshan Practice Test 5" and Atlas 11 → "E2 Listening Test I" … Atlas 15 → "V" (the owner's mapping, 23 Oct 2026);
    /// Atlas 8 and 9 keep their Atlas number so a name is never invented.
    /// </summary>
    internal static string ExportTestName(int atlas)
    {
        if (atlas == 10) return "Jahshan Practice Test 5";
        if (atlas < 10) return $"E2 Listening Test (Atlas {atlas})";
        var n = atlas - 10;
        var roman = new StringBuilder();
        foreach (var (value, symbol) in new[] { (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
        {
            while (n >= value)
            {
                roman.Append(symbol);
                n -= value;
            }
        }

        return $"E2 Listening Test {roman}";
    }

    private static string? PartCodes(string part, IReadOnlyList<ListeningScriptSection> sections) =>
        part == "B"
            ? "B1–B6"
            : sections.Count > 1
                ? string.Join(", ", sections.Select(s => s.Code))
                : null;

    /// <summary>"Atlas 11 — Part A Script (A1, A2)", "Atlas 11 — Part B Script (B1–B6)", "Atlas 11 — Part C Script (C1, C2)".</summary>
    internal static string DisplayName(string number, string part, IReadOnlyList<ListeningScriptSection> sections)
    {
        var codes = PartCodes(part, sections);
        return codes is null
            ? $"Atlas {number} — Part {part} Script"
            : $"Atlas {number} — Part {part} Script ({codes})";
    }

    private static string Fingerprint(string paperId, string number, string part, IReadOnlyList<ListeningScriptSection> sections)
    {
        var builder = new StringBuilder();
        builder.Append(PdfRevision).Append('|').Append(paperId).Append('|').Append(number).Append('|').Append(part);
        foreach (var section in sections)
        {
            builder.Append('|').Append(section.Code);
            foreach (var line in section.Lines)
            {
                builder.Append('\n').Append(line.Kind).Append('\t').Append(line.Speaker).Append('\t').Append(line.Text);
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    internal static byte[] Render(string displayName, string subtitle, IReadOnlyList<ListeningScriptSection> sections)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(46);
                page.MarginVertical(50);
                // Ligatures off: with them on, the font draws "ti" and "tt" as single glyphs that the PDF text layer cannot map
                // back, so copied or searched text lost those letters ("Prac ce", "ques ons"). The page looks the same.
                page.DefaultTextStyle(t => t.FontSize(10.5f).FontFamily("Lato").LineHeight(1.35f)
                    .DisableFontFeature("clig").DisableFontFeature("liga"));

                page.Header().Column(col =>
                {
                    col.Item().Text(displayName).FontSize(16).Bold();
                    col.Item().PaddingBottom(6).Text(subtitle).FontSize(9).FontColor(Colors.Grey.Darken1);
                });

                page.Content().PaddingTop(8).Column(col =>
                {
                    col.Spacing(4);
                    foreach (var section in sections)
                    {
                        col.Item().PaddingTop(10).Text(section.Title).FontSize(13).Bold();
                        foreach (var line in section.Lines)
                        {
                            ComposeLine(col, line);
                        }
                    }
                });

                page.Footer().Row(row =>
                {
                    row.RelativeItem().Text(displayName).FontSize(8).FontColor(Colors.Grey.Darken1);
                    row.AutoItem().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(8).FontColor(Colors.Grey.Darken1));
                        t.Span("Page ");
                        t.CurrentPageNumber();
                        t.Span(" of ");
                        t.TotalPages();
                    });
                });
            });
        }).GeneratePdf();
    }

    private static void ComposeLine(ColumnDescriptor col, ListeningScriptLine line)
    {
        switch (line.Kind)
        {
            case "heading":
                col.Item().PaddingTop(8).Text(line.Text).FontSize(11.5f).Bold();
                break;
            case "cue":
                col.Item().Text(line.Text).FontSize(9.5f).Italic().FontColor(Colors.Grey.Darken1);
                break;
            default:
                col.Item().Text(t =>
                {
                    if (!string.IsNullOrWhiteSpace(line.Speaker)) t.Span(line.Speaker + ": ").Bold();
                    t.Span(line.Text);
                });
                break;
        }
    }
}
