using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant.Indexing;

namespace OetLearner.Api.Services.Companion;

public interface ICompanionPaperIndexer
{
    Task<CompanionIndexResult> IndexAsync(bool embed, CancellationToken ct);
}

/// <summary>
/// F-018/F-131 (completion plan P05): ingests eligible published practice-paper
/// assets into the companion corpus, with provenance and approval.
///
/// <para>
/// <b>Eligibility is strict.</b> Only assets of papers that are Published,
/// CandidateVisible and actually published (a revision exists) are candidates, and
/// only candidate-facing roles are ingested: question papers, case notes, role
/// cards, assessment criteria and warm-up material. Answer keys are NEVER indexed —
/// they are exactly what an active attempt must not be able to surface — and
/// audio/audio-script assets are skipped (no ASR; counted so the NOT INGESTED list
/// stays accurate, mirroring the materials indexer).
/// </para>
///
/// <para>
/// <b>Text comes from the extraction cache, never from a fresh PDF read.</b>
/// <see cref="ContentPaper.ExtractedTextJson"/> holds the per-asset text the
/// extraction worker already produced (string entries keyed by asset id, reserved
/// authoring keys skipped). An asset with no cached text is deferred to a later
/// run, the same way the materials indexer walks its backlog.
/// </para>
///
/// <para>
/// <b>Proposals, not publications.</b> Unlike the already-governed materials
/// library, a newly ingested paper asset lands as PendingApproval and is listed on
/// the governance pending queue; the existing
/// <c>/sources/{sourceKey}/approve</c> flow (with its recorded reason, F-028) is
/// the one and only route to Approved. Nothing is learner-retrievable before an
/// admin approves it — the corpus proposals pipeline and the knowledge governance
/// pipeline are the same pipeline.
/// </para>
///
/// <para>
/// <b>Entitlement is not invented.</b> Papers carry no folder audience rows, so
/// there is no plan scope to inherit; the corpus scope stays null (shared with all
/// entitled learners) with profession scoping from the paper, and per-paper access
/// at start time remains the credits/entitlement system's job — this index makes
/// content ASKABLE, not STARTABLE.
/// </para>
/// </summary>
public sealed class CompanionPaperIndexer(
    LearnerDbContext db,
    IEmbeddingService embeddings,
    ILogger<CompanionPaperIndexer> logger) : ICompanionPaperIndexer
{
    /// <summary>Cap per run; unchanged assets cost nothing on the next pass.</summary>
    private static int MaxAssetsPerRun => OetLearner.Api.Services.TunableConfig.Tunables.SamiPaperIndexMaxPerRun.Value;

    private static TimeSpan FailureBackoff => TimeSpan.FromMinutes(OetLearner.Api.Services.TunableConfig.Tunables.SamiIndexFailureBackoffMinutes.Value);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> RecentFailures =
        new(StringComparer.Ordinal);

    /// <summary>Roles that may enter the corpus. Everything else is skipped by design.
    /// Public so the ops inventory endpoint reconciles against the SAME set the
    /// indexer applies — two copies of this rule would silently disagree.</summary>
    public static readonly IReadOnlySet<PaperAssetRole> IngestableRoleSet = new HashSet<PaperAssetRole>
    {
        PaperAssetRole.QuestionPaper,
        PaperAssetRole.CaseNotes,
        PaperAssetRole.RoleCard,
        PaperAssetRole.AssessmentCriteria,
        PaperAssetRole.WarmUpQuestions,
        PaperAssetRole.Supplementary,
        PaperAssetRole.ModelAnswer,
    };

    private static IReadOnlySet<PaperAssetRole> IngestableRoles => IngestableRoleSet;

    public async Task<CompanionIndexResult> IndexAsync(bool embed, CancellationToken ct)
    {
        var warnings = new List<string>();
        var sourcesWritten = 0;
        var chunksWritten = 0;
        var chunksUnchanged = 0;
        var chunksEmbedded = 0;

        var papers = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Status == ContentStatus.Published
                        && p.CandidateVisible
                        && p.PublishedRevisionId != null)
            .Select(p => new
            {
                p.Id, p.Title, p.SubtestCode, p.ProfessionId,
                p.AppliesToAllProfessions, p.SourceProvenance, p.ExtractedTextJson,
                p.UpdatedAt,
            })
            .ToListAsync(ct);

        var paperById = papers.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var assets = await db.ContentPaperAssets.AsNoTracking()
            .Where(a => paperById.Keys.Contains(a.PaperId))
            .ToListAsync(ct);

        // Role accounting across the whole eligible set, so the skipped material is
        // reported by name rather than disappearing.
        var skipped = assets
            .GroupBy(a => a.Role)
            .Where(g => !IngestableRoles.Contains(g.Key))
            .Select(g => (g.Key, g.Count()))
            .ToList();
        foreach (var (role, count) in skipped)
        {
            warnings.Add(role switch
            {
                PaperAssetRole.AnswerKey => $"{count} answer-key asset(s) were NOT indexed: answer keys that an active attempt may not reveal never enter the corpus.",
                PaperAssetRole.Audio => $"{count} audio asset(s) were not indexed: no ASR in scope (NOT INGESTED list).",
                PaperAssetRole.AudioScript => $"{count} audio-script asset(s) were not indexed: transcripts are on the NOT INGESTED list by owner decision.",
                _ => $"{count} {role} asset(s) were not indexed: role not in the ingestable set.",
            });
        }

        // Parse each paper's extraction cache once: string entries keyed by asset id.
        var textByAsset = new Dictionary<string, (string PaperId, string Text)>(StringComparer.Ordinal);
        foreach (var paper in papers)
        {
            if (string.IsNullOrWhiteSpace(paper.ExtractedTextJson)) continue;
            try
            {
                using var doc = JsonDocument.Parse(paper.ExtractedTextJson);
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.String) continue;
                    var text = property.Value.GetString();
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    textByAsset[property.Name] = (paper.Id, text);
                }
            }
            catch (JsonException)
            {
                warnings.Add($"Paper \"{paper.Title}\" has an unreadable extraction cache; its assets were deferred.");
            }
        }

        var candidates = assets
            .Where(a => IngestableRoles.Contains(a.Role) && textByAsset.ContainsKey(a.Id))
            // Carry the owning paper so the selection's recency key is the paper's
            // UpdatedAt (assets have no timestamp of their own).
            .Select(a => new { Asset = a, Paper = paperById[a.PaperId] })
            .ToList();

        var lastIndexed = await db.CompanionSources.AsNoTracking()
            .Where(s => s.SourceKey.StartsWith("paper:"))
            .Select(s => new { s.SourceKey, s.UpdatedAt })
            .ToListAsync(ct);
        var lastIndexedBySource = lastIndexed
            .GroupBy(x => x.SourceKey, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Max(x => x.UpdatedAt), StringComparer.Ordinal);

        var selected = CompanionIndexSelection.Take(
                candidates,
                c => c.Paper.UpdatedAt,
                c => lastIndexedBySource.TryGetValue($"paper:{c.Asset.Id}", out var at) ? at : (DateTimeOffset?)null,
                MaxAssetsPerRun,
                c => RecentFailures.TryGetValue(c.Asset.Id, out var failedAt) && DateTimeOffset.UtcNow - failedAt < FailureBackoff);

        foreach (var candidate in selected)
        {
            ct.ThrowIfCancellationRequested();

            var asset = candidate.Asset;
            var paper = candidate.Paper;
            var (paperId, text) = textByAsset[asset.Id];
            var sourceKey = $"paper:{asset.Id}";

            var pages = new[] { text };
            var chunks = CompanionChunker.Build(pages);
            if (chunks.Count == 0)
            {
                RecentFailures[asset.Id] = DateTimeOffset.UtcNow;
                continue;
            }
            var version = CompanionChunker.ChecksumVersion(pages);

            // Asset title falls back to the paper title plus the role, so a pending
            // approval names what it is even before anyone opens it.
            var title = string.IsNullOrWhiteSpace(asset.Title)
                ? $"{paper.Title} — {asset.Role}"
                : asset.Title!;

            var result = await CompanionIndexWriter.WriteAsync(
                db, embeddings, logger, sourceKey, version,
                source =>
                {
                    source.SourceType = "paper_asset";
                    source.Title = title.Length > 512 ? title[..512] : title;
                    source.AuthorityClass = CompanionAuthorityClass.CourseMaterial;
                    // Proposals, not publications: the governance approve flow (with a
                    // recorded reason) is the only route to Approved (F-131).
                    source.State = CompanionSourceState.PendingApproval;
                    source.ExamTypeCode = "OET";
                    source.SubtestCode = string.IsNullOrWhiteSpace(paper.SubtestCode)
                        ? null
                        : paper.SubtestCode.ToLowerInvariant();
                    source.ProfessionId = paper.AppliesToAllProfessions ? null : paper.ProfessionId;
                    source.IsProprietary = true;
                    // Papers carry no plan-audience rows: access to START them is the
                    // credits/entitlement system's job; the corpus scope stays shared
                    // and profession-scoped rather than inventing a plan scope.
                    source.RequiredEntitlementScope = null;
                    source.PackageScope = null;
                    source.Checksum = version;
                    source.SourceUrl = null;
                    source.StorageLocator = null;
                    source.ApprovedByUserId = null;
                    source.ApprovedAt = null;
                },
                chunks, embed, warnings, ct);

            sourcesWritten += result.SourcesWritten;
            chunksWritten += result.ChunksWritten;
            chunksUnchanged += result.ChunksUnchanged;
            chunksEmbedded += result.ChunksEmbedded;

            if (result.SourcesWritten == 0 && result.ChunksWritten == 0 && result.ChunksUnchanged == 0)
            {
                RecentFailures[asset.Id] = DateTimeOffset.UtcNow;
            }
            else
            {
                RecentFailures.TryRemove(asset.Id, out _);
            }
        }

        return new CompanionIndexResult(sourcesWritten, chunksWritten, chunksUnchanged, chunksEmbedded, warnings);
    }
}
