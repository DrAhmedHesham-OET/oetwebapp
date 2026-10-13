using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin surface for the Sami canonical intent / resource registry (SAMI query
/// bank, 13 Oct 2026, definition of done): inspect unresolved and high-volume
/// questions, see which resource each intent resolves and whether its route
/// exists in the deployed web build, correct one canonical mapping and have the
/// fix propagate — all without touching a model prompt or deploying.
///
/// <para>
/// Authorised like the rest of the companion admin surface
/// (<c>AdminAiConfig</c>). Every write records an <see cref="AuditEvent"/> and
/// invalidates the mapping cache. The self-check is on-demand only: it runs on an
/// admin click, never in CI, and calls no generation model (it may call the
/// embeddings endpoint for its paraphrase probes).
/// </para>
/// </summary>
public static class SamiQueryBankAdminEndpoints
{
    private const int SampleLimit = 20_000;

    // One detached embedding job at a time per process: repeated clicks must not run concurrent
    // passes (duplicate provider spend, tracked-entity races).
    private static readonly SemaphoreSlim EmbeddingJobGate = new(1, 1);

    public static IEndpointRouteBuilder MapSamiQueryBankAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/companion/navigation")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        // ── Registry overview: resources, intents, route status, volume ──────
        group.MapGet("/registry", async (
            int? days,
            LearnerDbContext db,
            ISamiMappingOverrides mappings,
            ISamiRouteManifest manifest,
            CancellationToken ct) =>
        {
            var window = Math.Clamp(days ?? 30, 1, 365);
            var since = DateTimeOffset.UtcNow.AddDays(-window);
            var sample = await LoadSampleAsync(db, since, ct);

            var stamps = await LoadStampsAsync(db, ct);
            var route = await manifest.GetAsync(forceRefresh: false, ct);
            var routes = route?.Routes ?? Array.Empty<string>();
            var manifestReady = route is not null && routes.Count > 0;

            var adminVariantCounts = (await mappings.GetIntentVariantsAsync(ct))
                .ToDictionary(p => p.Key, p => p.Value.Count, StringComparer.OrdinalIgnoreCase);

            var intents = SamiIntentCatalog.All;
            var intentCountByResource = intents
                .Where(i => !string.IsNullOrWhiteSpace(i.ResourceId))
                .GroupBy(i => i.ResourceId!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var resources = new List<object>();
            foreach (var d in CompanionDestinationRegistry.CatalogForIndexing)
            {
                var overridden = await mappings.GetRouteOverrideAsync(d.Id, ct);
                var effective = string.IsNullOrWhiteSpace(overridden) ? d.Path : overridden!;
                var superseded = d.SupersededById is not null;

                string status;
                if (superseded) status = "retired";
                else if (string.IsNullOrWhiteSpace(effective)) status = "unmapped";
                else if (!manifestReady) status = "unknown";
                else
                {
                    var probe = effective.Contains("{planCode}", StringComparison.Ordinal)
                        ? "/marketplace/packages/x"
                        : effective;
                    status = SamiRouteManifestClient.Matches(routes, probe) ? "verified" : "missing";
                }

                stamps.TryGetValue(d.Id, out var stamp);
                var rows = sample.Where(s => string.Equals(s.ResourceId, d.Id, StringComparison.OrdinalIgnoreCase)).ToList();

                resources.Add(new
                {
                    id = d.Id,
                    title = d.Title,
                    kind = d.Kind.ToString().ToLowerInvariant(),
                    description = d.Description,
                    defaultPath = d.Path,
                    routeOverride = string.IsNullOrWhiteSpace(overridden) ? null : overridden,
                    effectivePath = effective,
                    routeStatus = status,
                    unmapped = d.Unmapped,
                    supersededBy = d.SupersededById,
                    subtest = d.SubtestCode,
                    requiredModuleKey = d.RequiredModuleKey,
                    requiredFeatureFlag = d.RequiredFeatureFlag,
                    requiresTutorBook = d.RequiresTutorBook,
                    requiresEligibleSubscription = d.RequiresEligibleSubscription,
                    requiresBasicEnglish = d.RequiresBasicEnglish,
                    immersive = d.Immersive,
                    fallbackIds = d.FallbackIds,
                    owner = d.Owner,
                    sourceOfTruth = d.SourceOfTruth,
                    verifiedOn = CompanionDestination.VerifiedOn,
                    verifiedAgainst = CompanionDestination.VerifiedAgainst,
                    lastVerifiedAt = stamp?.VerifiedAt,
                    lastVerifiedBuild = stamp?.Build,
                    intentCount = intentCountByResource.TryGetValue(d.Id, out var n) ? n : 0,
                    answered = rows.Count(r => r.Outcome == "answered"),
                    locked = rows.Count(r => r.Outcome == "locked"),
                    unverified = rows.Count(r => r.Outcome == "unverified"),
                });
            }

            var intentRows = intents.Select(i =>
            {
                var rows = sample.Where(s => string.Equals(s.IntentId, i.IntentId, StringComparison.OrdinalIgnoreCase)).ToList();
                return new
                {
                    number = i.Number,
                    intentId = i.IntentId,
                    group = i.Group,
                    p0 = i.P0,
                    kind = i.Kind.ToString().ToLowerInvariant(),
                    deterministic = i.IsDeterministic,
                    resourceId = i.ResourceId,
                    answerKey = i.AnswerKey,
                    question = i.Question,
                    requiredBehaviour = i.RequiredBehaviour,
                    variantCount = i.Variants.Count,
                    adminVariantCount = adminVariantCounts.TryGetValue(i.IntentId, out var c) ? c : 0,
                    variants = i.Variants,
                    toolHints = i.ToolHints,
                    fallback = i.Fallback,
                    sourceOfTruth = i.SourceOfTruth,
                    owner = i.Owner,
                    events = rows.Count,
                    lastSeenAt = rows.Count == 0 ? (DateTimeOffset?)null : rows.Max(r => r.CreatedAt),
                };
            }).ToList();

            return Results.Ok(new
            {
                generatedAt = DateTimeOffset.UtcNow,
                windowDays = window,
                sampleCapped = sample.Count >= SampleLimit,
                bank = new
                {
                    expected = SamiIntentCatalog.ExpectedCount,
                    loaded = intents.Count,
                    problems = SamiIntentCatalog.Problems,
                },
                routeManifest = new
                {
                    available = manifestReady,
                    buildId = route?.BuildId,
                    routes = routes.Count,
                    fetchedAt = route?.FetchedAt,
                },
                resources,
                intents = intentRows,
            });
        });

        // ── Volume: by source, outcome and intent ────────────────────────────
        group.MapGet("/stats", async (int? days, LearnerDbContext db, CancellationToken ct) =>
        {
            var window = Math.Clamp(days ?? 30, 1, 365);
            var since = DateTimeOffset.UtcNow.AddDays(-window);
            var sample = await LoadSampleAsync(db, since, ct);

            var bySource = sample.GroupBy(r => r.Source).Select(g => new { source = g.Key, count = g.Count() })
                .OrderByDescending(x => x.count).ToList();
            var byOutcome = sample.GroupBy(r => r.Outcome).Select(g => new { outcome = g.Key, count = g.Count() })
                .OrderByDescending(x => x.count).ToList();
            var byMethod = sample
                .GroupBy(r => r.MatchMethod ?? "legacy")
                .Select(g => new
                {
                    method = g.Key,
                    count = g.Count(),
                    cached = g.Count(r => r.MatchCached),
                    averageScore = Math.Round(g.Average(r => r.Score), 3),
                })
                .OrderByDescending(x => x.count)
                .ToList();
            var topIntents = sample
                .Where(r => r.IntentId != null)
                .GroupBy(r => r.IntentId!)
                .Select(g => new { intentId = g.Key, count = g.Count(), lastSeenAt = g.Max(r => r.CreatedAt) })
                .OrderByDescending(x => x.count)
                .Take(25)
                .ToList();
            var daily = sample
                .GroupBy(r => DateOnly.FromDateTime(r.CreatedAt.UtcDateTime))
                .Select(g => new { date = g.Key.ToString("yyyy-MM-dd"), count = g.Count() })
                .OrderBy(x => x.date)
                .ToList();

            return Results.Ok(new
            {
                windowDays = window,
                events = sample.Count,
                sampleCapped = sample.Count >= SampleLimit,
                bySource,
                byOutcome,
                byMethod,
                topIntents,
                daily,
            });
        });

        // ── Unresolved and low-confidence questions, grouped ─────────────────
        group.MapGet("/unresolved", async (
            int? days,
            int? limit,
            LearnerDbContext db,
            ISamiIntentMatcher matcher,
            CancellationToken ct) =>
        {
            var window = Math.Clamp(days ?? 30, 1, 365);
            var since = DateTimeOffset.UtcNow.AddDays(-window);
            var take = Math.Clamp(limit ?? 100, 1, 300);

            List<UnresolvedRow> rows;
            try
            {
                rows = await db.SamiNavigationEvents.AsNoTracking()
                    .Where(e => e.CreatedAt >= since
                        && e.QueryText != null
                        && e.QueryHash != null
                        && (e.Outcome == "unresolved" || e.Outcome == "hint"))
                    .OrderByDescending(e => e.CreatedAt)
                    .Take(SampleLimit)
                    .Select(e => new UnresolvedRow(e.QueryHash!, e.QueryText!, e.CreatedAt, e.Language, e.IntentId, e.Score))
                    .ToListAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                rows = new List<UnresolvedRow>();
            }

            var items = new List<object>();
            foreach (var g in rows.GroupBy(r => r.Hash).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(r => r.At)).Take(take))
            {
                var latest = g.OrderByDescending(r => r.At).First();
                var now = await matcher.MatchAsync(latest.Text, ct);
                items.Add(new
                {
                    hash = g.Key,
                    text = latest.Text,
                    count = g.Count(),
                    lastSeenAt = latest.At,
                    language = latest.Language,
                    nearestIntentId = latest.IntentId,
                    nearestScore = Math.Round(latest.Score, 3),
                    currentIntentId = now.Best?.Intent.IntentId,
                    currentScore = Math.Round(now.Best?.Score ?? 0d, 3),
                    currentTier = now.Tier.ToString().ToLowerInvariant(),
                });
            }

            return Results.Ok(new { windowDays = window, items });
        });

        // ── Map a wording to an intent (adds a variant, no deploy) ───────────
        group.MapPost("/unresolved/map", async (
            SamiMapWordingRequest request,
            HttpContext http,
            LearnerDbContext db,
            ISamiMappingOverrides mappings,
            CancellationToken ct) =>
        {
            var text = request.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 300)
            {
                return Results.BadRequest(new { code = "text_invalid", message = "Wording must be 1-300 characters." });
            }

            var intent = SamiIntentCatalog.ById(request.IntentId);
            if (intent is null)
            {
                return Results.NotFound(new { code = "unknown_intent", message = $"Intent {request.IntentId} does not exist." });
            }

            if (CompanionPiiScreen.ContainsIdentifyingDetail(text))
            {
                return Results.BadRequest(new { code = "text_has_identifying_detail", message = "That wording looks like it contains identifying detail. Remove it first." });
            }

            var adminId = AdminId(http);
            var now = DateTimeOffset.UtcNow;
            db.SamiMappingOverrides.Add(new SamiMappingOverride
            {
                Id = Guid.NewGuid(),
                Kind = SamiMappingOverride.KindIntentVariant,
                Key = intent.IntentId,
                Value = text,
                Note = Truncate(request.Note, 300),
                Active = true,
                UpdatedByAdminId = adminId,
                CreatedAt = now,
                UpdatedAt = now,
            });
            db.AuditEvents.Add(Audit(http, adminId, "SamiIntentWordingAdded", "SamiIntent", intent.IntentId,
                new { intentId = intent.IntentId, number = intent.Number, length = text.Length }));

            await db.SaveChangesAsync(ct);
            mappings.Invalidate();
            return Results.Ok(new { intentId = intent.IntentId, number = intent.Number, added = true });
        });

        // ── Correct a resource's route (propagates immediately) ──────────────
        group.MapPut("/resources/{resourceId}/route", async (
            string resourceId,
            SamiRouteOverrideRequest request,
            HttpContext http,
            LearnerDbContext db,
            ISamiMappingOverrides mappings,
            ISamiRouteManifest manifest,
            CancellationToken ct) =>
        {
            var destination = CompanionDestinationRegistry.FindStatic(resourceId);
            if (destination is null || destination.SupersededById is not null)
            {
                return Results.NotFound(new { code = "unknown_resource", message = $"Resource {resourceId} does not exist." });
            }

            var route = request.Route?.Trim();
            if (!SamiMappingStore.IsAcceptableRoute(route))
            {
                return Results.BadRequest(new
                {
                    code = "route_invalid",
                    message = "A route is a path inside the web app: it starts with a single '/', has no scheme and no spaces.",
                });
            }

            var snapshot = await manifest.GetAsync(forceRefresh: false, ct);
            var known = snapshot is not null && snapshot.Routes.Count > 0
                ? SamiRouteManifestClient.Matches(snapshot.Routes, route!)
                : (bool?)null;
            if (known == false && !request.AcceptUnverified)
            {
                return Results.Conflict(new
                {
                    code = "route_not_in_build",
                    message = "That page is not in the deployed web build, so linking it would send learners to a 404. Check the path, or confirm to map it anyway.",
                    route,
                });
            }

            var adminId = AdminId(http);
            var now = DateTimeOffset.UtcNow;
            var existing = await db.SamiMappingOverrides
                .Where(m => m.Kind == SamiMappingOverride.KindResourceRoute && m.Key == destination.Id)
                .OrderByDescending(m => m.UpdatedAt)
                .FirstOrDefaultAsync(ct);

            var previous = existing?.Value;
            if (existing is null)
            {
                db.SamiMappingOverrides.Add(new SamiMappingOverride
                {
                    Id = Guid.NewGuid(),
                    Kind = SamiMappingOverride.KindResourceRoute,
                    Key = destination.Id,
                    Value = route!,
                    Note = Truncate(request.Note, 300),
                    Active = true,
                    UpdatedByAdminId = adminId,
                    CreatedAt = now,
                    UpdatedAt = now,
                    VerifiedAt = known == true ? now : null,
                    VerifiedBuild = known == true ? Truncate(snapshot?.BuildId, 64) : null,
                });
            }
            else
            {
                existing.Value = route!;
                existing.Note = Truncate(request.Note, 300);
                existing.Active = true;
                existing.UpdatedByAdminId = adminId;
                existing.UpdatedAt = now;
                existing.VerifiedAt = known == true ? now : null;
                existing.VerifiedBuild = known == true ? Truncate(snapshot?.BuildId, 64) : null;
            }

            db.AuditEvents.Add(Audit(http, adminId, "SamiResourceRouteUpdated", "SamiResource", destination.Id,
                new { resourceId = destination.Id, route, previous, verifiedInBuild = known }));

            await db.SaveChangesAsync(ct);
            mappings.Invalidate();
            return Results.Ok(new { resourceId = destination.Id, route, verifiedInBuild = known });
        });

        group.MapDelete("/resources/{resourceId}/route", async (
            string resourceId,
            HttpContext http,
            LearnerDbContext db,
            ISamiMappingOverrides mappings,
            CancellationToken ct) =>
        {
            var destination = CompanionDestinationRegistry.FindStatic(resourceId);
            if (destination is null)
            {
                return Results.NotFound(new { code = "unknown_resource", message = $"Resource {resourceId} does not exist." });
            }

            var rows = await db.SamiMappingOverrides
                .Where(m => m.Kind == SamiMappingOverride.KindResourceRoute && m.Key == destination.Id && m.Value != "")
                .ToListAsync(ct);
            var adminId = AdminId(http);
            var now = DateTimeOffset.UtcNow;
            foreach (var row in rows)
            {
                row.Active = false;
                row.UpdatedByAdminId = adminId;
                row.UpdatedAt = now;
            }

            db.AuditEvents.Add(Audit(http, adminId, "SamiResourceRouteReverted", "SamiResource", destination.Id,
                new { resourceId = destination.Id, reverted = rows.Count }));

            await db.SaveChangesAsync(ct);
            mappings.Invalidate();
            return Results.Ok(new { resourceId = destination.Id, reverted = rows.Count });
        });

        // ── Wrong-link reports from learners, joined to what Sami resolved ──
        group.MapGet("/reports", async (
            string? status,
            int? limit,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var take = Math.Clamp(limit ?? 100, 1, 300);
            var wanted = string.IsNullOrWhiteSpace(status) ? "open" : status.Trim().ToLowerInvariant();

            var reports = await db.CompanionMessageFeedbacks.AsNoTracking()
                .Where(f => f.Verdict == "report"
                    && f.Comment != null
                    && f.Comment.StartsWith("wrong_link")
                    && (wanted == "all" || f.TriageStatus == wanted))
                .OrderByDescending(f => f.CreatedAt)
                .Take(take)
                .ToListAsync(ct);

            // A deterministic answer is recorded against the assistant message it produced.
            // A model-answered turn (assisted, hint, unresolved) is recorded before the
            // model runs, so it carries the LEARNER's message id: a report filed against the
            // assistant reply is joined to it through the user message that preceded it.
            var messageIds = reports.Select(r => r.MessageId).Distinct().ToList();
            var eventByMessage = new Dictionary<string, SamiNavigationEvent>();
            var eventForReport = new Dictionary<Guid, SamiNavigationEvent>();
            try
            {
                var found = await db.SamiNavigationEvents.AsNoTracking()
                    .Where(e => e.MessageId != null && messageIds.Contains(e.MessageId))
                    .ToListAsync(ct);
                eventByMessage = found
                    .GroupBy(e => e.MessageId!)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.CreatedAt).First());

                var unmatched = reports.Where(r => !eventByMessage.ContainsKey(r.MessageId)).ToList();
                foreach (var report in unmatched)
                {
                    var replyAt = await db.AiAssistantMessages.AsNoTracking()
                        .Where(m => m.Id == report.MessageId && m.ThreadId == report.ThreadId)
                        .Select(m => (DateTimeOffset?)m.CreatedAt)
                        .FirstOrDefaultAsync(ct);
                    if (replyAt is not { } repliedAt) continue;

                    var userMessageId = await db.AiAssistantMessages.AsNoTracking()
                        .Where(m => m.ThreadId == report.ThreadId && m.Role == "user" && m.CreatedAt < repliedAt)
                        .OrderByDescending(m => m.CreatedAt)
                        .Select(m => m.Id)
                        .FirstOrDefaultAsync(ct);
                    if (userMessageId is null) continue;

                    var viaUser = await db.SamiNavigationEvents.AsNoTracking()
                        .Where(e => e.MessageId == userMessageId)
                        .OrderByDescending(e => e.CreatedAt)
                        .FirstOrDefaultAsync(ct);
                    if (viaUser is not null) eventForReport[report.Id] = viaUser;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The join is context for triage; the reports themselves still list.
            }

            var items = reports.Select(r =>
            {
                if (!eventByMessage.TryGetValue(r.MessageId, out var e))
                {
                    eventForReport.TryGetValue(r.Id, out e);
                }
                return new
                {
                    id = r.Id,
                    createdAt = r.CreatedAt,
                    userId = r.UserId,
                    threadId = r.ThreadId,
                    messageId = r.MessageId,
                    comment = r.Comment,
                    triageStatus = r.TriageStatus,
                    intentId = e?.IntentId,
                    resourceId = e?.ResourceId,
                    route = e?.Route,
                    source = e?.Source,
                    outcome = e?.Outcome,
                    reason = e?.Reason,
                };
            }).ToList();

            return Results.Ok(new { status = wanted, items });
        });

        // ── Hybrid matching: semantic index status, rebuild, calibration ──────
        group.MapGet("/semantic", async (
            ISamiSemanticIndex semantic,
            ICompanionVectorRepair vectors,
            OetLearner.Api.Services.AiAssistant.Indexing.IStoredEmbeddingRepair stored,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var status = await semantic.GetStatusAsync(ct);
            var knowledge = await vectors.GetHealthAsync(ct);
            var other = await stored.GetHealthAsync(ct);

            // The platform's own embedding calls over 30 days: zero successes while the
            // companion is in use means the legacy path is being refused.
            var since = DateTimeOffset.UtcNow.AddDays(-30);
            var embeddingOk = 0;
            var embeddingFailed = 0;
            try
            {
                embeddingOk = await db.AiUsageRecords.AsNoTracking().CountAsync(
                    r => r.FeatureCode == AiFeatureCodes.EmbeddingsGenerate
                        && r.CreatedAt >= since
                        && r.Outcome == AiCallOutcome.Success,
                    ct);
                embeddingFailed = await db.AiUsageRecords.AsNoTracking().CountAsync(
                    r => r.FeatureCode == AiFeatureCodes.EmbeddingsGenerate
                        && r.CreatedAt >= since
                        && r.Outcome != AiCallOutcome.Success,
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Diagnostics only; the page still renders.
            }

            return Results.Ok(new
            {
                knowledgeVectors = new
                {
                    chunks = knowledge.Chunks,
                    semantic = knowledge.Semantic,
                    unverified = knowledge.Unverified,
                    withoutVector = knowledge.WithoutVector,
                    label = knowledge.Label,
                },
                embeddingCalls30d = new { success = embeddingOk, failed = embeddingFailed },
                otherEmbeddingStores = new
                {
                    label = other.Label,
                    codebase = new { total = other.Codebase.Total, semantic = other.Codebase.Semantic, pending = other.Codebase.Pending },
                    writingScenarios = new
                    {
                        total = other.WritingScenarios.Total,
                        semantic = other.WritingScenarios.Semantic,
                        pending = other.WritingScenarios.Pending,
                    },
                    recordings = new
                    {
                        total = other.Recordings.Total,
                        semantic = other.Recordings.Semantic,
                        pending = other.Recordings.Pending,
                    },
                },
                providerConfigured = status.ProviderConfigured,
                modelId = status.ModelId,
                wordings = status.Wordings,
                intents = status.Intents,
                missing = status.Missing,
                ready = status.Ready,
                loadedAt = status.LoadedAt,
                lastError = status.LastError,
                thresholds = new
                {
                    acceptScore = SamiSemanticThresholds.AcceptScore,
                    acceptMargin = SamiSemanticThresholds.AcceptMargin,
                    modelBandFloor = SamiSemanticThresholds.ModelBandFloor,
                    modelAcceptConfidence = SamiSemanticThresholds.ModelAcceptConfidence,
                    modelCandidates = SamiSemanticThresholds.ModelCandidates,
                    promoteHits = SamiSemanticThresholds.PromoteHits,
                    promoteScore = SamiSemanticThresholds.PromoteScore,
                },
            });
        });

        group.MapPost("/semantic/rebuild", async (
            SamiSemanticRebuildRequest? request,
            HttpContext http,
            LearnerDbContext db,
            ISamiSemanticIndex semantic,
            CancellationToken ct) =>
        {
            var before = await semantic.GetStatusAsync(ct);
            if (!before.ProviderConfigured)
            {
                return Results.Conflict(new
                {
                    code = "no_semantic_provider",
                    message = "No semantic embedding provider is configured, so there is nothing to build. "
                        + OetLearner.Api.Services.Seeding.VoyageProviderDefaults.AdminHint
                        + " Fixed matching and the model fallback still run.",
                });
            }

            var full = request?.Full ?? false;

            // A first full build embeds a couple of thousand short wordings in batches: longer
            // than a request should wait. It runs detached and persists as it goes; the
            // status endpoint shows what is still missing.
            if (!await EmbeddingJobGate.WaitAsync(0, ct))
            {
                return Results.Conflict(new
                {
                    code = "embedding_job_running",
                    message = "A re-embedding or index build is already running. Refresh in a minute to see its progress.",
                });
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await semantic.BuildAsync(full, CancellationToken.None);
                }
                catch
                {
                    // BuildAsync records its own failures; nothing to surface from a detached run.
                }
                finally
                {
                    EmbeddingJobGate.Release();
                }
            });

            var adminId = AdminId(http);
            db.AuditEvents.Add(Audit(http, adminId, "SamiSemanticIndexRebuild", "SamiRegistry", "semantic-index",
                new { full, missingBefore = before.Missing }));
            await db.SaveChangesAsync(ct);

            return Results.Accepted(value: new { started = true, full, missingBefore = before.Missing });
        })
        .RequireRateLimiting("PerUserWrite");

        // Re-embed now: the same repair the background cycle runs (companion knowledge chunks,
        // codebase index, Writing scenario exemplars, recording chunks), on an admin click.
        // Detached, with its own scope, because a corpus is more than a request should wait for.
        group.MapPost("/embeddings/repair", async (
            HttpContext http,
            LearnerDbContext db,
            ISamiSemanticIndex semantic,
            IServiceScopeFactory scopes,
            CancellationToken ct) =>
        {
            var before = await semantic.GetStatusAsync(ct);
            if (!before.ProviderConfigured)
            {
                return Results.Conflict(new
                {
                    code = "no_semantic_provider",
                    message = "No semantic embedding provider is configured, so there is nothing to re-embed with.",
                });
            }

            if (!await EmbeddingJobGate.WaitAsync(0, ct))
            {
                return Results.Conflict(new
                {
                    code = "embedding_job_running",
                    message = "A re-embedding or index build is already running. Refresh in a minute to see its progress.",
                });
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var companion = scope.ServiceProvider.GetRequiredService<ICompanionVectorRepair>();
                    await companion.RepairAsync(maxBatches: 30, CancellationToken.None);
                    var others = scope.ServiceProvider
                        .GetRequiredService<OetLearner.Api.Services.AiAssistant.Indexing.IStoredEmbeddingRepair>();
                    await others.RepairAsync(maxBatches: 30, CancellationToken.None);
                }
                catch
                {
                    // The repair services log their own failures; nothing to surface from a detached run.
                }
                finally
                {
                    EmbeddingJobGate.Release();
                }
            });

            var adminId = AdminId(http);
            db.AuditEvents.Add(Audit(http, adminId, "SamiEmbeddingRepairStarted", "SamiRegistry", "embedding-repair",
                new { model = before.ModelId }));
            await db.SaveChangesAsync(ct);

            return Results.Accepted(value: new { started = true });
        })
        .RequireRateLimiting("PerUserWrite");

        group.MapPost("/semantic/calibrate", async (
            HttpContext http,
            LearnerDbContext db,
            ISamiSemanticIndex semantic,
            CancellationToken ct) =>
        {
            var calibration = await semantic.CalibrateAsync(ct);
            if (calibration is null)
            {
                return Results.Conflict(new
                {
                    code = "index_not_ready",
                    message = "The semantic index is not built yet, so there is nothing to calibrate against.",
                });
            }

            var adminId = AdminId(http);
            db.AuditEvents.Add(Audit(http, adminId, "SamiSemanticCalibrated", "SamiRegistry", "semantic-index",
                new { calibration.Samples, calibration.RecommendedThreshold }));
            await db.SaveChangesAsync(ct);

            return Results.Ok(new
            {
                samples = calibration.Samples,
                margin = calibration.Margin,
                acceptScore = calibration.AcceptScore,
                acceptMargin = calibration.AcceptMargin,
                recommendedThreshold = calibration.RecommendedThreshold,
                rows = calibration.Rows.Select(r => new
                {
                    threshold = r.Threshold,
                    accepted = r.Accepted,
                    coverage = r.Coverage,
                    precision = r.Precision,
                }),
            });
        })
        .RequireRateLimiting("PerUserWrite");

        // ── Try a question: the spec's response object, no learner account needed ──
        group.MapPost("/probe", async (
            SamiProbeRequest request,
            ISamiIntentMatcher matcher,
            ISamiSemanticIndex semantic,
            ISamiWordingCache wordings,
            ISamiMappingOverrides mappings,
            ISamiRouteManifest manifest,
            CancellationToken ct) =>
        {
            var text = request.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 300)
            {
                return Results.BadRequest(new { code = "text_invalid", message = "Wording must be 1-300 characters." });
            }

            var script = SamiText.DetectScript(text);
            var style = SamiArabicStyleDetector.Detect(text, script);
            var fixedMatch = await matcher.MatchAsync(text, ct);

            // The same gates the live resolver applies before it spends an embedding or model
            // call: short, not carrying identifying detail, and not a Latin message that shares
            // no concept with the bank. A gated wording reports what the live path would do.
            var wordCount = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            string? gate = null;
            if (wordCount > 18) gate = "longer than 18 words";
            else if (text.Length < 3) gate = "too short";
            else if (CompanionPiiScreen.ContainsIdentifyingDetail(text)) gate = "carries identifying detail";
            else if (fixedMatch.Best is null && script is SamiScript.Latin or SamiScript.Neutral)
            {
                gate = "shares no concept with any canonical wording";
            }

            var gatedOff = gate is not null && fixedMatch.Tier != SamiMatchTier.Confident;
            var found = gatedOff
                ? SamiSemanticSearch.Unavailable("gated: " + gate)
                : await semantic.SearchAsync(text, SamiSemanticThresholds.ModelCandidates, ct);
            var remembered = gatedOff ? null : await wordings.TryGetAsync(text, ct);

            // The same order the live resolver uses, minus the model call.
            string method;
            SamiIntent? intent = null;
            double score = 0d;
            double margin = 0d;

            var fixedBest = fixedMatch.Best;
            if (fixedMatch.Tier == SamiMatchTier.Confident && fixedBest is not null)
            {
                method = "exact";
                intent = fixedBest.Intent;
                score = fixedBest.Score;
                margin = fixedMatch.Margin;
            }
            else if (remembered is { Status: SamiResolvedWording.StatusRejected })
            {
                method = "rejected";
            }
            else if (remembered is not null && SamiIntentCatalog.ById(remembered.IntentId) is { } rememberedIntent)
            {
                method = "cached";
                intent = rememberedIntent;
                score = remembered.Score;
            }
            else
            {
                var top = found.Available ? found.Best : null;
                var disagrees = top is not null
                    && fixedMatch.Tier == SamiMatchTier.Hint
                    && fixedBest is not null
                    && fixedBest.Intent.HandlerKey != top.Intent.HandlerKey
                    && fixedBest.Score >= 0.60d;

                if (top is not null
                    && top.Score >= SamiSemanticThresholds.AcceptScore
                    && found.Margin >= SamiSemanticThresholds.AcceptMargin
                    && !disagrees)
                {
                    method = "embedding";
                    intent = top.Intent;
                    score = top.Score;
                    margin = found.Margin;
                }
                else
                {
                    var pool = new List<SamiIntent>();
                    foreach (var hit in found.Hits.Where(h => h.Score >= SamiSemanticThresholds.ModelBandFloor))
                    {
                        if (hit.Intent.IsDeterministic && pool.All(p => p.IntentId != hit.Intent.IntentId)) pool.Add(hit.Intent);
                    }

                    foreach (var candidate in fixedMatch.Candidates)
                    {
                        if (candidate.Intent.IsDeterministic && pool.All(p => p.IntentId != candidate.Intent.IntentId)) pool.Add(candidate.Intent);
                    }

                    method = pool.Count > 0 ? "model_fallback" : "unresolved";
                    score = found.Best?.Score ?? fixedBest?.Score ?? 0d;
                    margin = found.Margin;
                }
            }

            object? resource = null;
            string? route = null;
            string? resourceId = intent?.ResourceId;
            if (!string.IsNullOrWhiteSpace(resourceId))
            {
                var destination = CompanionDestinationRegistry.FindStatic(resourceId);
                if (destination is not null)
                {
                    var overridden = await mappings.GetRouteOverrideAsync(destination.Id, ct);
                    var effective = string.IsNullOrWhiteSpace(overridden) ? destination.Path : overridden!;
                    var snapshot = await manifest.GetAsync(forceRefresh: false, ct);
                    var routeStatus = "unknown";
                    if (string.IsNullOrWhiteSpace(effective)) routeStatus = "unmapped";
                    else if (snapshot is not null && snapshot.Routes.Count > 0)
                    {
                        var probePath = effective.Contains("{planCode}", StringComparison.Ordinal)
                            ? "/marketplace/packages/x"
                            : effective;
                        routeStatus = SamiRouteManifestClient.Matches(snapshot.Routes, probePath) ? "verified" : "missing";
                    }

                    route = effective;
                    resource = new
                    {
                        id = destination.Id,
                        title = destination.Title,
                        defaultPath = destination.Path,
                        routeOverride = string.IsNullOrWhiteSpace(overridden) ? null : overridden,
                        effectivePath = effective,
                        routeStatus,
                        requiredModuleKey = destination.RequiredModuleKey,
                        requiresTutorBook = destination.RequiresTutorBook,
                        requiresEligibleSubscription = destination.RequiresEligibleSubscription,
                        immersive = destination.Immersive,
                        owner = destination.Owner,
                        verifiedOn = CompanionDestination.VerifiedOn,
                        verifiedAgainst = CompanionDestination.VerifiedAgainst,
                    };
                }
            }

            string action;
            if (intent is null) action = method == "model_fallback" ? "model_classifies" : "report_unverified";
            else if (intent.Kind == SamiIntentKind.Boundary) action = "refuse";
            else if (!intent.IsDeterministic) action = "model_answers";
            else if (!string.IsNullOrWhiteSpace(resourceId))
            {
                var immersive = CompanionDestinationRegistry.FindStatic(resourceId)?.Immersive == true;
                action = immersive ? "start" : "open";
            }
            else action = "answer";

            return Results.Ok(new
            {
                text,
                script = script.ToString().ToLowerInvariant(),
                style = style.ToString().ToLowerInvariant(),
                method,
                score = Math.Round(score, 3),
                margin = Math.Round(margin, 3),
                intent_id = intent?.IntentId,
                intentNumber = intent?.Number,
                question = intent?.Question,
                kind = intent?.Kind.ToString().ToLowerInvariant(),
                deterministic = intent?.IsDeterministic,
                answer_key = intent?.AnswerKey,
                resource_id = resourceId,
                route,
                action,
                entitled = (bool?)null,
                entitledNote = "Entitlement is resolved per learner at answer time from the live entitlement snapshot; the probe has no learner.",
                verified_at = CompanionDestination.VerifiedOn,
                resource,
                stages = new
                {
                    fixedVocabulary = new
                    {
                        tier = fixedMatch.Tier.ToString().ToLowerInvariant(),
                        score = Math.Round(fixedBest?.Score ?? 0d, 3),
                        margin = Math.Round(fixedMatch.Margin, 3),
                        intentId = fixedBest?.Intent.IntentId,
                    },
                    remembered = remembered is null ? null : new
                    {
                        intentId = remembered.IntentId,
                        method = remembered.Method,
                        score = Math.Round(remembered.Score, 3),
                        hits = remembered.Hits,
                        status = remembered.Status,
                    },
                    embedding = new
                    {
                        available = found.Available,
                        reason = found.Reason,
                        score = Math.Round(found.Best?.Score ?? 0d, 3),
                        margin = Math.Round(found.Margin, 3),
                    },
                },
                candidates = found.Hits.Select(h => new
                {
                    intentId = h.Intent.IntentId,
                    intentNumber = h.Intent.Number,
                    question = h.Intent.Question,
                    score = Math.Round(h.Score, 3),
                    wording = h.Wording,
                    deterministic = h.Intent.IsDeterministic,
                }),
            });
        })
        .RequireRateLimiting("PerUserWrite");

        // ── Learned wordings: what the embedding / model stages resolved ──────
        group.MapGet("/learned", async (
            string? status,
            int? limit,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var take = Math.Clamp(limit ?? 100, 1, 300);
            var wanted = string.IsNullOrWhiteSpace(status) ? "active" : status.Trim().ToLowerInvariant();

            try
            {
                var query = db.SamiResolvedWordings.AsNoTracking().AsQueryable();
                if (wanted != "all") query = query.Where(w => w.Status == wanted);

                var rows = await query
                    .OrderByDescending(w => w.Hits)
                    .ThenByDescending(w => w.LastUsedAt)
                    .Take(take)
                    .ToListAsync(ct);

                var items = rows.Select(w =>
                {
                    var intent = SamiIntentCatalog.ById(w.IntentId);
                    return new
                    {
                        id = w.Id,
                        text = w.Text,
                        intentId = w.IntentId,
                        intentNumber = intent?.Number,
                        question = intent?.Question,
                        method = w.Method,
                        score = Math.Round(w.Score, 3),
                        hits = w.Hits,
                        status = w.Status,
                        createdAt = w.CreatedAt,
                        lastUsedAt = w.LastUsedAt,
                    };
                }).ToList();

                return Results.Ok(new { status = wanted, items });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The table does not exist yet (rolling deploy): the page still works.
                return Results.Ok(new { status = wanted, items = Array.Empty<object>() });
            }
        });

        group.MapPost("/learned/{id:guid}/promote", async (
            Guid id,
            HttpContext http,
            LearnerDbContext db,
            ISamiWordingCache wordings,
            CancellationToken ct) =>
        {
            var adminId = AdminId(http);
            var ok = await wordings.PromoteAsync(id, adminId, ct);
            if (!ok)
            {
                return Results.NotFound(new { code = "unknown_wording", message = "That remembered wording does not exist." });
            }

            db.AuditEvents.Add(Audit(http, adminId, "SamiLearnedWordingPromoted", "SamiWording", id.ToString("N"), new { id }));
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { id, status = SamiResolvedWording.StatusPromoted });
        })
        .RequireRateLimiting("PerUserWrite");

        group.MapPost("/learned/{id:guid}/reject", async (
            Guid id,
            HttpContext http,
            LearnerDbContext db,
            ISamiWordingCache wordings,
            CancellationToken ct) =>
        {
            var adminId = AdminId(http);
            var ok = await wordings.RejectAsync(id, adminId, ct);
            if (!ok)
            {
                return Results.NotFound(new { code = "unknown_wording", message = "That remembered wording does not exist." });
            }

            db.AuditEvents.Add(Audit(http, adminId, "SamiLearnedWordingRejected", "SamiWording", id.ToString("N"), new { id }));
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { id, status = SamiResolvedWording.StatusRejected });
        })
        .RequireRateLimiting("PerUserWrite");

        // ── On-demand regression pack (never CI, no generation model, writes only stamps) ──
        group.MapPost("/self-check", async (
            HttpContext http,
            LearnerDbContext db,
            ISamiIntentMatcher matcher,
            ISamiRouteManifest manifest,
            ISamiMappingOverrides mappings,
            ISamiSemanticIndex semantic,
            CancellationToken ct) =>
        {
            var report = await SamiSelfCheck.RunAsync(matcher, manifest, mappings, semantic, ct);

            // A passing run stamps every verified resource with when and against which
            // build it was confirmed ("last_verified_at" in the registry).
            var verifiedCount = 0;
            var snapshot = await manifest.GetAsync(forceRefresh: false, ct);
            if (snapshot is not null && snapshot.Routes.Count > 0)
            {
                var now = DateTimeOffset.UtcNow;
                var build = Truncate(snapshot.BuildId, 64);
                var existing = await db.SamiMappingOverrides
                    .Where(m => m.Kind == SamiMappingOverride.KindResourceRoute)
                    .ToListAsync(ct);

                foreach (var d in CompanionDestinationRegistry.CatalogForIndexing)
                {
                    if (d.SupersededById is not null || d.Unmapped) continue;
                    var path = d.Path.Contains("{planCode}", StringComparison.Ordinal) ? "/marketplace/packages/x" : d.Path;
                    var overridden = await mappings.GetRouteOverrideAsync(d.Id, ct);
                    if (!string.IsNullOrWhiteSpace(overridden)) path = overridden!;
                    if (!SamiRouteManifestClient.Matches(snapshot.Routes, path)) continue;

                    var row = existing.FirstOrDefault(m => string.Equals(m.Key, d.Id, StringComparison.OrdinalIgnoreCase));
                    if (row is null)
                    {
                        db.SamiMappingOverrides.Add(new SamiMappingOverride
                        {
                            Id = Guid.NewGuid(),
                            Kind = SamiMappingOverride.KindResourceRoute,
                            Key = d.Id,
                            Value = string.Empty,
                            Active = true,
                            CreatedAt = now,
                            UpdatedAt = now,
                            VerifiedAt = now,
                            VerifiedBuild = build,
                        });
                    }
                    else
                    {
                        row.VerifiedAt = now;
                        row.VerifiedBuild = build;
                    }

                    verifiedCount++;
                }
            }

            var adminId = AdminId(http);
            db.AuditEvents.Add(Audit(http, adminId, "SamiSelfCheckRun", "SamiRegistry", "self-check",
                new { passed = report.Passed, checks = report.Checks, failed = report.Failed, verifiedResources = verifiedCount }));
            await db.SaveChangesAsync(ct);

            return Results.Ok(new
            {
                report.RanAt,
                report.Passed,
                report.Checks,
                report.Failed,
                verifiedResources = verifiedCount,
                sections = report.Sections.Select(s => new
                {
                    name = s.Name,
                    failed = s.Failed,
                    checks = s.Checks.Select(c => new { id = c.Id, label = c.Label, ok = c.Ok, detail = c.Detail }),
                }),
            });
        })
        .RequireRateLimiting("PerUserWrite");

        return app;
    }

    private sealed record SampleRow(
        DateTimeOffset CreatedAt, string Source, string Outcome, string? IntentId, string? ResourceId,
        string? MatchMethod, bool MatchCached, double Score);

    private sealed record UnresolvedRow(
        string Hash, string Text, DateTimeOffset At, string Language, string? IntentId, double Score);

    private sealed record Stamp(DateTimeOffset? VerifiedAt, string? Build);

    private static async Task<List<SampleRow>> LoadSampleAsync(
        LearnerDbContext db, DateTimeOffset since, CancellationToken ct)
    {
        try
        {
            return await db.SamiNavigationEvents.AsNoTracking()
                .Where(e => e.CreatedAt >= since)
                .OrderByDescending(e => e.CreatedAt)
                .Take(SampleLimit)
                .Select(e => new SampleRow(
                    e.CreatedAt, e.Source, e.Outcome, e.IntentId, e.ResourceId, e.MatchMethod, e.MatchCached, e.Score))
                .ToListAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The table does not exist yet (rolling deploy): the registry page still works.
            return new List<SampleRow>();
        }
    }

    private static async Task<Dictionary<string, Stamp>> LoadStampsAsync(LearnerDbContext db, CancellationToken ct)
    {
        try
        {
            var rows = await db.SamiMappingOverrides.AsNoTracking()
                .Where(m => m.Kind == SamiMappingOverride.KindResourceRoute && m.VerifiedAt != null)
                .Select(m => new { m.Key, m.VerifiedAt, m.VerifiedBuild })
                .ToListAsync(ct);
            return rows
                .GroupBy(r => r.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var latest = g.OrderByDescending(r => r.VerifiedAt).First();
                        return new Stamp(latest.VerifiedAt, latest.VerifiedBuild);
                    },
                    StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new Dictionary<string, Stamp>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string AdminId(HttpContext http) =>
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown-admin";

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : (value.Length <= max ? value.Trim() : value[..max].Trim());

    private static AuditEvent Audit(
        HttpContext http, string adminId, string action, string resourceType, string resourceId, object details) =>
        new()
        {
            Id = $"AUD-{Guid.NewGuid():N}",
            OccurredAt = DateTimeOffset.UtcNow,
            ActorId = adminId,
            ActorAuthAccountId = adminId,
            ActorName = http.User.Identity?.Name ?? adminId,
            Action = action,
            ResourceType = resourceType,
            ResourceId = resourceId.Length <= 64 ? resourceId : resourceId[..64],
            Details = JsonSerializer.Serialize(details),
        };
}

public sealed record SamiMapWordingRequest(string? Text, string? IntentId, string? Note);

public sealed record SamiRouteOverrideRequest(string? Route, string? Note, bool AcceptUnverified = false);

public sealed record SamiSemanticRebuildRequest(bool Full = false);

public sealed record SamiProbeRequest(string? Text);
