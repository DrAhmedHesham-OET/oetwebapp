using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>Maps an approved Writing asset to the neutral printable document (AT-W7, F04). Every export format (PDF, editable document, website data,
/// Markdown) is rendered from this by the shared export layer, so the visible text of each format can be checked against the one approved version.
/// Every text is copied verbatim from the version; the version number, content hash and rulebook version travel as metadata, and every model-answer
/// paragraph carries the stable ids of its sentences.</summary>
public sealed class AiccWrPrintMapper : IAiccPrintMapper
{
    public bool Handles(string skill, string assetType)
        => string.Equals(skill, AiccSkills.Writing, StringComparison.Ordinal) && string.Equals(assetType, AiccWrConstants.AssetType, StringComparison.Ordinal);

    public AiccPrintDocument Map(AiccAsset asset, AiccAssetVersion version)
    {
        var c = AiccWrContentReader.Read(version.ContentJson);
        var blocks = new List<AiccPrintBlock>();

        if (!string.IsNullOrWhiteSpace(c.Task.Instruction))
        {
            blocks.Add(new AiccPrintBlock("heading", "Writing task"));
            blocks.Add(new AiccPrintBlock("paragraph", c.Task.Instruction!, null, "task"));
        }

        if (c.Notes.Count > 0)
        {
            // The line numbers are printed: every model-answer sentence cites them, so a reader of the export can follow the evidence.
            blocks.Add(new AiccPrintBlock("heading", "Case notes"));
            blocks.Add(new AiccPrintBlock("list", "", c.Notes.Select(n => $"{n.N}. {n.Text}").ToList(), "case-notes"));
        }

        if (c.ModelAnswer is { } letter)
        {
            blocks.Add(new AiccPrintBlock("heading", "Model answer"));
            // The platform layout: the address block first, then the date (the same order as the Model Answer PDF and the stored Model Answer text).
            if (letter.RecipientBlock.Count > 0) blocks.Add(new AiccPrintBlock("paragraph", string.Join('\n', letter.RecipientBlock), null, "recipient"));
            if (!string.IsNullOrWhiteSpace(letter.Date)) blocks.Add(new AiccPrintBlock("paragraph", letter.Date!, null, "date"));
            if (!string.IsNullOrWhiteSpace(letter.Salutation)) blocks.Add(new AiccPrintBlock("paragraph", letter.Salutation!, null, "salutation"));
            if (!string.IsNullOrWhiteSpace(letter.ReLine)) blocks.Add(new AiccPrintBlock("paragraph", letter.ReLine!, null, "re-line"));
            foreach (var run in AiccWrContentReader.ParagraphRuns(letter))
                blocks.Add(new AiccPrintBlock("paragraph", string.Join(' ', run.Select(i => letter.Sentences[i].Text)), null, string.Join(',', run.Select(i => letter.Sentences[i].Id))));
            if (!string.IsNullOrWhiteSpace(letter.Closing)) blocks.Add(new AiccPrintBlock("paragraph", letter.Closing!, null, "closing"));
            if (!string.IsNullOrWhiteSpace(letter.SignOff)) blocks.Add(new AiccPrintBlock("paragraph", letter.SignOff!, null, "sign-off"));
            // The stable sentence ids, their paragraph roles and the case-note lines each rests on. It sits inside the model-answer section, so an
            // export that separates answer parts treats it as one.
            if (letter.Sentences.Count > 0)
                blocks.Add(new AiccPrintBlock("keyvalue", "Sentence ids and sources",
                    letter.Sentences.Select(s => $"{s.Id} {s.ParagraphRole} [{(s.SourceRefs.Count == 0 ? "no line" : string.Join(", ", s.SourceRefs))}]").ToList(), "modelAnswer.sentences"));
        }

        // The shared export layer prints the version number, content hash and rulebook version in its own Provenance section; these are the Writing facts.
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Letter type"] = c.LetterType ?? "",
            ["Case-note lines"] = c.Notes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Model answer body words (platform convention)"] = AiccWrWordCount.BodyWords(c.ModelAnswer).ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        var subtitle = $"{c.Profession ?? asset.Profession} - {AiccWrPrompts.LetterTypeLabel(c.LetterType)} - version {version.VersionNumber}";
        return new AiccPrintDocument(asset.Title, subtitle, blocks, metadata);
    }
}

public sealed record AiccWrWebsiteCompanion(IReadOnlyList<string> CaseNoteLines, string? ModelAnswerLetterText, int? BodyWords);

public sealed record AiccWrWebsiteExport(
    string VersionId, int VersionNumber, string ContentHash, WritingTaskImportJson ImportJson, AiccWrWebsiteCompanion Companion, IReadOnlyList<string> Notes);

/// <summary>The website import JSON in the EXACT shape of the existing <see cref="WritingTaskImportJson"/> (the same record the admin task importer
/// accepts), built by a pure mapping. Publication to the live site is not automated here: approved assets publish inside the Command Centre library,
/// and this JSON feeds the website's existing admin import, where a person decides.</summary>
public static class AiccWrWebsiteJson
{
    /// <summary>The standard exam durations (5 minutes reading, 40 minutes writing), the same defaults a new website Writing task starts with.</summary>
    public const int ReadingTimeSeconds = 300;
    public const int WritingTimeSeconds = 2400;

    public static AiccWrWebsiteExport Map(AiccAsset asset, AiccAssetVersion version)
    {
        var c = AiccWrContentReader.Read(version.ContentJson);
        var title = asset.Title.Length <= 200 ? asset.Title : asset.Title[..200];
        var import = new WritingTaskImportJson
        {
            TaskTitle = title,
            InternalCode = null,
            Profession = AiccWrContentReader.CanonicalProfession(c.Profession ?? asset.Profession) ?? (c.Profession ?? asset.Profession ?? ""),
            TaskType = WritingLetterTypeTaxonomy.NormalizeCatalogueLetterType(c.LetterType),
            Duration = new WritingImportDuration { ReadingTimeSeconds = ReadingTimeSeconds, WritingTimeSeconds = WritingTimeSeconds },
            CaseNotes = new WritingImportCaseNotes { TodayDate = c.Task.TodayDate, CandidateRole = c.Task.WriterRole },
            WritingTask = new WritingImportWritingTask
            {
                Instruction = c.Task.Instruction ?? "",
                FixedInstructions = null,
                WordGuide = new WritingImportWordGuide { Min = Tunables.AiccWrWordMin.Value, Max = Tunables.AiccWrWordMax.Value },
            },
            Marking = new WritingImportMarking { ExpectedPurpose = c.Task.Purpose, ExpectedAction = c.Task.ExpectedAction },
        };

        var notes = new List<string>
        {
            "Paste this JSON into the website's existing Writing task import. It does not publish anything.",
            "The website imports the case notes and the model answer through their own editors: copy the lines and the letter text below.",
        };
        if (string.IsNullOrWhiteSpace(c.Task.Instruction)) notes.Add("The task has no instruction text: the import needs one.");
        if (string.IsNullOrWhiteSpace(c.Task.TodayDate)) notes.Add("The task has no 'today' date.");
        var companion = new AiccWrWebsiteCompanion(
            c.Notes.Select(n => n.Text).ToList(), c.ModelAnswer is null ? null : AiccWrContentReader.LetterText(c.ModelAnswer),
            c.ModelAnswer is null ? null : AiccWrWordCount.BodyWords(c.ModelAnswer));
        return new AiccWrWebsiteExport(version.Id, version.VersionNumber, version.ContentHash, import, companion, notes);
    }
}

public interface IAiccWrExportService
{
    Task<AiccWrWebsiteExport> WebsiteJsonAsync(string versionId, CancellationToken ct);
}

public sealed class AiccWrExportService(LearnerDbContext db) : IAiccWrExportService
{
    public async Task<AiccWrWebsiteExport> WebsiteJsonAsync(string versionId, CancellationToken ct)
    {
        var version = await db.AiccAssetVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, ct)
                      ?? throw ApiException.NotFound("aicc_version_not_found", "That version does not exist.");
        var asset = await db.AiccAssets.AsNoTracking().FirstAsync(a => a.Id == version.AssetId, ct);
        if (asset.Skill != AiccSkills.Writing || asset.AssetType != AiccWrConstants.AssetType)
            throw ApiException.Validation("aicc_asset_type_invalid", "That version is not a Writing task.");
        if (version.Status is not (AiccAssetStatuses.Approved or AiccAssetStatuses.Staged or AiccAssetStatuses.Published))
            throw ApiException.Conflict("aicc_not_approved", $"Website data is produced only for an approved version; this one is {version.Status}.");
        if (AiccHash.Sha256Hex(version.ContentJson) != version.ContentHash)
            throw ApiException.Conflict("aicc_content_tampered", "The version content no longer matches its recorded hash.");
        return AiccWrWebsiteJson.Map(asset, version);
    }
}
