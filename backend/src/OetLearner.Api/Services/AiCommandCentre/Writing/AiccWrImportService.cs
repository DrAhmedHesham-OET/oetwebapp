using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrImportLine(int N, string Text, string Relevance, IReadOnlyList<string> Flags);

public sealed record AiccWrImportRemoved(string Line, string Family, string Reason);

public sealed record AiccWrImportExtraction(
    string Id, string Status, string FileName, string Format, IReadOnlyList<AiccWrImportLine> Lines, IReadOnlyList<string> Warnings,
    IReadOnlyList<string> InjectionSignals, IReadOnlyList<AiccWrImportRemoved> RemovedBookletLines, bool PaperScan, int TextLength, string TextHash,
    string? AssetId, DateTimeOffset CreatedAt);

public sealed record AiccWrImportConfirmLine(string Text, string? Relevance);

public sealed record AiccWrImportConfirmRequest(
    string Profession, string LetterType, string? Setting, string? Title, string? RecipientName, string? RecipientRole, bool? KnowsPatient,
    IReadOnlyList<string>? RecipientAddress, string TaskInstruction, string? WriterRole, string? TodayDate, string? Purpose,
    IReadOnlyList<AiccWrImportConfirmLine> Lines, bool Confirmed);

public sealed record AiccWrParsedNotes(
    IReadOnlyList<AiccWrImportLine> Lines, IReadOnlyList<AiccWrImportRemoved> Removed, IReadOnlyList<string> Warnings);

/// <summary>Turns untrusted text (an extracted PDF or Word file, or pasted text) into numbered case-note lines. Pure: no I/O, no model call, and the
/// text is only ever treated as data. For text that came from a photographed or scanned answer booklet, the platform's provenance filter removes
/// the printed booklet furniture (instructions, header, page numbers, watermark) and reports every removed line with its reason, so printed
/// instructions can never be counted or assessed as a candidate's writing.</summary>
public static class AiccWrCaseNoteParser
{
    public static int MaxLineChars => Tunables.AiccWrImportMaxLineChars.Value;

    /// <summary>Characters read from one text: the file-size setting, taken as one character per byte, with a floor for pasted text.</summary>
    public static int MaxTextChars => Math.Max(100_000, Tunables.AiccWrImportMaxMb.Value * 1_000_000);

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    private static readonly Regex LeadingMarker = new(@"^\s*(?:\(?\d{1,3}[.)\]:]|[-•*·–—]+)\s+", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex BrokenWord = new(@"[a-z]-$", RegexOptions.CultureInvariant, Timeout);

    public static AiccWrParsedNotes Parse(string text, bool paperScan, int maxLines)
    {
        var warnings = new List<string>();
        var removed = new List<AiccWrImportRemoved>();
        var cleaned = (text ?? "").Replace("\0", "").Replace("\r\n", "\n").Replace('\r', '\n').Replace('\t', ' ');
        if (cleaned.Length > MaxTextChars)
        {
            cleaned = cleaned[..MaxTextChars];
            warnings.Add("The text was longer than the importer reads and was cut off.");
        }

        if (paperScan)
        {
            var stripped = WritingPaperBookletFilter.Strip(cleaned);
            cleaned = stripped.Text;
            foreach (var r in stripped.Removed) removed.Add(new AiccWrImportRemoved(r.Line, r.Family, r.Reason));
            foreach (var s in stripped.Suspicious) warnings.Add($"Kept a booklet-like line because it may be handwritten; check it: {Clip(s, 120)}");
        }

        var raw = new List<string>();
        foreach (var rawLine in cleaned.Split('\n'))
        {
            var line = rawLine.Trim();
            try
            {
                line = LeadingMarker.Replace(line, "").Trim();
                if (line.Length == 0) continue;
                // A word split by a line break at the end of the previous line ("treat-" / "ment") is joined back.
                if (raw.Count > 0 && BrokenWord.IsMatch(raw[^1]) && char.IsLower(line[0])) raw[^1] = raw[^1][..^1] + line;
                else raw.Add(line);
            }
            catch (RegexMatchTimeoutException)
            {
                if (line.Length > 0) raw.Add(line);
            }
        }

        // The limit counts fact lines only: a section heading is layout, not a fact. Headings and facts together are still bounded (twice the limit).
        var keep = KeptLineCount(raw, maxLines);
        if (keep < raw.Count)
        {
            warnings.Add($"The text has {FactLineCount(raw)} fact line(s) and {raw.Count - FactLineCount(raw)} heading(s); only the first {FactLineCount(raw.Take(keep).ToList())} fact line(s) "
                         + $"are kept (the limit is {maxLines} fact lines, a setting; headings are not counted, but at most {MaxTotalLines(maxLines)} lines are kept in all).");
            raw = raw.Take(keep).ToList();
        }

        var lines = new List<AiccWrImportLine>();
        for (var i = 0; i < raw.Count; i++)
        {
            var value = raw[i];
            if (value.Length > MaxLineChars)
            {
                warnings.Add($"Line {i + 1} is longer than {MaxLineChars} characters and was cut off.");
                value = value[..MaxLineChars];
            }

            lines.Add(new AiccWrImportLine(i + 1, value, AiccWrConstants.RelevanceUnlabelled, AiccWrInjectionSignals.Scan(value)));
        }

        if (lines.Count == 0) warnings.Add("No readable lines were found in the text.");
        if (lines.Any(l => l.Flags.Count > 0)) warnings.Add("Some lines contain instruction-like wording. They are kept as data and never obeyed; delete them if they are not case notes.");
        return new AiccWrParsedNotes(lines, removed, warnings);
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    /// <summary>Headings and fact lines together, the hard bound behind the fact-line limit.</summary>
    public static int MaxTotalLines(int maxFacts) => maxFacts * 2;

    /// <summary>Fact lines: every line that is not a section heading (the same rule the confirmation uses for an unlabelled line).</summary>
    public static int FactLineCount(IReadOnlyList<string> lines) => lines.Count(l => !AiccWrCaseNoteSplitter.IsHeading(l));

    /// <summary>How many leading lines fit: at most <paramref name="maxFacts"/> fact lines and at most twice that many lines in all.</summary>
    private static int KeptLineCount(IReadOnlyList<string> lines, int maxFacts)
    {
        var facts = 0;
        var total = Math.Min(lines.Count, MaxTotalLines(maxFacts));
        for (var i = 0; i < total; i++)
        {
            if (AiccWrCaseNoteSplitter.IsHeading(lines[i])) continue;
            if (++facts > maxFacts) return i;
        }

        return total;
    }
}

/// <summary>Import and confirm (spec section 06, AT-W6): PDF, Word or text becomes numbered case-note lines for a person to confirm. Imported text is
/// untrusted data: it is never obeyed, never placed in a system prompt, and any instruction-like wording is reported and flagged line by line. A
/// confirmed set becomes a draft Writing asset with no model answer yet; a model answer is then created for it by a model-answer-only generation job
/// and goes through the same validators, independent review and human approval as any other asset.</summary>
public interface IAiccWrImportService
{
    Task<AiccWrImportExtraction> ExtractFileAsync(string fileName, string contentType, ReadOnlyMemory<byte> bytes, bool paperScan, AiccActor actor, CancellationToken ct);
    Task<AiccWrImportExtraction> ExtractTextAsync(string text, bool paperScan, AiccActor actor, CancellationToken ct);
    Task<AiccWrImportExtraction> GetAsync(string extractionId, CancellationToken ct);
    Task<AiccAssetDetail> ConfirmAsync(string extractionId, AiccWrImportConfirmRequest request, AiccActor actor, CancellationToken ct);
}

public sealed class AiccWrImportService(
    LearnerDbContext db,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IAiccAssetService assets,
    IEnumerable<IAiccDocumentImporter> importers) : IAiccWrImportService
{
    public async Task<AiccWrImportExtraction> ExtractFileAsync(string fileName, string contentType, ReadOnlyMemory<byte> bytes, bool paperScan, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Importing needs the Content Editor role.");
        var importer = importers.FirstOrDefault()
                       ?? throw ApiException.ServiceUnavailable("aicc_importer_unavailable",
                           "The document importer for PDF and Word files is not available in this deployment yet. You can paste the case-note text instead.", retryable: false);
        var maxBytes = (long)Tunables.AiccWrImportMaxMb.Value * 1024 * 1024;
        if (bytes.Length == 0) throw ApiException.Validation("aicc_import_empty", "The file is empty.");
        if (bytes.Length > maxBytes) throw ApiException.Validation("aicc_import_too_large", $"The file is larger than {Tunables.AiccWrImportMaxMb.Value} MB (a setting).");
        var safeName = SafeFileName(fileName);

        var extracted = await importer.ExtractAsync(safeName, string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType, bytes, ct);
        return await StoreAsync(safeName, extracted.Format, extracted.Text, extracted.Warnings, extracted.InjectionSignals, paperScan, actor, ct);
    }

    public async Task<AiccWrImportExtraction> ExtractTextAsync(string text, bool paperScan, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Importing needs the Content Editor role.");
        if (string.IsNullOrWhiteSpace(text)) throw ApiException.Validation("aicc_import_empty", "Paste the case-note text first.");
        if (text.Length > AiccWrCaseNoteParser.MaxTextChars) throw ApiException.Validation("aicc_import_too_large", "The pasted text is too long.");
        return await StoreAsync("pasted text", "text", text, [], [], paperScan, actor, ct);
    }

    private async Task<AiccWrImportExtraction> StoreAsync(
        string fileName, string format, string text, IReadOnlyList<string> importerWarnings, IReadOnlyList<string> importerSignals, bool paperScan,
        AiccActor actor, CancellationToken ct)
    {
        var parsed = AiccWrCaseNoteParser.Parse(text, paperScan, Tunables.AiccWrMaxCaseNotes.Value);
        var signals = AiccWrInjectionSignals.Merge(importerSignals, AiccWrInjectionSignals.Scan(text));
        var warnings = importerWarnings.Concat(parsed.Warnings).Distinct().ToList();
        var now = AiccHash.NowMicros();
        var extraction = new AiccWrImportExtraction(
            Guid.NewGuid().ToString("N"), "pending", fileName, format, parsed.Lines, warnings, signals, parsed.Removed, paperScan, text.Length,
            AiccHash.Sha256Hex(text), null, now);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(new AiccDocument
            {
                Id = extraction.Id, Kind = AiccWrConstants.DocImportExtraction, RefId = null, Status = "pending",
                BodyJson = JsonSupport.Serialize(extraction), CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now,
            });
            await audit.AppendAsync(actor, "writing.import_extracted", "import", extraction.Id, null,
                new { fileName, format, extraction.TextLength, extraction.TextHash, lines = parsed.Lines.Count, injectionSignals = signals, paperScan, removedBookletLines = parsed.Removed.Count }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return extraction;
    }

    public async Task<AiccWrImportExtraction> GetAsync(string extractionId, CancellationToken ct)
    {
        var doc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == extractionId && d.Kind == AiccWrConstants.DocImportExtraction, ct)
                  ?? throw ApiException.NotFound("aicc_import_not_found", "That import does not exist.");
        return Read(doc);
    }

    private static AiccWrImportExtraction Read(AiccDocument doc)
    {
        var e = JsonSupport.Deserialize<AiccWrImportExtraction?>(doc.BodyJson, null)
                ?? throw ApiException.Conflict("aicc_import_unreadable", "The stored import could not be read.");
        return e with { Status = doc.Status ?? e.Status };
    }

    private static string SafeFileName(string? fileName)
    {
        var name = Path.GetFileName((fileName ?? "").Trim());
        var sb = new StringBuilder();
        foreach (var ch in name) sb.Append(char.IsControl(ch) ? '_' : ch);
        var result = sb.ToString();
        return result.Length == 0 ? "upload" : result.Length <= 200 ? result : result[..200];
    }

    public async Task<AiccAssetDetail> ConfirmAsync(string extractionId, AiccWrImportConfirmRequest request, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Importing needs the Content Editor role.");
        if (!request.Confirmed)
            throw ApiException.Validation("aicc_confirmation_required", "Confirm that the extracted lines are the case notes. Nothing is created until you do.");

        var canonical = AiccWrContentReader.CanonicalProfession(request.Profession)
                        ?? throw ApiException.Validation("aicc_profession_unknown", "That profession is not one the platform rulebooks know.");
        if (!WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(request.LetterType))
            throw ApiException.Validation("aicc_letter_type_invalid", "Choose a letter type: LT-RR, LT-UR, LT-DG, LT-TR, LT-NM or LT-OT.");
        var instruction = (request.TaskInstruction ?? "").Trim();
        if (instruction.Length == 0 || instruction.Length > 2000)
            throw ApiException.Validation("aicc_task_required", "Enter the writing task the candidate sees (1 to 2000 characters).");
        var max = Tunables.AiccWrMaxCaseNotes.Value;
        var lines = (request.Lines ?? Array.Empty<AiccWrImportConfirmLine>()).Select(l => new { Text = (l.Text ?? "").Trim(), Relevance = (l.Relevance ?? AiccWrConstants.RelevanceUnlabelled).Trim().ToLowerInvariant() })
            .Where(l => l.Text.Length > 0).ToList();
        // The limit counts fact lines only. A line the person labelled is a fact; an unlabelled line that reads as a section heading is layout (the same rule as below).
        var factLines = lines.Count(l => l.Relevance != AiccWrConstants.RelevanceUnlabelled || !AiccWrCaseNoteSplitter.IsHeading(l.Text));
        if (factLines == 0 || factLines > max || lines.Count > AiccWrCaseNoteParser.MaxTotalLines(max))
            throw ApiException.Validation("aicc_lines_invalid",
                $"Confirm 1 to {max} case-note fact lines (section headings are not counted, but at most {AiccWrCaseNoteParser.MaxTotalLines(max)} lines in all). This set has {factLines} fact line(s) in {lines.Count} line(s).");
        if (lines.Any(l => l.Text.Length > AiccWrCaseNoteParser.MaxLineChars))
            throw ApiException.Validation("aicc_lines_invalid", $"A case-note line may be at most {AiccWrCaseNoteParser.MaxLineChars} characters.");
        if (lines.Any(l => l.Relevance != AiccWrConstants.RelevanceUnlabelled && !AiccWrConstants.Relevances.Contains(l.Relevance)))
            throw ApiException.Validation("aicc_relevance_invalid", "A relevance label must be essential, supporting, background, irrelevant, or left unlabelled.");
        if ((request.Title?.Length ?? 0) > 250 || (request.Setting?.Length ?? 0) > 256)
            throw ApiException.Validation("aicc_field_too_long", "The title or setting is too long.");

        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == extractionId && d.Kind == AiccWrConstants.DocImportExtraction, ct)
                      ?? throw ApiException.NotFound("aicc_import_not_found", "That import does not exist.");
            if (doc.Status != "pending") throw ApiException.Conflict("aicc_import_not_pending", $"This import is already {doc.Status}.");
            var extraction = Read(doc);

            var notes = new JsonArray();
            for (var i = 0; i < lines.Count; i++)
            {
                var note = new JsonObject { ["n"] = i + 1, ["text"] = lines[i].Text, ["relevance"] = lines[i].Relevance };
                // A section heading ("Past medical history:", a date-only encounter header) is layout, not a patient fact. A line the person gave a relevance label is
                // always kept as a fact, so a wrongly recognised heading is corrected by labelling it at confirmation.
                if (lines[i].Relevance == AiccWrConstants.RelevanceUnlabelled && AiccWrCaseNoteSplitter.IsHeading(lines[i].Text))
                    note["kind"] = AiccWrConstants.NoteKindHeading;
                notes.Add(note);
            }
            var address = new JsonArray();
            foreach (var a in (request.RecipientAddress ?? Array.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x))) address.Add(a.Trim());

            var content = new JsonObject
            {
                ["origin"] = AiccWrConstants.OriginImported,
                ["letterType"] = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(request.LetterType),
                ["profession"] = canonical,
                ["setting"] = request.Setting?.Trim() ?? "",
                ["recipient"] = new JsonObject
                {
                    ["name"] = request.RecipientName?.Trim(), ["role"] = request.RecipientRole?.Trim(), ["knowsPatient"] = request.KnowsPatient, ["address"] = address,
                },
                ["task"] = new JsonObject
                {
                    ["instruction"] = instruction, ["writerRole"] = request.WriterRole?.Trim(), ["todayDate"] = request.TodayDate?.Trim(), ["purpose"] = request.Purpose?.Trim(),
                },
                ["caseNotes"] = notes,
                // Provenance and the injection report sit under a private key: an independent reviewer never receives them.
                ["_import"] = new JsonObject
                {
                    ["extractionId"] = extraction.Id, ["fileName"] = extraction.FileName, ["format"] = extraction.Format, ["textHash"] = extraction.TextHash,
                    ["paperScan"] = extraction.PaperScan, ["removedBookletLines"] = extraction.RemovedBookletLines.Count,
                    ["injectionSignals"] = new JsonArray(extraction.InjectionSignals.Select(s => (JsonNode?)s).ToArray()),
                },
            };

            var title = string.IsNullOrWhiteSpace(request.Title) ? $"{canonical} case notes: {extraction.FileName}" : request.Title.Trim();
            var detail = await assets.CreateAssetAsync(new AiccCreateAssetRequest(
                AiccSkills.Writing, canonical, AiccWrConstants.AssetType, request.Setting?.Trim(), null, title.Length <= 256 ? title : title[..256],
                content.ToJsonString(), null, null, Tunables.AiccWrRequireSecondApproval.Value), actor, ct);

            doc.Status = "confirmed";
            doc.BodyJson = JsonSupport.Serialize(extraction with { Status = "confirmed", AssetId = detail.Asset.Id });
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "writing.import_confirmed", "import", extraction.Id, new { status = "pending" },
                new { status = "confirmed", assetId = detail.Asset.Id, lines = lines.Count, extraction.TextHash }, null, ct);
            await db.SaveChangesAsync(ct);
            return detail;
        }, ct);
    }
}
