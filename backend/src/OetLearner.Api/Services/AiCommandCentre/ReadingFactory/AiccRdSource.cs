using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

/// <summary>Names of the Reading Factory. The content itself comes from the owner's source pack, uploaded into private storage; nothing
/// of it lives in the code.</summary>
public static class AiccRd
{
    /// <summary>The part letter (a, b or c) follows; the job kinds keep their Part A names because stored jobs carry them.</summary>
    public const string AssetTypePrefix = "reading_tb26_part_";

    public const string PlanJob = "reading_part_a_plan";
    public const string WriteJob = "reading_part_a_write";

    public const string StepPlan = "rd.plan";
    public const string StepPassages = "rd.passages";
    public const string StepItems = "rd.items";
    public const string StepSolve = "rd.solve";
    public const string StepLeak = "rd.leak";
    public const string StepValidate = "rd.validate";

    public const string DocSource = "reading_source";
    public const string DocBlueprint = "reading_blueprint";
    public const string DocResult = "reading_result";
    public const string DocSignoff = "reading_signoff";

    public const string Matching = "MatchingTextReference";
}

/// <summary>The fixed shape of one part of the platform's published 20/6/16 paper. Word ranges and the item mix come from the accepted blueprint,
/// never from here.</summary>
public sealed record AiccRdPart(
    string Letter, IReadOnlyList<string> TextKeys, string TextWord, int FirstNumber, int Items, string? ChoiceType, int Options, string Shape)
{
    public static readonly AiccRdPart A = new("A", ["A", "B", "C", "D"], "Text", 1, 20, null, 0,
        "four short texts on one topic, Text A to Text D, and questions 1 to 20 of the types MatchingTextReference, ShortAnswer and SentenceCompletion");

    public static readonly AiccRdPart B = new("B", ["1", "2", "3", "4", "5", "6"], "Extract", 1, 6, "MultipleChoice3", 3,
        "six short workplace extracts, Extract 1 to Extract 6, and one MultipleChoice3 question (options A to C) on each, numbered 1 to 6");

    public static readonly AiccRdPart C = new("C", ["1", "2"], "Text", 7, 16, "MultipleChoice4", 4,
        "two long texts, Text 1 and Text 2, and eight MultipleChoice4 questions (options A to D) on each, numbered 7 to 14 and 15 to 22");

    /// <summary>A job or a draft that names no part is a Part A.</summary>
    public static AiccRdPart Of(string? letter)
        => letter?.Trim().ToUpperInvariant() switch { "B" => B, "C" => C, _ => A };

    public string AssetType => AiccRd.AssetTypePrefix + Letter.ToLowerInvariant();

    public string BlueprintKey => "part_" + Letter.ToLowerInvariant();

    public string TextLabel(int index) => $"{TextWord} {TextKeys[index]}";
}

/// <summary>The files of the source pack that Part A needs, by file name.</summary>
public static class AiccRdFiles
{
    public const string Rules = "rules.json";
    public const string Rubric = "rubric.json";
    public const string Exemplars = "exemplars.json";
    public const string Precedence = "precedence.md";
    public const string FailClosed = "fail_closed_rules.md";
    public const string PaperSchema = "paper.schema.json";

    public const string PlannerPrompt = "01-planner.md";
    public const string PassagePrompt = "02-passage-writer.md";
    public const string ItemPrompt = "03-item-writer.md";
    public const string SolverPrompt = "04-independent-solver.md";
    public const string LeakPrompt = "05-question-only-leakage.md";

    public const string PlannerIo = "01-planner.schema.json";
    public const string PassageIo = "02-passage-writer.schema.json";
    public const string ItemIo = "03-item-writer.schema.json";
    public const string SolverIo = "04-independent-solver.schema.json";
    public const string LeakIo = "05-question-only-leakage.schema.json";

    private static readonly string[] Required =
    [
        Rules, Rubric, Exemplars, Precedence, FailClosed, PaperSchema,
        PlannerPrompt, PassagePrompt, ItemPrompt, SolverPrompt, LeakPrompt,
        PlannerIo, PassageIo, ItemIo, SolverIo, LeakIo,
    ];

    /// <summary>The rulebook carries its version in its file name, so it is recognised by the word, not by one exact name.</summary>
    public static bool IsRulebook(string name)
        => name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && name.Contains("rulebook", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Missing(IEnumerable<string?> names)
    {
        var have = names.Where(n => n is not null).Select(n => n!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = Required.Where(r => !have.Contains(r)).ToList();
        if (!have.Any(IsRulebook)) missing.Insert(0, "the rulebook (.md)");
        return missing;
    }
}

public sealed record AiccRdSourceFile(string Name, string Sha256, long SizeBytes, DateTimeOffset UpdatedAt, string UpdatedBy);

public sealed record AiccRdSourceList(IReadOnlyList<AiccRdSourceFile> Files, IReadOnlyList<string> Missing);

public sealed record AiccRdUpload(string Name, byte[] Bytes);

internal sealed record AiccRdStored(string Sha256, long SizeBytes, string Content);

/// <summary>The complete source pack of one run, read from private storage.</summary>
public sealed class AiccRdPack(IReadOnlyDictionary<string, string> files, string rulebook)
{
    public string Rulebook => rulebook;
    public string this[string name] => files[name];
}

public interface IAiccRdSourceService
{
    Task<AiccRdSourceList> ListAsync(CancellationToken ct);
    Task<AiccRdSourceList> UploadAsync(IReadOnlyList<AiccRdUpload> files, AiccActor actor, CancellationToken ct);

    /// <summary>Every file Part A needs, or a plain 409 that names what is missing.</summary>
    Task<AiccRdPack> LoadAsync(CancellationToken ct);
}

public sealed class AiccRdSourceService(LearnerDbContext db, IAiccTransaction tx, IAiccAuditService audit) : IAiccRdSourceService
{
    private const int MaxFiles = 40;

    public async Task<AiccRdSourceList> ListAsync(CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocSource).OrderBy(d => d.RefId).ToListAsync(ct);
        var files = rows.Select(d =>
        {
            var stored = JsonSupport.Deserialize<AiccRdStored?>(d.BodyJson, null);
            return new AiccRdSourceFile(d.RefId ?? "", stored?.Sha256 ?? "", stored?.SizeBytes ?? 0, d.UpdatedAt, d.CreatedBy);
        }).ToList();
        return new AiccRdSourceList(files, AiccRdFiles.Missing(rows.Select(d => d.RefId)));
    }

    public async Task<AiccRdSourceList> UploadAsync(IReadOnlyList<AiccRdUpload> files, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can upload the Reading source pack.");
        if (files.Count is 0 or > MaxFiles) throw ApiException.Validation("aicc_rd_files_invalid", $"Choose 1 to {MaxFiles} files.");

        var maxBytes = Tunables.AiccBulkMaxFileMb.Value * 1024L * 1024L;
        var utf8 = new UTF8Encoding(false, true);
        var accepted = new List<(string Name, AiccRdStored Stored)>();
        // Everything is checked before anything is saved.
        foreach (var file in files)
        {
            var name = Path.GetFileName(file.Name ?? "").Trim();
            if (name.Contains("holdout", StringComparison.OrdinalIgnoreCase) || name.Contains("passphrase", StringComparison.OrdinalIgnoreCase))
                throw ApiException.Validation("aicc_rd_file_refused", $"'{name}' looks like a holdout or passphrase file. It must never be uploaded. Nothing was saved.");
            if (name.Length is 0 or > 64 || Path.GetExtension(name).ToLowerInvariant() is not (".md" or ".json" or ".csv"))
                throw ApiException.Validation("aicc_rd_file_invalid", $"'{name}' must be a .md, .json or .csv file with a name of at most 64 characters. Nothing was saved.");
            if (file.Bytes.Length == 0 || file.Bytes.Length > maxBytes)
                throw ApiException.Validation("aicc_rd_file_size", $"'{name}' is empty or larger than the allowed size. Nothing was saved.");

            string content;
            try
            {
                content = utf8.GetString(file.Bytes).TrimStart('﻿');
                if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    using var _ = JsonDocument.Parse(content);
                }
            }
            catch (Exception ex) when (ex is DecoderFallbackException or JsonException)
            {
                throw ApiException.Validation("aicc_rd_file_unreadable", $"'{name}' is not readable UTF-8 text or not valid JSON. Nothing was saved.");
            }

            var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Bytes)).ToLowerInvariant();
            accepted.Add((name, new AiccRdStored(sha, file.Bytes.Length, content)));
        }

        await tx.RunAsync(async () =>
        {
            var existing = await db.AiccDocuments.Where(d => d.Kind == AiccRd.DocSource).ToListAsync(ct);
            var now = DateTimeOffset.UtcNow;
            foreach (var (name, stored) in accepted)
            {
                var row = existing.FirstOrDefault(d => string.Equals(d.RefId, name, StringComparison.OrdinalIgnoreCase));
                var before = row is null ? null : JsonSupport.Deserialize<AiccRdStored?>(row.BodyJson, null)?.Sha256;
                if (row is null)
                {
                    row = new AiccDocument { Id = Guid.NewGuid().ToString("N"), Kind = AiccRd.DocSource, CreatedAt = now };
                    db.AiccDocuments.Add(row);
                    existing.Add(row);
                }

                row.RefId = name;
                row.BodyJson = JsonSupport.Serialize(stored);
                row.CreatedBy = actor.Id;
                row.UpdatedAt = now;
                await audit.AppendAsync(actor, "reading.source_uploaded", "reading_source", name,
                    before is null ? null : new { sha256 = before }, new { sha256 = stored.Sha256, sizeBytes = stored.SizeBytes }, null, ct);
            }

            await db.SaveChangesAsync(ct);
        }, ct);

        return await ListAsync(ct);
    }

    public async Task<AiccRdPack> LoadAsync(CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocSource).OrderByDescending(d => d.UpdatedAt).ToListAsync(ct);
        var missing = AiccRdFiles.Missing(rows.Select(d => d.RefId));
        if (missing.Count > 0)
            throw ApiException.Conflict("aicc_reading_source_incomplete", "The Reading source pack is incomplete. Upload: " + string.Join(", ", missing) + ".");

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            if (row.RefId is { } name) files.TryAdd(name, JsonSupport.Deserialize<AiccRdStored?>(row.BodyJson, null)?.Content ?? "");
        // Newest first: when two rulebook versions were uploaded, the latest one governs.
        var rulebook = rows.First(d => d.RefId is not null && AiccRdFiles.IsRulebook(d.RefId)).RefId!;
        return new AiccRdPack(files, files[rulebook]);
    }
}
