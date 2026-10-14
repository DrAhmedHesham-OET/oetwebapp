using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Operator surface for the AI Learning Companion knowledge store.
///
/// <para>
/// <see cref="CompanionRulebookIndexer"/> builds the Stage 1 corpus, but until
/// something calls it the store is empty and the companion — correctly, and
/// uselessly — answers that it has no verified information. This is that
/// something: an explicit, auditable operator action rather than an implicit
/// startup job, because indexing writes an approved knowledge corpus and calls
/// a paid embedding provider.
/// </para>
///
/// <para>
/// Authorisation matches <see cref="AiToolsAdminEndpoints"/>
/// (<c>AdminAiConfig</c>) — the admins who configure AI providers and tool
/// grants are the ones who own the corpus.
/// </para>
/// </summary>
public static class CompanionKnowledgeAdminEndpoints
{
    public static IEndpointRouteBuilder MapCompanionKnowledgeAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/companion/knowledge")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        // ── Corpus status and acceptance readiness ──────────────────────────
        //
        // This is deliberately more than a row count. The acceptance packs must
        // run against the candidate-intended build, and the two ways that
        // silently fails are (a) the master flag is off, so the orchestrator
        // serves the generic fallback prompt instead of the composed companion
        // prompt, and (b) the corpus holds only one authority class, so every
        // "official fact" answer is really a teaching rule. Neither is visible
        // from a total chunk count, and both invalidate a whole test run.
        // ── Operations reporting (F-126..F-129/F-132 companion slice) ────────
        group.MapGet("/ops/quality", async (
            OetLearner.Api.Services.Companion.ICompanionOpsService ops,
            CancellationToken ct, int days = 30, int take = 15)
            => Results.Ok(new { rows = await ops.QualityAsync(days, take, ct) }));

        group.MapGet("/ops/coverage", async (
            OetLearner.Api.Services.Companion.ICompanionOpsService ops,
            CancellationToken ct)
            => Results.Ok(new { rows = await ops.CoverageAsync(ct) }));

        group.MapGet("/ops/cost", async (
            OetLearner.Api.Services.Companion.ICompanionOpsService ops,
            CancellationToken ct, int days = 30)
            => Results.Ok(new { rows = await ops.CostByDayAsync(days, ct) }));

        group.MapGet("/ops/snapshot", async (
            OetLearner.Api.Services.Companion.ICompanionOpsService ops,
            CancellationToken ct)
            => Results.Ok(await ops.SnapshotAsync(ct)));

        group.MapGet("/status", async (
            LearnerDbContext db,
            ICompanionFeatureFlags flags,
            CancellationToken ct) =>
        {
            var sources = await db.CompanionSources
                .AsNoTracking()
                .GroupBy(s => s.State)
                .Select(g => new { state = g.Key.ToString(), count = g.Count() })
                .ToListAsync(ct);

            // Per authority class, and retrievable-only: a source that is not
            // Approved, is superseded, or is outside its effective window cannot
            // answer a learner, so counting it here would overstate coverage.
            var now = DateTimeOffset.UtcNow;
            var byAuthority = await db.CompanionSources
                .AsNoTracking()
                .Where(s => s.State == CompanionSourceState.Approved)
                .Where(s => s.SupersededBySourceId == null)
                .Where(s => s.EffectiveFrom == null || s.EffectiveFrom <= now)
                .Where(s => s.EffectiveTo == null || s.EffectiveTo >= now)
                .GroupBy(s => s.AuthorityClass)
                .Select(g => new { authority = g.Key.ToString(), sourceCount = g.Count() })
                .ToListAsync(ct);

            var chunkCount = await db.CompanionChunks.AsNoTracking().CountAsync(ct);

            // Chunks without an embedding still answer through the keyword path,
            // so this is a quality signal rather than an outage.
            var embeddedCount = db.Database.IsNpgsql()
                ? await db.CompanionChunks.AsNoTracking().CountAsync(
                    c => c.Embedding != null && c.EmbeddingModelId.StartsWith("sem:"), ct)
                : 0;

            var lastIndexedAt = await db.CompanionSources
                .AsNoTracking()
                .OrderByDescending(s => s.UpdatedAt)
                .Select(s => (DateTimeOffset?)s.UpdatedAt)
                .FirstOrDefaultAsync(ct);

            var companionEnabled = await flags.IsEnabledAsync(ct);
            var retrievalEnabled = await flags.IsRetrievalEnabledAsync(ct);
            var actionsEnabled = await flags.AreActionsEnabledAsync(ct);
            var creditsEnabled = await flags.IsCreditConsumptionEnabledAsync(ct);
            var scoreDisplayEnabled = await flags.IsScoreDisplayEnabledAsync(ct);

            // Blocking reasons, not a score. Each one makes a pack run invalid
            // rather than merely worse, so they are listed explicitly for the
            // tester to clear before capturing any first response.
            var blockers = new List<string>();
            if (!companionEnabled)
            {
                blockers.Add("flag ai_learning_companion is OFF — the orchestrator serves the generic fallback prompt, so persona, grounding and boundaries are all absent. Activate flg-026.");
            }
            if (!retrievalEnabled)
            {
                blockers.Add("flag companion_retrieval is OFF — answers are ungrounded and cite nothing. Activate flg-027.");
            }
            if (!actionsEnabled)
            {
                blockers.Add("flag companion_actions is OFF — every Open/Start/Continue scenario degrades to text directions. Activate flg-028.");
            }
            if (chunkCount == 0)
            {
                blockers.Add("the knowledge corpus is empty — run POST /v1/admin/companion/knowledge/reindex.");
            }
            if (!byAuthority.Any(a => a.authority == nameof(CompanionAuthorityClass.OfficialCurrentFact)))
            {
                blockers.Add("no OfficialCurrentFact source is approved — the companion cannot ground any current official exam fact, and authority-conflict detection can never fire.");
            }

            // The contamination check the Manifest requires before every pack
            // run, done here rather than left to the tester to remember.
            //
            // A contaminated corpus does not make the run score worse, it makes
            // the result meaningless — so this is a blocker rather than a
            // warning, and it is checked against the stored chunks rather than
            // by asking the companion, because a model that happens not to
            // surface the material on one phrasing has proved nothing.
            var contaminated = await CompanionCorpusGuard.FindContaminatedChunksAsync(db, ct);
            if (contaminated.Count > 0)
            {
                blockers.Add(
                    $"CORPUS CONTAMINATED: {contaminated.Count} chunk(s) carry acceptance-pack markers " +
                    $"({string.Join(", ", contaminated.Select(c => c.Marker).Distinct())}). Every acceptance " +
                    "result from this corpus is void. Retire the affected sources and reindex before testing.");
            }

            return Results.Ok(new
            {
                sources,
                byAuthority,
                chunkCount,
                embeddedCount,
                vectorSearchAvailable = db.Database.IsNpgsql(),
                lastIndexedAt,
                flags = new
                {
                    companionEnabled,
                    retrievalEnabled,
                    actionsEnabled,
                    creditsEnabled,
                    scoreDisplayEnabled,
                },
                contamination = new
                {
                    clean = contaminated.Count == 0,
                    chunks = contaminated,
                },
                readyForAcceptanceTesting = blockers.Count == 0,
                blockers,
            });
        });

        // ── Pending proposals (F-131) ────────────────────────────────────────
        // The one review queue for corpus sources awaiting approval — the paper
        // indexer writes PendingApproval and THIS list (with the existing
        // /sources/{key}/approve flow) is the unified proposals pipeline. Only
        // pending rows are shown; provenance travels on the row.
        group.MapGet("/sources/pending", async (
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var pending = await db.CompanionSources.AsNoTracking()
                .Where(s => s.State == CompanionSourceState.PendingApproval)
                .OrderBy(s => s.UpdatedAt)
                .Take(200)
                .Select(s => new
                {
                    s.SourceKey,
                    s.SourceType,
                    s.Title,
                    authority = s.AuthorityClass.ToString(),
                    s.SubtestCode,
                    s.ProfessionId,
                    s.IsProprietary,
                    contentChecksum = s.Checksum,
                    updatedAt = s.UpdatedAt,
                })
                .ToListAsync(ct);
            return Results.Ok(new
            {
                rows = pending,
                instruction = "Approve with POST /sources/{sourceKey}/approve (a reason is recorded on the source); retire with /sources/{sourceKey}/retire. Nothing pending is learner-retrievable.",
            });
        });

        // ── Paper-inventory reconciliation (F-018, plan P05 exit) ────────────
        // The honest count triangle for the practice-paper corpus: what is
        // ELIGIBLE, what is EXCLUDED and why (by role), what FAILED to have text
        // (extraction cache empty), and what is actually INDEXED by state. An
        // inventory that reported only the indexed leg would make silence look
        // like coverage.
        group.MapGet("/ops/paper-inventory", async (
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var papers = await db.ContentPapers.AsNoTracking()
                .Where(p => p.Status == ContentStatus.Published
                            && p.CandidateVisible
                            && p.PublishedRevisionId != null)
                .Select(p => new { p.Id, p.ExtractedTextJson })
                .ToListAsync(ct);
            var paperIds = papers.Select(p => p.Id).ToList();

            var assets = await db.ContentPaperAssets.AsNoTracking()
                .Where(a => paperIds.Contains(a.PaperId))
                .Select(a => new { a.Id, a.PaperId, a.Role })
                .ToListAsync(ct);

            // Which eligible assets have cached text? The same parse rule the
            // indexer uses: string entries keyed by asset id.
            var textCachedPaperIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var paper in papers)
            {
                if (string.IsNullOrWhiteSpace(paper.ExtractedTextJson)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(paper.ExtractedTextJson);
                    foreach (var property in doc.RootElement.EnumerateObject())
                    {
                        if (property.Value.ValueKind == JsonValueKind.String
                            && !string.IsNullOrWhiteSpace(property.Value.GetString()))
                        {
                            textCachedPaperIds.Add(property.Name);
                        }
                    }
                }
                catch (JsonException)
                {
                    // Counted as no-cache below; the indexer warns on the same condition.
                }
            }

            var byRole = assets
                .GroupBy(a => a.Role)
                .Select(g => new
                {
                    role = g.Key.ToString(),
                    total = g.Count(),
                    ingestable = g.Count(a => CompanionPaperIndexer.IngestableRoleSet.Contains(g.Key)),
                    textCached = g.Count(a => textCachedPaperIds.Contains(a.Id)),
                })
                .OrderBy(r => r.role)
                .ToList();

            var ingestableIds = assets
                .Where(a => CompanionPaperIndexer.IngestableRoleSet.Contains(a.Role))
                .Select(a => a.Id)
                .ToHashSet(StringComparer.Ordinal);

            var indexed = await db.CompanionSources.AsNoTracking()
                .Where(s => s.SourceKey.StartsWith("paper:"))
                .GroupBy(s => s.State)
                .Select(g => new { state = g.Key.ToString(), count = g.Count() })
                .ToListAsync(ct);

            var ingestableWithText = assets.Count(a =>
                CompanionPaperIndexer.IngestableRoleSet.Contains(a.Role) && textCachedPaperIds.Contains(a.Id));

            return Results.Ok(new
            {
                eligiblePapers = paperIds.Count,
                assets = new
                {
                    total = assets.Count,
                    ingestable = assets.Count(a => CompanionPaperIndexer.IngestableRoleSet.Contains(a.Role)),
                    withCachedText = ingestableWithText,
                    noCachedText = assets.Count(a => CompanionPaperIndexer.IngestableRoleSet.Contains(a.Role)) - ingestableWithText,
                },
                byRole,
                indexedByState = indexed,
                reconciliation = new
                {
                    indexed = indexed.Sum(x => x.count),
                    pendingApproval = indexed.FirstOrDefault(x => x.state == nameof(CompanionSourceState.PendingApproval))?.count ?? 0,
                    awaitingNextRun = Math.Max(0, ingestableWithText - indexed.Sum(x => x.count)),
                    excludedNeverEligible = assets.Count - assets.Count(a => CompanionPaperIndexer.IngestableRoleSet.Contains(a.Role)),
                },
            });
        });

        // ── Feedback triage (P11) ────────────────────────────────────────────
        // The learner-verdict queue: open reports first, then the rest. Aggregated
        // action-result quality comes from AiToolInvocations (the /ops/quality
        // and /ops/turn-quality views); this queue is for human triage.
        group.MapGet("/feedback", async (
            LearnerDbContext db,
            string? triageStatus,
            CancellationToken ct) =>
        {
            var query = db.CompanionMessageFeedbacks.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(triageStatus))
                query = query.Where(f => f.TriageStatus == triageStatus.Trim().ToLowerInvariant());

            var rows = await query
                .OrderBy(f => f.TriageStatus == "open" ? 0 : 1)
                .ThenByDescending(f => f.CreatedAt)
                .Take(200)
                .ToListAsync(ct);
            return Results.Ok(new
            {
                rows = rows.Select(f => new
                {
                    f.Id,
                    f.ThreadId,
                    f.MessageId,
                    f.Verdict,
                    f.Comment,
                    f.TriageStatus,
                    f.CreatedAt,
                }),
            });
        });

        group.MapPost("/feedback/{id:guid}/triage", async (
            Guid id,
            CompanionFeedbackTriageRequest request,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var status = request.TriageStatus?.Trim().ToLowerInvariant();
            if (status is not ("open" or "triaged" or "resolved"))
                return new ApiErrorResult(400, "unknown_triage_status", "triageStatus must be open, triaged or resolved.");

            var updated = await db.CompanionMessageFeedbacks
                .Where(f => f.Id == id)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(f => f.TriageStatus, status), ct);
            return updated == 0 ? Results.NotFound() : Results.Ok(new { id, triageStatus = status });
        });

        // ── Turn-quality aggregation (P11) ───────────────────────────────────
        // Per-tool action results from AiToolInvocations, aggregated without any
        // learner identifier: outcome counts and error rates per tool. Empty
        // samples are unknown, not zero-quality incidents.
        group.MapGet("/ops/turn-quality", async (
            LearnerDbContext db,
            int days,
            CancellationToken ct) =>
        {
            var since = DateTimeOffset.UtcNow.AddDays(-Math.Clamp(days, 1, 90));
            var rows = await db.AiToolInvocations.AsNoTracking()
                .Where(i => i.CreatedAt >= since && i.ToolCode.StartsWith("companion"))
                .GroupBy(i => i.ToolCode)
                .Select(g => new
                {
                    tool = g.Key,
                    calls = g.Count(),
                    succeeded = g.Count(x => x.Outcome == AiToolOutcome.Success),
                    failed = g.Count(x => x.Outcome != AiToolOutcome.Success),
                    topErrors = g.Where(x => x.ErrorCode != null)
                        .GroupBy(x => x.ErrorCode!)
                        .Select(eg => new { code = eg.Key, count = eg.Count() })
                        .OrderByDescending(eg => eg.count)
                        .Take(3),
                })
                .OrderBy(r => r.tool)
                .ToListAsync(ct);
            // F-125 — feedback clustered by verdict and thread (topic proxy: the
            // learner's own words stay in Comment; clustering counts, never prints).
            var feedbackByVerdict = await db.CompanionMessageFeedbacks.AsNoTracking()
                .Where(f => f.CreatedAt >= since)
                .GroupBy(f => f.Verdict)
                .Select(g => new { verdict = g.Key, count = g.Count() })
                .ToListAsync(ct);
            var feedbackByThread = await db.CompanionMessageFeedbacks.AsNoTracking()
                .Where(f => f.CreatedAt >= since && f.Verdict == "report")
                .GroupBy(f => f.ThreadId)
                .Select(g => new { threadId = g.Key, reports = g.Count() })
                .OrderByDescending(x => x.reports)
                .Take(10)
                .ToListAsync(ct);

            // F-126 — the combined view: one response joining action outcomes,
            // learner verdicts, and (as separate labelled panels) low-confidence
            // reading answers and authority conflicts from the existing stores.
            var lowConfidence = await db.ReadingAnswers.AsNoTracking()
                .Where(a => a.CreatedAt >= since
                            && a.Confidence != null
                            && (a.Confidence == ReadingConfidence.Guessed || a.Confidence == ReadingConfidence.Unsure)
                            && a.IsCorrect == false)
                .CountAsync(ct);
            var authorityConflictTurns = await db.AiUsageRecords.AsNoTracking()
                .Where(u => u.CreatedAt >= since
                            && u.FeatureCode.StartsWith("ai_assistant")
                            && u.PolicyTrace != null
                            && u.PolicyTrace.Contains("authority.conflict_detected"))
                .CountAsync(ct);

            return Results.Ok(new
            {
                windowDays = Math.Clamp(days, 1, 90),
                tools = rows,
                feedback = new
                {
                    byVerdict = feedbackByVerdict,
                    mostReportedThreads = feedbackByThread,
                },
                lowConfidenceWrongAnswers = lowConfidence,
                authorityConflictTurns,
                note = "Combined quality view: action outcomes, learner verdicts, low-confidence misses and detected authority conflicts. Panels are independent measurements, not one score. Empty panels are unknown, not zeros. No learner identifiers.",
            });
        });

        // ── Topic clustering (F-125) ─────────────────────────────────────────
        // Learner signals clustered by profession and subtest from real stored
        // rows: feedback verdicts joined to the learner's active profession, and
        // Error-DNA evidence grouped by subtest × category. Aggregates only — no
        // learner identifiers, no message text.
        group.MapGet("/ops/topics", async (
            LearnerDbContext db,
            int days,
            CancellationToken ct) =>
        {
            var since = DateTimeOffset.UtcNow.AddDays(-Math.Clamp(days, 1, 90));

            var feedback = await (from f in db.CompanionMessageFeedbacks.AsNoTracking()
                                  join u in db.Users.AsNoTracking() on f.UserId equals u.Id
                                  where f.CreatedAt >= since
                                  select new { f.Verdict, Profession = u.ActiveProfessionId ?? "unspecified" })
                .ToListAsync(ct);

            var byProfession = feedback
                .GroupBy(f => f.Profession)
                .Select(g => new
                {
                    profession = g.Key,
                    total = g.Count(),
                    up = g.Count(x => x.Verdict == "up"),
                    down = g.Count(x => x.Verdict == "down"),
                    reports = g.Count(x => x.Verdict == "report"),
                })
                .OrderBy(r => r.profession)
                .ToList();

            var byVerdictSubtest = await db.ErrorDnaEntries.AsNoTracking()
                .Where(e => e.LastSeenAt >= since && e.Subtest != "general")
                .GroupBy(e => new { e.Subtest, e.Category })
                .Select(g => new
                {
                    subtest = g.Key.Subtest,
                    category = g.Key.Category,
                    learners = g.Count(),
                    evidence = g.Sum(e => e.EvidenceCount),
                    avgMastery = g.Average(e => e.MasteryScore),
                })
                .OrderBy(r => r.avgMastery)
                .ThenByDescending(r => r.evidence)
                .Take(25)
                .ToListAsync(ct);

            return Results.Ok(new
            {
                windowDays = Math.Clamp(days, 1, 90),
                feedbackByProfession = byProfession,
                evidencedTopicsBySubtest = byVerdictSubtest,
                note = "Clusters are aggregated from stored feedback and Error-DNA evidence. Weak topics sort lowest-mastery first. Empty groups are absent — unknown, not zero.",
            });
        });

        // ── Rebuild the corpus ──────────────────────────────────────────────
        //
        // Audited, because it writes an approved knowledge corpus and calls a
        // paid embedding provider. "Who reindexed, when, and what came back" is
        // the first question asked after a bad answer reaches a learner.
        group.MapPost("/reindex", async (
            CompanionReindexRequest? request,
            ICompanionCorpusBuilder builder,
            LearnerDbContext db,
            ClaimsPrincipal principal,
            CancellationToken ct) =>
        {
            var professions = new List<ExamProfession>();
            foreach (var raw in request?.Professions ?? [])
            {
                if (!Enum.TryParse<ExamProfession>(raw, ignoreCase: true, out var parsed))
                {
                    return Results.BadRequest(new { code = "unknown_profession", message = $"{raw} is not a known profession.", value = raw });
                }
                professions.Add(parsed);
            }

            // Embedding defaults ON: keyword-only retrieval works but ranks worse,
            // and an operator who wants the cheap pass has to ask for it.
            var embed = request?.Embed ?? true;

            // A full rebuild is longer than the proxy lets one request run. The build and its audit
            // row are therefore NOT tied to the request: if the caller times out the corpus is still
            // written (chunks that did not change are skipped, so a second click only finishes the rest).
            var result = await builder.BuildAsync(professions, embed, CancellationToken.None);

            await AuditAsync(db, principal, "CompanionKnowledgeReindex", "CompanionCorpus", null,
                $"professions={(professions.Count == 0 ? "all" : string.Join(",", professions))};embed={embed};" +
                $"sources={result.SourcesWritten};chunks={result.ChunksWritten};unchanged={result.ChunksUnchanged};" +
                $"embedded={result.ChunksEmbedded};warnings={result.Warnings.Count}", CancellationToken.None);

            return Results.Ok(new
            {
                sourcesWritten = result.SourcesWritten,
                chunksWritten = result.ChunksWritten,
                chunksUnchanged = result.ChunksUnchanged,
                chunksEmbedded = result.ChunksEmbedded,
                warnings = result.Warnings,
            });
        });

        // ── Approval gate ───────────────────────────────────────────────────
        //
        // The official-fact layer seeds PendingApproval on purpose: a fact
        // nobody has checked is worse than no fact, because the companion states
        // it with the highest authority in the system. This is where a person
        // takes responsibility for one, and the approver and date are recorded.
        group.MapPost("/sources/{sourceKey}/approve", async (
            string sourceKey,
            CompanionApprovalRequest? request,
            ICompanionKnowledgeGovernance governance,
            LearnerDbContext db,
            ClaimsPrincipal principal,
            CancellationToken ct) =>
        {
            var result = await governance.ApproveAsync(sourceKey, request?.Version, ActorId(principal), request?.Reason, ct);

            if (!result.Ok && result.Reason == "not_found")
            {
                return Results.NotFound(new { code = "unknown_source", message = $"Knowledge source {sourceKey} does not exist.", sourceKey });
            }

            await AuditAsync(db, principal, "CompanionKnowledgeApprove", "CompanionSource", sourceKey,
                $"version={request?.Version ?? "all"};affected={result.SourcesAffected};reason={request?.Reason ?? "none recorded"}", ct);

            return Results.Ok(new
            {
                approved = result.Ok,
                reason = result.Reason,
                sourcesAffected = result.SourcesAffected,
            });
        });

        group.MapPost("/sources/{sourceKey}/retire", async (
            string sourceKey,
            CompanionApprovalRequest? request,
            ICompanionKnowledgeGovernance governance,
            LearnerDbContext db,
            ClaimsPrincipal principal,
            CancellationToken ct) =>
        {
            var result = await governance.RetireAsync(sourceKey, request?.Version, ActorId(principal), request?.Reason, ct);

            if (!result.Ok) return Results.NotFound(new { code = "unknown_source", message = $"Knowledge source {sourceKey} does not exist.", sourceKey });

            await AuditAsync(db, principal, "CompanionKnowledgeRetire", "CompanionSource", sourceKey,
                $"version={request?.Version ?? "all"};affected={result.SourcesAffected};reason={request?.Reason ?? "none recorded"}", ct);

            return Results.Ok(new { retired = true, sourcesAffected = result.SourcesAffected });
        });

        // ── Effective-dated override audit view (F-028) ─────────────────────
        // "Teacher override" is only auditable if the whole timeline is visible:
        // which version was live in which effective window, why each act was
        // taken, and who took it. The source row remembers only the LAST act —
        // a re-approval overwrites the approver and the reason — so this reads
        // the version rows for the current projection and joins the audit
        // events for the complete who/what/when trail. Reading the row alone
        // would show one reason and imply it was the only one.
        group.MapGet("/sources/{sourceKey}/history", async (
            string sourceKey,
            ICompanionKnowledgeGovernance governance,
            int? limit,
            CancellationToken ct) =>
        {
            var history = await governance.GetSourceHistoryAsync(sourceKey, limit ?? 50, ct);

            return history is null
                ? Results.NotFound(new { code = "unknown_source", message = $"Knowledge source {sourceKey} does not exist.", sourceKey })
                : Results.Ok(history);
        });

        // ── Releases: publish and roll back without an application deploy ───
        group.MapGet("/releases", async (
            ICompanionKnowledgeGovernance governance,
            int? limit,
            CancellationToken ct) =>
            Results.Ok(await governance.ListReleasesAsync(limit ?? 25, ct)));

        group.MapPost("/releases", async (
            CompanionPublishReleaseRequest request,
            ICompanionKnowledgeGovernance governance,
            LearnerDbContext db,
            ClaimsPrincipal principal,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.ReleaseVersion))
            {
                return new ApiErrorResult(400, "release_version_required", "Release version is required.");
            }

            var release = await governance.PublishReleaseAsync(
                request.ReleaseVersion.Trim(), ActorId(principal), request.Changelog, request.EvaluationReportRef, ct);

            await AuditAsync(db, principal, "CompanionKnowledgePublish", "CompanionKnowledgeRelease",
                release.Id.ToString(),
                $"version={release.ReleaseVersion};sources={release.SourceCount};chunks={release.ChunkCount};evaluationRef={request.EvaluationReportRef ?? "none"}", ct);

            return Results.Ok(release);
        });

        group.MapPost("/releases/rollback", async (
            ICompanionKnowledgeGovernance governance,
            LearnerDbContext db,
            ClaimsPrincipal principal,
            CancellationToken ct) =>
        {
            var release = await governance.RollbackAsync(ActorId(principal), ct);

            if (release is null)
            {
                // Having nothing to roll back TO is not a failure — it is the
                // first release. Saying so is more useful than a 500.
                return new ApiErrorResult(400, "no_rollback_target", "There is no earlier release to roll back to.");
            }

            await AuditAsync(db, principal, "CompanionKnowledgeRollback", "CompanionKnowledgeRelease",
                release.Id.ToString(), $"restored={release.ReleaseVersion}", ct);

            return Results.Ok(release);
        });

        // ── Asset register, and the list of what is deliberately absent ─────
        group.MapGet("/assets", async (
            ICompanionKnowledgeGovernance governance,
            CancellationToken ct) =>
            Results.Ok(await governance.BuildAssetRegisterAsync(ct)));

        return app;
    }

    private static string ActorId(ClaimsPrincipal principal) =>
        principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";

    private static async Task AuditAsync(
        LearnerDbContext db,
        ClaimsPrincipal principal,
        string action,
        string resourceType,
        string? resourceId,
        string details,
        CancellationToken ct)
    {
        var actorId = ActorId(principal);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = actorId,
            ActorAuthAccountId = actorId,
            ActorName = principal.Identity?.Name ?? actorId,
            Action = action,
            ResourceType = resourceType,
            ResourceId = resourceId,
            Details = details,
        });

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Approve or retire one version, or every version when omitted. The
/// optional reason is recorded on the source (F-028) and in the audit event.</summary>
public sealed record CompanionApprovalRequest(string? Version = null, string? Reason = null);

/// <summary>Publish a knowledge release. The optional evaluation reference names
/// the evaluation run that gated the release and is bound to the release row
/// atomically with publication (F-027).</summary>
public sealed record CompanionPublishReleaseRequest(
    string ReleaseVersion,
    string? Changelog = null,
    string? EvaluationReportRef = null);

/// <summary>
/// Reindex options. An empty <see cref="Professions"/> list means every
/// profession, which is the normal case after a rulebook edit. Sources that are
/// not profession-scoped are rebuilt regardless.
/// </summary>
public sealed record CompanionReindexRequest(
    IReadOnlyList<string>? Professions = null,
    bool? Embed = null);


/// <summary>P11 — triage-status update for one feedback row.</summary>
public sealed record CompanionFeedbackTriageRequest(string? TriageStatus);
