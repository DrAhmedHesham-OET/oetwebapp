using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Listening script maintenance (owner brief, 21 Oct 2026).
//
//   • Known corrections  — a supplied script that carries a proven defect (a stray extract from another paper, a legacy
//                          heading naming the wrong test) is corrected by an exact, audited, once-only text edit. Each
//                          edit must match exactly once; anything else is recorded and left alone.
//   • Integrity snapshot — the integrity report and the grading self-check, written once per snapshot revision and again
//                          after a script changes, so the state of all papers is retained as evidence without an admin
//                          having to click. It runs no generation model and never on a timer.
//   • Script PDFs        — see ListeningScriptPdfService.
//
// Nothing here invents script text: a correction only removes or renames text already in the supplied script.
// ═════════════════════════════════════════════════════════════════════════════

/// <summary>One proven defect in a supplied script, with the exact edit that removes it.</summary>
/// <param name="ReplaceAll">False: the pattern must match exactly once. True: every match is replaced (a misspelt name), and at least one is required.</param>
internal sealed record ListeningScriptCorrection(
    string Id,
    string TitlePattern,
    string FindPattern,
    string Replacement,
    string Reason,
    bool ReplaceAll = false);

public sealed record ListeningScriptCorrectionItem(
    string PaperId,
    string Title,
    string CorrectionId,
    string Outcome,
    int CharactersBefore,
    int CharactersAfter);

public interface IListeningScriptMaintenanceService
{
    Task<IReadOnlyList<ListeningScriptCorrectionItem>> ApplyCorrectionsAsync(CancellationToken ct);

    /// <returns>True when a snapshot was written.</returns>
    Task<bool> WriteIntegritySnapshotAsync(bool force, CancellationToken ct);
}

public sealed class ListeningScriptMaintenanceService(
    LearnerDbContext db,
    IContentTextExtractionService extraction,
    IListeningIntegrityService integrity,
    ILogger<ListeningScriptMaintenanceService> logger) : IListeningScriptMaintenanceService
{
    internal const string ActorId = "system:listening-script-maintenance";
    internal const string CorrectionAction = "listening.script.corrected";
    internal const string SnapshotAction = "listening.integrity.snapshot";

    /// <summary>Bump to write a new snapshot after the next deploy.</summary>
    internal const int SnapshotRevision = 3;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Atlas Sample Test 8 (Jahshan "Practice Test 3") carries two defects in the supplied PDF text, both verified
    /// against its own answer key and its audio:
    ///   1. Extract 1 opens with the introduction of a different paper's consultation (Sarah Croft, endocrinologist)
    ///      followed by the real one (Robert Miller, pulmonologist). The answer key (dry, very gradual, swollen, soft,
    ///      farm labourer, night security guard, beta blockers, crackling, bad eczema, echocardiogram, arterial blood
    ///      gas, corticosteroids) belongs to the Robert Miller consultation only.
    ///   2. The test heading reads "PRACTICE TEST 2" (the previous paper) and a stray page title "Practice Test 3" sits
    ///      above it.
    /// </summary>
    internal static readonly ListeningScriptCorrection[] Corrections =
    [
        new(
            "atlas8-stray-intro",
            @"^Atlas\b.*\bSample Test 8\s*$",
            // Bounded, so a copy whose Sarah Croft block has no marker of its own fails closed instead of deleting on to
            // the next marker (on the real text the block is about 230 characters).
            @"(?s)You hear a consultant endocrinologist talking to a patient called Sarah Croft\.(?:(?!---\*\*\*---).){0,900}---\*\*\*---\s*",
            string.Empty,
            "Removes the introduction of another paper's Extract 1 (Sarah Croft); the answer key and audio are Robert Miller's."),
        new(
            "atlas8-legacy-heading",
            @"^Atlas\b.*\bSample Test 8\s*$",
            @"OCCUPATIONAL ENGLISH TEST\. PRACTICE TEST 2\. LISTENING TEST\.",
            "OCCUPATIONAL ENGLISH TEST. SAMPLE TEST 8. LISTENING TEST.",
            "Corrects the legacy heading that named Practice Test 2."),
        new(
            "atlas8-page-title",
            @"^Atlas\b.*\bSample Test 8\s*$",
            @"(?m)^#[ \t]*Practice Test 3[ \t]*\r?\n",
            string.Empty,
            "Removes the stray page title scanned from the printed book."),
        new(
            "atlas15-patient-name-gleeson",
            @"^Atlas\b.*\bSample Test 15\s*$",
            @"\bSarah\s+Gleason\b",
            "Sarah Gleeson",
            "Part A Extract 1: the patient is Sarah Gleeson in the original question material (owner, 23 Oct 2026); the transcription heard \"Gleason\" (two occurrences).",
            ReplaceAll: true),
    ];

    public async Task<IReadOnlyList<ListeningScriptCorrectionItem>> ApplyCorrectionsAsync(CancellationToken ct)
    {
        var papers = await db.ContentPapers.AsNoTracking()
            .Where(p => p.SubtestCode == "listening" && p.Status != ContentStatus.Archived)
            .Select(p => new { p.Id, p.Title })
            .ToListAsync(ct);
        var scriptAssets = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => a.Role == PaperAssetRole.AudioScript && a.IsPrimary)
            .OrderBy(a => a.DisplayOrder)
            .Select(a => new { a.PaperId, a.Id })
            .ToListAsync(ct);

        var items = new List<ListeningScriptCorrectionItem>();
        foreach (var correction in Corrections)
        {
            var title = new Regex(correction.TitlePattern, RegexOptions.CultureInvariant, MatchTimeout);
            foreach (var paper in papers.Where(p => title.IsMatch(p.Title)))
            {
                ct.ThrowIfCancellationRequested();
                var resourceId = $"{paper.Id}:{correction.Id}";
                if (await db.AuditEvents.AsNoTracking().AnyAsync(
                        e => e.ActorId == ActorId && e.Action == CorrectionAction && e.ResourceId == resourceId, ct))
                {
                    continue;
                }

                var asset = scriptAssets.FirstOrDefault(a => a.PaperId == paper.Id);
                if (asset is null) continue;

                var json = await db.ContentPapers.AsNoTracking()
                    .Where(p => p.Id == paper.Id)
                    .Select(p => p.ExtractedTextJson)
                    .FirstOrDefaultAsync(ct);
                var text = ListeningScriptRepairService.ReadAssetText(json, asset.Id);
                if (string.IsNullOrEmpty(text)) continue;

                var find = new Regex(correction.FindPattern, RegexOptions.CultureInvariant, MatchTimeout);
                var count = find.Matches(text).Count;
                var after = text;
                string outcome;
                if (count == 1 || (correction.ReplaceAll && count > 1))
                {
                    after = correction.ReplaceAll
                        ? find.Replace(text, correction.Replacement)
                        : find.Replace(text, correction.Replacement, 1);
                    try
                    {
                        // 0 means nothing was written (the paper is gone): leave the correction open, not closed as applied.
                        if (await extraction.ReplaceAssetTextAsync(paper.Id, asset.Id, after, ct) <= 0) continue;
                        outcome = "applied";
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Script correction {Correction} failed for paper {PaperId}.", correction.Id, paper.Id);
                        db.ChangeTracker.Clear();
                        continue;
                    }
                }
                else
                {
                    outcome = count == 0 ? "not_found" : "ambiguous";
                }

                if (outcome != "applied")
                {
                    // Closed for good below, so say so: a one-character drift in the real text would otherwise go unseen.
                    logger.LogWarning(
                        "Script correction {Correction} for paper {PaperId} was not applied: {Outcome}.", correction.Id, paper.Id, outcome);
                }

                var item = new ListeningScriptCorrectionItem(paper.Id, paper.Title, correction.Id, outcome, text.Length, after.Length);
                items.Add(item);
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    OccurredAt = DateTimeOffset.UtcNow,
                    ActorId = ActorId,
                    ActorName = nameof(ListeningScriptMaintenanceService),
                    Action = CorrectionAction,
                    ResourceType = "ContentPaper",
                    ResourceId = resourceId,
                    Details = JsonSerializer.Serialize(new
                    {
                        item,
                        Matches = count,
                        correction.Reason,
                        BeforeSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))),
                        AfterSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(after))),
                    }),
                });
                await db.SaveChangesAsync(ct);
            }
        }

        return items;
    }

    public async Task<bool> WriteIntegritySnapshotAsync(bool force, CancellationToken ct)
    {
        if (!force && !await SnapshotIsDueAsync(ct)) return false;

        // Stamped before the report is built: a script that changes while it is being built is then newer than the
        // snapshot and makes the next one due.
        var startedAt = DateTimeOffset.UtcNow;
        var report = await integrity.BuildReportAsync(ct);
        var selfCheck = await integrity.RunGradingSelfCheckAsync(ct);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = startedAt,
            ActorId = ActorId,
            ActorName = nameof(ListeningScriptMaintenanceService),
            Action = SnapshotAction,
            ResourceType = "ListeningIntegrity",
            ResourceId = "all",
            Details = JsonSerializer.Serialize(new { SnapshotRevision, Report = report, SelfCheck = selfCheck }),
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Due when no snapshot exists for this revision, or when a script was corrected or transcribed, or a question's accepted
    /// answers were completed from its printed key, after the newest one. Never on a timer.
    /// </summary>
    private async Task<bool> SnapshotIsDueAsync(CancellationToken ct)
    {
        var latest = await db.AuditEvents.AsNoTracking()
            .Where(e => e.ActorId == ActorId && e.Action == SnapshotAction)
            .OrderByDescending(e => e.OccurredAt)
            .Select(e => new { e.OccurredAt, e.Details })
            .FirstOrDefaultAsync(ct);
        if (latest is null || ReadRevision(latest.Details) < SnapshotRevision) return true;

        var changed = await db.AuditEvents.AsNoTracking().AnyAsync(
            e => e.OccurredAt > latest.OccurredAt
                && ((e.ActorId == ActorId && e.Action == CorrectionAction)
                    || e.Action == ListeningPrintedKeyAlternatives.Action
                    || (e.ActorId == ListeningScriptTranscriptionService.ActorId
                        && e.Action == ListeningScriptTranscriptionService.RunAction
                        && e.Details != null
                        && e.Details.Contains("\"Stored\":true"))),
            ct);
        return changed;
    }

    private static int ReadRevision(string? details)
    {
        if (string.IsNullOrWhiteSpace(details)) return 0;
        try
        {
            using var document = JsonDocument.Parse(details);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("SnapshotRevision", out var value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var revision)
                    ? revision
                    : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }
}

/// <summary>
/// Runs the maintenance steps in order: known corrections, then the per-part script PDFs of every verified Atlas script,
/// then the integrity snapshot when one is due. Registered through
/// <see cref="Ai.AiCostBearingHostedServiceRegistration"/> so it runs in the ai-worker only (one writer for script text).
/// A cycle in which nothing changed costs a handful of small queries.
/// </summary>
public sealed class ListeningScriptMaintenanceWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ListeningScriptMaintenanceWorker> logger) : BackgroundService
{
    private static TimeSpan Interval => TimeSpan.FromMinutes(Tunables.ListeningMaintenanceCycleMinutes.Value);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(150, 240)), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Listening script maintenance tick failed."); }

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        IReadOnlyList<ListeningScriptCorrectionItem> corrections = Array.Empty<ListeningScriptCorrectionItem>();
        IReadOnlyList<ListeningScriptPdfFile> files = Array.Empty<ListeningScriptPdfFile>();
        var materials = 0;
        var snapshot = false;

        // Each step has its own scope and its own failure handling: a step that throws must not stop the ones after it.
        try
        {
            using var scope = scopeFactory.CreateScope();
            var maintenance = scope.ServiceProvider.GetRequiredService<IListeningScriptMaintenanceService>();
            corrections = await maintenance.ApplyCorrectionsAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Listening script corrections failed.");
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var pdfs = scope.ServiceProvider.GetRequiredService<IListeningScriptPdfService>();
            files = await pdfs.RenderPendingAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Listening script PDFs failed.");
        }

        // The Jahshan script downloads under Materials follow the verified scripts (after a correction above has changed one).
        if (Tunables.ListeningScriptMaterialsSyncEnabled.Value)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var sync = scope.ServiceProvider.GetRequiredService<IListeningScriptMaterialsService>();
                var report = await sync.SyncAsync(apply: true, ct);
                materials = report.Items.Count(item => item.Action is "added" or "updated" or "replaced_legacy");
                foreach (var problem in report.Problems) logger.LogWarning("Listening script materials: {Problem}", problem);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Listening script materials sync failed.");
            }
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var maintenance = scope.ServiceProvider.GetRequiredService<IListeningScriptMaintenanceService>();
            snapshot = await maintenance.WriteIntegritySnapshotAsync(
                force: corrections.Any(item => item.Outcome == "applied"), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Listening integrity snapshot failed.");
        }

        if (corrections.Count > 0 || files.Count > 0 || materials > 0 || snapshot)
        {
            logger.LogInformation(
                "{Event} corrections={Corrections} pdfs={Pdfs} materials={Materials} snapshot={Snapshot}",
                "listening.script.maintenance_tick",
                corrections.Count,
                files.Count,
                materials,
                snapshot);
        }
    }
}
