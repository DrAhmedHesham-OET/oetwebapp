using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Library;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Listening;
using OetLearner.Api.Services.Reading;
using static OetLearner.Api.Services.AiCommandCentre.ReadingFactory.AiccRdText;

namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

public sealed record AiccRdDraftPaperBody(string? VersionA, string? VersionB, string? VersionC, string? Title);

public sealed record AiccRdDraftPaperView(string PaperId, string Title, bool Created, IReadOnlyList<string> Issues, List<string> PatternAlerts);

/// <summary>Which factory versions (A, B, C in that order) a platform paper was made from.</summary>
public sealed record AiccRdPaperLink(string Skill, List<string> VersionIds);
public sealed record AiccDifficultyReview(bool PartA, bool PartB, bool PartC, bool Whole, string? Evidence,
    List<string>? PatternAlerts = null, string? PatternEvidence = null);
internal sealed record AiccDifficultyRecord(string Revision, AiccDifficultyReview Review);

/// <summary>A paper made from factory drafts cannot be published until each of its three parts has passed stages 06, 07 and 09.</summary>
public static class AiccRdPaperGate
{
    internal const string Difficulty = "factory_difficulty";
    internal const string Imported = "factory_import_revision";

    internal static async Task<string> RevisionAsync(LearnerDbContext db, string paperId, AiccRdPaperLink link, CancellationToken ct, bool importing = false)
    {
        var files = await db.ContentPaperAssets.AsNoTracking().Where(a => a.PaperId == paperId && a.IsPrimary)
            .OrderBy(a => a.Id).Select(a => new { a.Role, a.Part, a.MediaAssetId, a.MediaAsset!.Sha256 }).ToListAsync(ct);
        if (!importing && AiccRd.IsListening(link.Skill) && !files.Any(f => f.Role == PaperAssetRole.Audio))
            throw ApiException.Conflict("aicc_difficulty_audio", "Load the paper with the complete recording before assessing Listening difficulty.");

        var revisions = new List<object> { paperId, link, files };
        if (AiccRd.IsListening(link.Skill))
        {
            var parts = db.ListeningParts.Where(p => p.PaperId == paperId);
            var questions = db.ListeningQuestions.Where(q => q.PaperId == paperId);
            revisions.Add(await parts.AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct));
            revisions.Add(await db.ListeningExtracts.AsNoTracking().Where(e => parts.Any(p => p.Id == e.ListeningPartId)).OrderBy(e => e.Id).ToListAsync(ct));
            revisions.Add(await questions.AsNoTracking().OrderBy(q => q.Id).Select(q => new {
                q.Id, q.ListeningPartId, q.ListeningExtractId, q.QuestionNumber, q.DisplayOrder, q.Points, q.QuestionType,
                q.Stem, q.CorrectAnswerJson, q.AcceptedSynonymsJson, q.CaseSensitive, q.ExplanationMarkdown,
                q.TranscriptEvidenceText, q.TranscriptEvidenceStartMs, q.TranscriptEvidenceEndMs, q.SpeakerAttitude
            }).ToListAsync(ct));
            revisions.Add(await db.ListeningQuestionOptions.AsNoTracking().Where(o => questions.Any(q => q.Id == o.ListeningQuestionId)).OrderBy(o => o.Id).ToListAsync(ct));
        }
        else
        {
            var parts = db.ReadingParts.Where(p => p.PaperId == paperId);
            revisions.Add(await parts.AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct));
            revisions.Add(await db.ReadingTexts.AsNoTracking().Where(t => parts.Any(p => p.Id == t.ReadingPartId)).OrderBy(t => t.Id).ToListAsync(ct));
            revisions.Add(await db.ReadingSections.AsNoTracking().Where(s => parts.Any(p => p.Id == s.ReadingPartId)).OrderBy(s => s.Id).ToListAsync(ct));
            revisions.Add(await db.ReadingQuestions.AsNoTracking().Where(q => parts.Any(p => p.Id == q.ReadingPartId)).OrderBy(q => q.Id)
                .Select(q => new {
                    q.Id, q.ReadingPartId, q.ReadingSectionId, q.ReadingTextId, q.DisplayOrder, q.Points, q.QuestionType,
                    q.Stem, q.OptionsJson, q.ParagraphIndex, q.CorrectAnswerJson, q.AcceptedSynonymsJson, q.CaseSensitive,
                    q.ExplanationMarkdown, q.EvidenceSentence, q.DistractorRationaleJson, q.OptionDistractorsJson, q.BoxExplanationsJson
                }).ToListAsync(ct));
        }
        var revision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(revisions)));
        if (!importing)
        {
            var original = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == Imported && d.RefId == paperId)
                .Select(d => d.BodyJson).SingleOrDefaultAsync(ct);
            if (original != JsonSerializer.Serialize(revision))
                throw ApiException.Conflict("aicc_difficulty_revision", "The paper has changed or lacks an import record. Preserve any edits in a new factory version, then archive the old draft and load the checked versions again.");
        }
        return revision;
    }

    internal static bool Reviewed(List<AiccRdSignoff> history, bool final)
    {
        var academic = history.FindLastIndex(s => s.Stage == "06");
        var clinical = history.FindLastIndex(s => s.Stage == "07");
        var acceptance = history.FindLastIndex(s => s.Stage == "09");
        return academic >= 0 && clinical > academic
            && history[academic].Decision == "pass" && !string.IsNullOrWhiteSpace(history[academic].Note)
            && history[clinical].Decision == "pass"
            && (!final || (acceptance > clinical && history[acceptance].Decision == "pass"));
    }

    public static async Task EnsureSignedOffAsync(LearnerDbContext db, string paperId, CancellationToken ct)
    {
        var body = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocPaper && d.RefId == paperId)
            .Select(d => new { d.Status, d.BodyJson }).SingleOrDefaultAsync(ct);
        if (body is null) return;
        if (body.Status != AiccRdDraftPaperService.Loaded)
            throw new InvalidOperationException("Finish loading the factory paper before publication.");
        var link = JsonSupport.Deserialize<AiccRdPaperLink?>(body.BodyJson, null)
                   ?? throw new InvalidOperationException("The record linking this paper to its factory drafts cannot be read.");
        var ids = link.VersionIds;
        if (ids is not { Count: 3 } || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct().Count() != 3)
            throw new InvalidOperationException("The paper needs three distinct part versions.");
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocSignoff && d.RefId != null && ids.Contains(d.RefId))
            .Select(d => new { d.RefId, d.BodyJson }).ToListAsync(ct);
        var missing = new List<string>();
        for (var i = 0; i < ids.Count; i++)
        {
            var signoffs = JsonSerializer.Deserialize<List<AiccRdSignoff>>(rows.FirstOrDefault(r => r.RefId == ids[i])?.BodyJson ?? "[]") ?? [];
            if (!Reviewed(signoffs, final: true))
                missing.Add($"Part {(char)('A' + i)} needs stages 06, 07 and 09 in order with evidence at stage 06");
        }

        if (missing.Count > 0)
            throw new InvalidOperationException("This paper was made by a factory and cannot be published yet. Missing sign-off: " + string.Join(", ", missing) + ".");

        var stored = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == Difficulty && d.RefId == paperId)
            .Select(d => d.BodyJson).SingleOrDefaultAsync(ct);
        var record = stored is null ? null : JsonSupport.Deserialize<AiccDifficultyRecord?>(stored, null);
        if (record?.Review is not { PartA: true, PartB: true, PartC: true, Whole: true }
            || string.IsNullOrWhiteSpace(record.Review.Evidence) || record.Revision != await RevisionAsync(db, paperId, link, ct))
            throw new InvalidOperationException("Record passing difficulty results for each part and the complete current paper in the AI Command Centre.");
        var alerts = await AiccRdDraftPaperService.CheckSourcesAsync(db, link.Skill, paperId, ids, ct, forPass: true);
        if (!PatternsReviewed(record.Review, alerts))
            throw new InvalidOperationException("Reopen the draft and record the editor's review of the current answer patterns.");
    }

    internal static bool PatternsReviewed(AiccDifficultyReview review, List<string> alerts) =>
        alerts.SequenceEqual(review.PatternAlerts ?? []) &&
        (alerts.Count == 0 || !string.IsNullOrWhiteSpace(review.PatternEvidence));

    /// <summary>A copy of a factory paper keeps the same gate and stays hidden; the caller saves.</summary>
    public static async Task CarryToCopyAsync(LearnerDbContext db, string sourcePaperId, ContentPaper copy, CancellationToken ct)
    {
        var link = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Kind == AiccRd.DocPaper && d.RefId == sourcePaperId, ct);
        if (link is null) return;
        copy.CandidateVisible = false;
        var now = DateTimeOffset.UtcNow;
        db.AiccDocuments.Add(new AiccDocument
        {
            Id = Guid.NewGuid().ToString("N"), Kind = AiccRd.DocPaper, RefId = copy.Id, Status = link.Status, BodyJson = link.BodyJson,
            CreatedBy = copy.CreatedByAdminId ?? link.CreatedBy, CreatedAt = now, UpdatedAt = now,
        });
    }
}

public interface IAiccRdDraftPaperService
{
    Task RecordDifficultyAsync(string skill, string paperId, AiccDifficultyReview review, AiccActor actor, CancellationToken ct);
    /// <summary>Loads one Part A, B and C draft into a platform paper that stays a draft and hidden from learners.</summary>
    Task<AiccRdDraftPaperView> CreateAsync(string skill, AiccRdDraftPaperBody body, AiccActor actor, CancellationToken ct);
}

public sealed class AiccRdDraftPaperService(
    LearnerDbContext db, IAiccRdService factory, IContentPaperService papers, IReadingStructureService reading, IListeningAuthoringService listening,
    IFileStorage storage, IOptions<StorageOptions> storageOptions, IAiccAuditService audit, IAiccTransaction tx,
    IContentTextExtractionService extraction) : IAiccRdDraftPaperService
{
    private const string Loading = "loading";
    public async Task RecordDifficultyAsync(string skill, string paperId, AiccDifficultyReview review, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "A Super Admin must record the difficulty review.");
        if (string.IsNullOrWhiteSpace(review.Evidence))
            throw ApiException.Validation("aicc_difficulty_evidence", "Enter a reference to the independent review and learner results.");
        await tx.RunAsync(async () =>
        {
            var source = await db.AiccDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Kind == AiccRd.DocPaper && d.RefId == paperId, ct);
            var link = source is null ? null : JsonSupport.Deserialize<AiccRdPaperLink?>(source.BodyJson, null);
            if (source?.Status != Loaded || link is null || link.Skill != skill)
                throw ApiException.Conflict("aicc_difficulty_paper", "Choose a fully loaded paper for this skill.");
            var revision = await AiccRdPaperGate.RevisionAsync(db, paperId, link, ct);
            var passed = review.PartA && review.PartB && review.PartC && review.Whole;
            if (passed)
            {
                var alerts = await CheckSourcesAsync(db, skill, paperId, link.VersionIds, ct, forPass: true);
                if (!AiccRdPaperGate.PatternsReviewed(review, alerts))
                    throw ApiException.Conflict("aicc_difficulty_patterns", "Reopen the draft and reference the editor's decision on the current answer patterns.");
            }
            var doc = await db.AiccDocuments.SingleOrDefaultAsync(d => d.Kind == AiccRdPaperGate.Difficulty && d.RefId == paperId, ct);
            var now = DateTimeOffset.UtcNow;
            if (doc is null)
            {
                doc = new AiccDocument { Id = Guid.NewGuid().ToString("N"), Kind = AiccRdPaperGate.Difficulty, RefId = paperId, CreatedAt = now, CreatedBy = actor.Id };
                db.AiccDocuments.Add(doc);
            }
            doc.Status = passed ? "pass" : "hold";
            doc.UpdatedAt = now;
            doc.BodyJson = JsonSupport.Serialize(new AiccDifficultyRecord(revision, review));
            await audit.AppendAsync(actor, skill + ".difficulty_review", "content_paper", paperId, null,
                new { revision, review.PartA, review.PartB, review.PartC, review.Whole }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    internal static async Task<List<string>> CheckSourcesAsync(LearnerDbContext db, string skill, string paperId,
        IReadOnlyList<string> versionIds, CancellationToken ct, bool forPass)
    {
        if (string.IsNullOrWhiteSpace(skill) || versionIds is null || versionIds.Count != 3 ||
            versionIds.Any(string.IsNullOrWhiteSpace) || versionIds.Distinct(StringComparer.Ordinal).Count() != versionIds.Count)
            throw ApiException.Conflict("aicc_difficulty_duplicate", "The factory paper is missing its source versions.");

        var rows = await (
            from d in db.AiccDocuments.AsNoTracking()
            join p in db.ContentPapers.AsNoTracking() on d.RefId equals p.Id
            where d.Kind == AiccRd.DocPaper && d.Status == Loaded && p.Status != ContentStatus.Archived
            select new { PaperId = p.Id, d.BodyJson }).ToListAsync(ct);

        var peerIds = new HashSet<string>(StringComparer.Ordinal);
        var own = false;
        foreach (var row in rows)
        {
            var link = JsonSupport.Deserialize<AiccRdPaperLink?>(row.BodyJson, null);
            if (link is not null && !string.IsNullOrWhiteSpace(link.Skill) && link.Skill != skill) continue;
            if (link is null || string.IsNullOrWhiteSpace(link.Skill) || link.VersionIds is null ||
                link.VersionIds.Count != 3 || link.VersionIds.Any(string.IsNullOrWhiteSpace))
                throw ApiException.Conflict("aicc_difficulty_duplicate", "A loaded factory paper link is missing its source versions.");
            if (row.PaperId == paperId)
            {
                if (!link.VersionIds.SequenceEqual(versionIds, StringComparer.Ordinal))
                    throw ApiException.Conflict("aicc_difficulty_duplicate", "The factory paper source does not match.");
                own = true;
            }
            else if (!link.VersionIds.SequenceEqual(versionIds, StringComparer.Ordinal))
                peerIds.UnionWith(link.VersionIds);
        }
        if (!own)
            throw ApiException.Conflict("aicc_difficulty_duplicate", "The factory paper source is missing.");

        if (forPass && peerIds.Overlaps(versionIds))
            throw ApiException.Conflict("aicc_difficulty_duplicate", "Another paper uses one of these parts. Check the selected versions.");

        var ids = versionIds.Union(peerIds).ToList();
        var versions = await db.AiccAssetVersions.AsNoTracking().Where(v => ids.Contains(v.Id)).Select(v => new { v.Id, v.ContentJson, v.ContentHash }).ToListAsync(ct);
        if (versions.Count != ids.Count)
            throw ApiException.Conflict("aicc_difficulty_duplicate", "A factory source version is missing.");
        foreach (var v in versions)
            if (AiccHash.Sha256Hex(v.ContentJson) != v.ContentHash)
                throw ApiException.Conflict("aicc_difficulty_duplicate", "A factory source version could not be verified.");
        var byId = versions.ToDictionary(v => v.Id);

        static ApiException InvalidPart() => ApiException.Conflict("aicc_difficulty_duplicate", "A factory part is incomplete. Check its texts and questions before recording a pass.");
        JsonObject Paper(string id) => ParseObject(byId[id].ContentJson) ?? throw InvalidPart();
        var alerts = AiccRdPatterns.PaperAlerts(Paper(versionIds[1]), Paper(versionIds[2]),
            peerIds.Select(Paper).Where(p => AiccRdReport.PartOf(p).ChoiceType is not null));
        if (!forPass) return alerts;

        List<string> KeysFor(string id)
        {
            var paper = Paper(id);
            if (versionIds.Contains(id) && AiccRdReport.PaperProblems(paper).Count != 0) throw InvalidPart();
            var part = AiccRdReport.PartOf(paper);
            var keys = new List<string>();
            foreach (var text in Objects(paper["texts"]))
            {
                var body = Normalise(Str(text, "body"));
                if (body.Length > 0) keys.Add("T:" + body);
            }
            if (keys.Count != part.TextKeys.Count) throw InvalidPart();
            if (part.ChoiceType is null) return keys;
            foreach (var item in Objects(paper["items"]))
            {
                if (item["revised"] is not JsonObject revised || revised["options"] is not JsonObject options) throw InvalidPart();
                var stem = Normalise(Str(revised, "stem"));
                if (stem.Length == 0) throw InvalidPart();
                var values = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var label in "ABCD")
                {
                    if (options[label.ToString()] is JsonValue value && value.TryGetValue<string>(out var raw))
                    {
                        var option = Normalise(raw);
                        if (option.Length > 0) values.Add(option);
                    }
                }
                if (values.Count != part.Options) throw InvalidPart();
                keys.Add("Q:" + JsonSerializer.Serialize(new { stem, values }));
            }
            if (keys.Count != part.TextKeys.Count + part.Items) throw InvalidPart();
            return keys;
        }

        var candidateKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in versionIds)
            foreach (var key in KeysFor(id))
                if (!candidateKeys.Add(key))
                    throw ApiException.Conflict("aicc_difficulty_duplicate", "This paper repeats factory content.");

        foreach (var id in peerIds)
            if (candidateKeys.Overlaps(KeysFor(id)))
                throw ApiException.Conflict("aicc_difficulty_duplicate", "Another paper uses the same passage, script or multiple-choice question.");
        return alerts;
    }

    internal const string Loaded = "loaded";
    private const string Instructions = "AI Command Centre draft. Not approved. Not for learners.";

    private sealed record Part(string Letter, string VersionId, JsonObject Paper, AiccRdExportFile QuestionPaper, bool Draft);

    /// <summary>A finished audio run for exactly these versions: the programme, and where each extract and each answer is heard, in ms.</summary>
    private sealed record Audio(string Verdict, byte[] Mp3, int Seconds, Dictionary<string, (int Start, int End)> Extracts, Dictionary<string, (int Start, int End)> Answers);

    // ponytail: one load at a time in this process, so a double click cannot make two papers. Two API processes still could.
    private static readonly SemaphoreSlim OneLoad = new(1, 1);

    public async Task<AiccRdDraftPaperView> CreateAsync(string skill, AiccRdDraftPaperBody body, AiccActor actor, CancellationToken ct)
    {
        await OneLoad.WaitAsync(ct);
        try
        {
            return await LoadAsync(skill, body, actor, ct);
        }
        finally
        {
            OneLoad.Release();
        }
    }

    private async Task<AiccRdDraftPaperView> LoadAsync(string skill, AiccRdDraftPaperBody body, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Loading a draft into the platform needs the Content Editor role.");
        var ids = new[] { body.VersionA, body.VersionB, body.VersionC }.Select(v => v?.Trim() ?? "").ToList();
        if (ids.Any(v => v.Length == 0)) throw ApiException.Validation("aicc_rd_paper_parts", "Choose one version for each of Part A, B and C.");

        var serialised = JsonSupport.Serialize(new AiccRdPaperLink(skill, ids));
        // The oldest link whose paper is still in use: an archived load or a later copy must not make another paper every time.
        var links = await db.AiccDocuments.Where(d => d.Kind == AiccRd.DocPaper && d.BodyJson == serialised).OrderBy(d => d.CreatedAt).ToListAsync(ct);
        var paperIds = links.Select(l => l.RefId).ToList();
        var live = await db.ContentPapers.Where(p => paperIds.Contains(p.Id) && p.Status != ContentStatus.Archived).ToListAsync(ct);
        var link = links.FirstOrDefault(l => live.Any(p => p.Id == l.RefId));
        var existing = live.FirstOrDefault(p => p.Id == link?.RefId);
        // A finished load is never overwritten: people may have edited the paper since.
        if (existing is not null && link!.Status == Loaded)
            return new AiccRdDraftPaperView(existing.Id, existing.Title, false, [], await CheckSourcesAsync(db, skill, existing.Id, ids, ct, forPass: false));

        // Read and render everything first, so a wrong or unusable version leaves nothing behind.
        var parts = new List<Part>();
        for (var i = 0; i < ids.Count; i++)
        {
            var letter = ((char)('A' + i)).ToString();
            var version = await factory.VersionAsync(skill, ids[i], ct);
            var paper = ParseObject(version.ContentJson) ?? throw ApiException.Conflict("aicc_rd_content_unreadable", "That version is not a factory paper.");
            if (AiccRdReport.PartOf(paper).Letter != letter || Objects(paper["items"]).Count == 0 || Objects(paper["texts"]).Count == 0)
                throw ApiException.Validation("aicc_rd_paper_parts", $"The version chosen for Part {letter} is not a Part {letter} paper.");
            parts.Add(new Part(letter, ids[i], paper, await factory.ExportAsync(skill, ids[i], "candidate", "pdf", actor, ct), !AiccLibStatuses.IsExportable(version.Status)));
        }

        var isListening = AiccRd.IsListening(skill);
        // Audio made after a load is not added to that paper: archive the draft and load it again.
        var audio = isListening ? await AudioAsync(ids, ct) : null;
        // The first part's own title starts "Reading Part A:", which named a whole paper after one part.
        var topic = System.Text.RegularExpressions.Regex.Replace(Str(parts[0].Paper, "title") ?? "", @"^\w+ Part [ABC]:\s*", "");
        var title = string.IsNullOrWhiteSpace(body.Title) ? $"{AiccRd.Name(skill)} full paper (Parts A, B and C): {topic}" : body.Title.Trim();
        title = "[AICC DRAFT, NOT APPROVED] " + (title.Length > 140 ? title[..140] : title);

        var row = existing;
        if (row is null)
        {
            var slug = $"aicc-{(isListening ? "listening" : "reading")}-{Guid.NewGuid():N}";
            var created = await papers.CreateAsync(new ContentPaperCreate(isListening ? "listening" : "reading", title, slug, null, true, null,
                isListening ? 45 : 60, null, null, 0, "aicc-draft", "AI Command Centre draft, not approved", false), actor.Id, ct);
            row = await db.ContentPapers.FirstAsync(p => p.Id == created.Id, ct);
            // Draft already keeps learners out; this keeps it out even if someone publishes it by mistake.
            row.CandidateVisible = false;
            var now = DateTimeOffset.UtcNow;
            // Written before the import, so the publish gate covers a load that stops half way.
            link = new AiccDocument { Id = Guid.NewGuid().ToString("N"), Kind = AiccRd.DocPaper, RefId = row.Id, Status = Loading, BodyJson = serialised, CreatedBy = actor.Id, CreatedAt = now, UpdatedAt = now };
            db.AiccDocuments.Add(link);
            await db.SaveChangesAsync(ct);
        }

        var issues = isListening ? await ImportListeningAsync(row.Id, row.Title, parts, audio, actor, ct) : await ImportReadingAsync(row.Id, parts, actor, ct);
        for (var i = 0; i < parts.Count; i++)
        {
            var file = parts[i].QuestionPaper;
            await AttachAsync(row.Id, PaperAssetRole.QuestionPaper, parts[i].Letter, $"Part {parts[i].Letter} question paper (draft)", i, file.Bytes, file.FileName, "pdf", null, actor, ct);
        }

        if (isListening)
        {
            // Publishing a Listening paper also needs its script, its answer key and its recording.
            var papersIn = parts.Select(p => p.Paper).ToList();
            var draft = parts.Any(p => p.Draft);
            await AttachAsync(row.Id, PaperAssetRole.AudioScript, null, "Audio script (draft)", 3, AiccRdPdf.Script(papersIn, draft), "listening-audio-script.pdf", "pdf", null, actor, ct);
            await AttachAsync(row.Id, PaperAssetRole.AnswerKey, null, "Answer key (draft)", 4, AiccRdPdf.AnswerKey(papersIn, draft), "listening-answer-key.pdf", "pdf", null, actor, ct);
            if (audio is not null)
                await AttachAsync(row.Id, PaperAssetRole.Audio, null, "Programme (draft, not yet reviewed by ear)", 5, audio.Mp3, "listening-programme.mp3", "mp3", audio.Seconds, actor, ct);
            // The script check reads the PDF's text, so it is read now rather than when the background worker gets to it.
            await extraction.ExtractForPaperAsync(row.Id, ct);
            // Checked again now that the files and timings are on the paper.
            issues = (await new ListeningStructureService(db).ValidatePaperAsync(row.Id, ct)).Issues.Select(i => $"{i.Severity}: {i.Code}").ToList();
            // A run held by its own checks is still attached, so someone can listen to it; the person loading is told.
            if (audio is not null && audio.Verdict != AiccRdReport.Pass) issues = [.. issues, "warning: aicc_audio_run_" + audio.Verdict.ToLowerInvariant()];
        }
        else
            // The import checked before the question papers were attached, so it asked for PDFs the paper now has.
            issues = (await reading.ValidatePaperAsync(row.Id, ct)).Issues.Select(i => $"{i.Severity}: {i.Code}").ToList();

        await tx.RunAsync(async () =>
        {
            link!.Status = Loaded;
            link.UpdatedAt = DateTimeOffset.UtcNow;
            var revision = await AiccRdPaperGate.RevisionAsync(db, row.Id, new AiccRdPaperLink(skill, ids), ct, importing: true);
            db.AiccDocuments.Add(new AiccDocument
            {
                Id = Guid.NewGuid().ToString("N"), Kind = AiccRdPaperGate.Imported, RefId = row.Id,
                BodyJson = JsonSerializer.Serialize(revision), CreatedBy = actor.Id, CreatedAt = link.UpdatedAt, UpdatedAt = link.UpdatedAt,
            });
            await audit.AppendAsync(actor, (isListening ? "listening" : "reading") + ".draft_paper_loaded", "content_paper", row.Id, null, new { versions = ids }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return new AiccRdDraftPaperView(row.Id, row.Title, true, issues, await CheckSourcesAsync(db, skill, row.Id, ids, ct, forPass: false));
    }

    private async Task<IReadOnlyList<string>> ImportReadingAsync(string paperId, List<Part> parts, AiccActor actor, CancellationToken ct)
    {
        var manifest = new ReadingStructureManifest(parts.Select(part =>
        {
            var texts = Objects(part.Paper["texts"]);
            var items = Objects(part.Paper["items"]).OrderBy(i => Int(i, "number")).ToList();
            // The platform numbers every part from 1 (Part C is 1-16 there, 7-22 on the factory paper).
            var first = Int(items[0], "number") ?? 1;
            return new ReadingPartManifest(Enum.Parse<ReadingPartCode>(part.Letter), null, Instructions,
                texts.Select((t, i) => new ReadingTextManifest(i + 1,
                    string.IsNullOrWhiteSpace(Str(t, "title")) ? Str(t, "label") ?? "" : $"{Str(t, "label")}: {Str(t, "title")}",
                    "AI Command Centre draft " + part.VersionId, Paragraphs(Str(t, "body")), Int(t, "word_count") ?? 0, null)).ToList(),
                items.Select(item =>
                {
                    var revised = item["revised"] as JsonObject;
                    var options = (revised?["options"] as JsonObject)?.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Value?.ToString() ?? "").ToList() ?? [];
                    if (!Enum.TryParse<ReadingQuestionType>(Str(item, "type"), out var type))
                        throw ApiException.Conflict("aicc_rd_paper_type", "A question type in this draft is not one the Reading player has.");
                    var accepted = revised?["accepted"] as JsonArray;
                    var own = AiccRdText.TextOf(texts, item);
                    var textIndex = own is null ? -1 : texts.IndexOf(own);
                    return new ReadingQuestionManifest((Int(item, "number") ?? first) - first + 1, 1, type, Str(revised, "stem") ?? "",
                        JsonSerializer.Serialize(options), JsonSerializer.Serialize(Str(revised, "key") ?? ""), accepted is { Count: > 0 } ? accepted.ToJsonString() : null,
                        false, Explanation(item), null, textIndex < 0 ? null : textIndex + 1, EvidenceSentence: Str(item["evidence"], "quote"));
                }).ToList(), null);
        }).ToList());

        var result = await reading.ImportManifestAsync(paperId, manifest, true, actor.Id, ct);
        return result.Report.Issues.Select(i => $"{i.Severity}: {i.Code}").ToList();
    }

    private async Task<IReadOnlyList<string>> ImportListeningAsync(string paperId, string title, List<Part> parts, Audio? audio, AiccActor actor, CancellationToken ct)
    {
        ListeningPartManifest Extracts(Part part)
        {
            var items = Objects(part.Paper["items"]).OrderBy(i => Int(i, "number")).ToList();
            var texts = Objects(part.Paper["texts"]);
            return new ListeningPartManifest(texts.Select((text, index) =>
            {
                var own = items.Where(i => ReferenceEquals(AiccRdText.TextOf(texts, i), text)).ToList();
                var topic = string.IsNullOrWhiteSpace(Str(text, "title")) ? Str(text, "label") : Str(text, "title");
                return new ListeningExtractManifest(index + 1, null, null, null, null, null, topic, null, null, null, null, null, null, null, null,
                    own.Select(item => Question(item, part.Letter == "A",
                        audio is not null && audio.Answers.TryGetValue(Str(item, "id") ?? "", out var cue) ? cue : null)).ToList(),
                    part.Letter == "A" ? NotesBody(own) : null);
            }).ToList());
        }

        var result = await listening.ImportManifestAsync(paperId,
            new ListeningStructureManifest(title, null, null, Extracts(parts[0]), Extracts(parts[1]), Extracts(parts[2])), true, actor.Id, ct);

        // The manifest carries no extract timings, so they are written one extract at a time (A1, A2, B1..B6, C1, C2).
        if (audio is not null)
            foreach (var part in parts)
            {
                var texts = Objects(part.Paper["texts"]);
                for (var i = 0; i < texts.Count; i++)
                    if (audio.Extracts.TryGetValue(Str(texts[i], "id") ?? "", out var heard))
                        await listening.PatchExtractAsync(paperId, part.Letter + (i + 1), new ListeningExtractPatch(AudioStartMs: heard.Start, AudioEndMs: heard.End), actor.Id, ct);
            }

        return result.Report.Issues.Select(i => $"{i.Severity}: {i.Code}").ToList();
    }

    private async Task<Audio?> AudioAsync(List<string> ids, CancellationToken ct)
    {
        var runs = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccRd.DocAudio && d.Status != AiccRdReport.Fail && d.RefId != null)
            .OrderByDescending(d => d.UpdatedAt).Select(d => new { d.RefId, d.Status, d.BodyJson }).ToListAsync(ct);
        // Approval samples are never a paper's audio.
        var run = runs.FirstOrDefault(r => ParseObject(r.BodyJson) is { } body && body["sample"]?.GetValue<bool>() != true
            && (body["versions"] as JsonArray)?.Select(v => v?.ToString() ?? "").SequenceEqual(ids) == true);
        if (run?.RefId is not { } jobId) return null;

        var manifest = ParseObject(Encoding.UTF8.GetString(await ReadAsync(jobId, "manifest.json", ct)));
        var report = ParseObject(Encoding.UTF8.GetString(await ReadAsync(jobId, "cue-qc-report.json", ct)));
        static int Ms(JsonObject o, string name) => (int)Math.Round((o[name]?.GetValue<double>() ?? 0) * 1000);
        var extracts = Objects(manifest?["segments"]).Where(s => Str(s, "extract") is not null)
            .GroupBy(s => Str(s, "extract")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (g.Min(s => Ms(s, "start")), g.Max(s => Ms(s, "end"))), StringComparer.OrdinalIgnoreCase);
        var answers = Objects(report?["cues"]).Where(c => Str(c, "id") is not null)
            .GroupBy(c => Str(c, "id")!)
            .ToDictionary(g => g.Key, g => (Ms(g.First(), "start"), Ms(g.First(), "end")));
        var seconds = (int)Math.Round(manifest?["duration_seconds"]?.GetValue<double>() ?? 0);
        return new Audio(run.Status ?? AiccRdReport.Hold, await ReadAsync(jobId, "programme.mp3", ct), seconds, extracts, answers);
    }

    private async Task<byte[]> ReadAsync(string jobId, string file, CancellationToken ct)
    {
        await using var stream = await storage.OpenReadAsync(AiccRdAudioStep.Key(jobId, file), ct);
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct);
        return copy.ToArray();
    }

    internal static ListeningQuestionManifest Question(JsonObject item, bool gap, (int Start, int End)? cue)
    {
        var revised = item["revised"] as JsonObject;
        var options = revised?["options"] as JsonObject;
        var why = item["distractors"] as JsonObject;
        // A wrong option is described by an object or by one sentence; the correct option has no entry.
        string? Why(string letter) => why?[letter] switch
        {
            JsonObject o => string.Join(" ", o.Where(p => p.Key != "category").Select(p => p.Value?.ToString()).Where(v => !string.IsNullOrWhiteSpace(v))),
            JsonValue v => v.ToString(),
            _ => null,
        };
        string? Category(string letter) => Str(why?[letter], "category") is { } c && ListeningStructureService.AllowedDistractorCategories.Contains(c)
            ? c.ToLowerInvariant() : null;
        var accepted = (revised?["accepted"] as JsonArray)?.Select(v => v?.ToString() ?? "").Where(v => v.Length > 0).ToList();
        return new ListeningQuestionManifest(Int(item, "number") ?? 0, gap ? "gap_fill" : "multiple_choice_3",
            gap ? Str(revised, "stem") : null, gap ? null : Str(revised, "stem"),
            gap ? null : new ListeningOptionsManifest(Str(options, "A"), Str(options, "B"), Str(options, "C")),
            Str(revised, "key"), accepted, Str(item, "rationale"), null, null, null, cue?.Start, cue?.End, Str(item["evidence"], "quote"),
            gap ? null : [Why("A"), Why("B"), Why("C")], gap ? null : [Category("A"), Category("B"), Category("C")]);
    }

    /// <summary>The Part A note page the player prints: the draft's headings, one line per gap.</summary>
    private static string NotesBody(List<JsonObject> items)
    {
        var lines = new List<string>();
        var heading = "";
        foreach (var item in items)
        {
            var next = Str(item["revised"], "heading") ?? "";
            if (next.Length > 0 && next != heading) lines.Add("## " + next);
            heading = next.Length > 0 ? next : heading;
            var stem = Str(item["revised"], "stem") ?? "";
            while (stem.Contains("_____", StringComparison.Ordinal)) stem = stem.Replace("_____", "____", StringComparison.Ordinal);
            lines.Add("- " + (stem.Contains("____", StringComparison.Ordinal) ? stem : stem + " ____"));
        }

        return string.Join("\n", lines);
    }

    private static string Explanation(JsonObject item)
        => string.Join("\n\n", new[] { Str(item, "rationale"), Str(item["evidence"], "quote") is { Length: > 0 } quote ? $"Evidence: \"{quote}\"" : null }
            .Concat(DistractorReasons(item)).Where(v => !string.IsNullOrWhiteSpace(v)));

    private static string Paragraphs(string? body)
        => string.Concat((body ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => "<p>" + WebUtility.HtmlEncode(line) + "</p>"));

    /// <summary>Stores one draft file (once per content hash) and attaches it to the paper.</summary>
    private async Task AttachAsync(string paperId, PaperAssetRole role, string? part, string label, int order, byte[] bytes, string fileName, string format, int? seconds,
        AiccActor actor, CancellationToken ct)
    {
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var media = await db.MediaAssets.FirstOrDefaultAsync(m => m.Sha256 == sha && m.Format == format, ct);
        if (media is null)
        {
            var key = ContentAddressed.PublishedKey(storageOptions.Value.ContentUpload.PublishedSubpath, sha, format);
            if (!await storage.ExistsAsync(key, ct))
            {
                using var stream = new MemoryStream(bytes, writable: false);
                await storage.WriteAsync(key, stream, ct);
            }

            var sound = format == "mp3";
            media = new MediaAsset
            {
                Id = $"med_{Guid.NewGuid():N}", OriginalFilename = fileName, MimeType = sound ? "audio/mpeg" : "application/pdf", Format = format, SizeBytes = bytes.LongLength,
                StoragePath = key, Status = MediaAssetStatus.Ready, Sha256 = sha, MediaKind = sound ? "audio" : "document", DurationSeconds = seconds, UploadedBy = actor.Id,
                UploadedAt = DateTimeOffset.UtcNow, ProcessedAt = DateTimeOffset.UtcNow,
            };
            db.MediaAssets.Add(media);
            await db.SaveChangesAsync(ct);
        }

        if (await db.ContentPaperAssets.AnyAsync(a => a.PaperId == paperId && a.MediaAssetId == media.Id, ct)) return;
        await papers.AttachAssetAsync(paperId, new ContentPaperAssetAttach(role, media.Id, part, label, order, true), actor.Id, ct);
    }
}
