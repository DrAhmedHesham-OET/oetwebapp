using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Reading;

/// <summary>One question-paper PDF as the learner player receives it.</summary>
public sealed record ReadingLearnerAssetView(string Id, string? Part, string Title, string DownloadPath);

/// <summary>
/// The learner-facing CONTENT of one Reading paper: the question-paper PDFs and the parts, sections, texts and questions with
/// their stems and learner-safe options (never a key, an explanation or an accepted answer). It is the one builder behind both the
/// live structure endpoint and the copy stored with each published revision (<see cref="ReadingRevisionSnapshot"/>), so an
/// attempt that started on a revision that was later republished is shown exactly what it started on (owner decision R3, 10 Dec 2026).
/// </summary>
public static class ReadingLearnerView
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record Built(IReadOnlyList<ReadingLearnerAssetView> QuestionPaperAssets, IReadOnlyList<object> Parts);

    private static string? PublicText(string? value)
        => value?.StartsWith("AI Command Centre draft", StringComparison.Ordinal) == true ? null : value;

    public static async Task<Built> BuildAsync(LearnerDbContext db, string paperId, CancellationToken ct)
    {
        // Official OET Reading is PDF-first. Question-paper booklets are part of computer-based delivery and must be returned
        // even though the legacy paper-simulation flag (AllowPaperReadingMode) stays permanently off.
        var assetRows = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.PaperId == paperId
                && a.Role == PaperAssetRole.QuestionPaper
                && a.IsPrimary
                && (a.Part == "A" || a.Part == "B" || a.Part == "C"
                    || a.Part == "B1" || a.Part == "B2" || a.Part == "B3"
                    || a.Part == "B4" || a.Part == "B5" || a.Part == "B6"
                    || a.Part == "C1" || a.Part == "C2")
                && a.MediaAsset != null
                && a.MediaAsset.Status == MediaAssetStatus.Ready)
            .Include(a => a.MediaAsset)
            .OrderBy(a => a.DisplayOrder)
            .ThenBy(a => a.Part)
            .ToListAsync(ct);
        var assets = assetRows
            .Select(a => new ReadingLearnerAssetView(
                a.Id,
                a.Part,
                a.Title ?? a.MediaAsset!.OriginalFilename,
                $"/v1/media/{a.MediaAssetId}/content"))
            .ToList();

        var parts = await db.ReadingParts.AsNoTracking()
            .Where(p => p.PaperId == paperId)
            .Include(p => p.Texts.OrderBy(t => t.DisplayOrder))
            .Include(p => p.Sections.OrderBy(s => s.DisplayOrder)).ThenInclude(s => s.Questions.OrderBy(q => q.DisplayOrder))
            .Include(p => p.Questions.OrderBy(q => q.DisplayOrder))
            .OrderBy(p => p.PartCode)
            .ToListAsync(ct);

        // Project every question to the learner-safe shape. Critical: no key, explanation or synonym ever appears here.
        var projected = parts.Select(p => (object)new
        {
            p.Id,
            partCode = p.PartCode.ToString(),
            p.TimeLimitMinutes,
            p.MaxRawScore,
            Instructions = PublicText(p.Instructions),
            sections = ReadingStructureService.ProjectLearnerSections(p).Select(section => new
            {
                section.Id,
                sectionCode = section.SectionCode.ToString(),
                section.DisplayOrder,
                section.MaxRawScore,
                section.ContentPaperAssetId,
                questions = section.Questions.Select(q => new
                {
                    q.Id,
                    q.ReadingSectionId,
                    ReadingTextId = p.PartCode == ReadingPartCode.A ? null : q.ReadingTextId,
                    q.DisplayOrder,
                    q.Points,
                    questionType = q.QuestionType.ToString(),
                    q.Stem,
                    options = ReadingLearnerSafeProjection.ProjectOptions(q.OptionsJson),
                }),
            }),
            texts = p.Texts.Select(t => new
            {
                t.Id, t.DisplayOrder, t.Title, Source = PublicText(t.Source), t.BodyHtml, t.WordCount, t.TopicTag,
            }),
            questions = p.Questions.Select(q => new
            {
                q.Id,
                q.ReadingSectionId,
                ReadingTextId = p.PartCode == ReadingPartCode.A ? null : q.ReadingTextId,
                q.DisplayOrder,
                q.Points,
                questionType = q.QuestionType.ToString(),
                q.Stem,
                // options visible; correct answer + explanation + synonyms NOT.
                options = ReadingLearnerSafeProjection.ProjectOptions(q.OptionsJson),
            }),
        }).ToList();

        return new Built(assets, projected);
    }

    /// <summary>The stored form of a built view: <c>{ "questionPaperAssets": [...], "parts": [...] }</c> in the API's own casing.</summary>
    public static string Serialize(Built built)
        => JsonSerializer.Serialize(new { questionPaperAssets = built.QuestionPaperAssets, parts = built.Parts }, Json);

    /// <summary>A stored view as detached JSON elements ready to put into a response, or null when it cannot be read.</summary>
    public static (JsonElement QuestionPaperAssets, JsonElement Parts)? TryRead(string? viewJson)
    {
        if (string.IsNullOrWhiteSpace(viewJson)) return null;
        try
        {
            var root = JsonSerializer.Deserialize<JsonElement>(viewJson, Json);
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("questionPaperAssets", out var assets) || assets.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var safeParts = parts.Deserialize<JsonArray>()!;
            foreach (var part in safeParts.OfType<JsonObject>())
            {
                part["instructions"] = PublicText(part["instructions"]?.ToString());
                if (part["texts"] is JsonArray texts)
                    foreach (var text in texts.OfType<JsonObject>())
                        text["source"] = PublicText(text["source"]?.ToString());
                if (part["partCode"]?.ToString() is "B" or "C") continue;
                HideTextLinks(part);
                if (part["sections"] is JsonArray sections)
                    foreach (var section in sections.OfType<JsonObject>()) HideTextLinks(section);
            }
            return (assets, JsonSerializer.SerializeToElement(safeParts));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void HideTextLinks(JsonObject group)
    {
        if (group["questions"] is JsonArray questions)
            foreach (var question in questions.OfType<JsonObject>()) question["readingTextId"] = null;
    }
}
