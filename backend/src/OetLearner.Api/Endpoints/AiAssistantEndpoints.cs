using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant;
using OetLearner.Api.Services.AiAssistant.Safety;
using OetLearner.Api.Services.AiAssistant.SystemPrompts;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Endpoints;

public static class AiAssistantEndpoints
{
    public static void MapAiAssistantEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/ai-assistant")
            .RequireAuthorization()
            .RequireRateLimiting("AiInteractive")
            .WithTags("AI Assistant");

        // Read-only GETs (thread list, model catalog, message history) never
        // call a model, and the assistant widget fetches them on every page
        // mount. Under the group's 6/min AiInteractive budget a learner who
        // opened ~3 pages in a minute got 429s, so these use the general
        // PerUser budget instead (endpoint policy overrides the group's).

        // Thread CRUD
        group.MapGet("/threads", async (
            [FromServices] IAiAssistantOrchestrator orchestrator,
            HttpContext ctx,
            [FromQuery] int skip = 0,
            [FromQuery] int take = 20,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            var threads = await orchestrator.ListThreadsAsync(userId, skip, take, ct);
            return Results.Ok(threads);
        }).RequireRateLimiting("PerUser");

        group.MapPost("/threads", async (
            [FromServices] IAiAssistantOrchestrator orchestrator,
            HttpContext ctx,
            [FromBody] CreateAiThreadRequest? req,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            var role = GetUserRole(ctx.User);
            var thread = await orchestrator.CreateThreadAsync(userId, role, req?.Title, ct);
            return Results.Created($"/v1/ai-assistant/threads/{thread.Id}", thread);
        });

        // Rename a conversation. Ownership-checked; 404 covers both missing
        // and foreign threads so ids cannot be probed.
        group.MapPatch("/threads/{threadId}", async (
            string threadId,
            [FromServices] IAiAssistantOrchestrator orchestrator,
            HttpContext ctx,
            [FromBody] RenameAiThreadRequest? req,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            var title = (req?.Title ?? string.Empty).Trim();
            if (title.Length == 0 || title.Length > 256)
                return new ApiErrorResult(400, "ai_thread_title_invalid", "Title must be 1–256 characters.");

            var renamed = await orchestrator.RenameThreadAsync(threadId, userId, title, ct);
            return renamed ? Results.NoContent() : Results.NotFound();
        }).RequireRateLimiting("PerUserWrite");

        // Per-conversation model override. Claude API ids, UBAG browser ids
        // and (learners only, while the provider row is active) OpenCode ids
        // are separate catalogs; unknown ids 400. Null/empty clears back to
        // the feature-route default.
        group.MapPatch("/threads/{threadId}/model", async (
            string threadId,
            [FromServices] IAiAssistantOrchestrator orchestrator,
            [FromServices] IAiProviderRegistry providerRegistry,
            [FromServices] LearnerDbContext db,
            HttpContext ctx,
            ILoggerFactory loggerFactory,
            [FromBody] SetAiThreadModelRequest? req,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            var model = string.IsNullOrWhiteSpace(req?.Model) ? null : req.Model.Trim();
            // Owner decision (12 Oct 2026): candidates never see or choose the model; the provider is a
            // global admin setting. A clear (null) is refused too, so no per-thread state is written.
            if (GetUserRole(ctx.User) == ApplicationUserRoles.Learner)
                return new ApiErrorResult(403, "ai_assistant_model_role_not_allowed", "The model is set by the platform and cannot be changed.");
            if (model is not null && !AssistantModelCatalog.IsThreadSelectable(model))
                return new ApiErrorResult(400, "ai_assistant_model_unknown", "Unknown assistant model.");
            if (AssistantModelCatalog.IsClaudeApiModel(model))
            {
                // Claude is the owner's Max subscription (never the paid API); the row must be on.
                var row = await providerRegistry.FindByCodeAsync(AssistantModelCatalog.ClaudeSubscriptionProviderCode, ct);
                if (row?.IsActive != true || string.IsNullOrWhiteSpace(row.ApiKeyHint))
                    return new ApiErrorResult(400, "ai_assistant_model_unavailable", "The Claude subscription is not available right now.");
            }
            if (AssistantModelCatalog.IsUbagModel(model))
            {
                var row = await providerRegistry.FindByCodeAsync(UbagProviderRouteDefaults.ProviderCode, ct);
                if (row?.IsActive != true || string.IsNullOrWhiteSpace(row.ApiKeyHint)
                    || !row.AllowedModelsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Contains(model, StringComparer.OrdinalIgnoreCase))
                    return new ApiErrorResult(400, "ai_assistant_model_unavailable", "This UBAG model is not available right now.");
            }

            if (AssistantModelCatalog.IsServedByOpenCode(model))
            {
                // Role first, so a non-learner learns nothing about whether the provider is switched on.
                if (GetUserRole(ctx.User) is not (ApplicationUserRoles.Learner or ApplicationUserRoles.Admin or ApplicationUserRoles.Expert))
                    return new ApiErrorResult(400, "ai_assistant_model_role_not_allowed", "This model is only available to learners and staff.");
                if (!(await GetOpenCodeModelsAsync(providerRegistry, db, ct)).Contains(AssistantModelCatalog.NativeOpenCodeModel(model!)))
                    return new ApiErrorResult(400, "ai_assistant_model_unavailable", "This model is not available right now.");
            }

            // A Z.AI model is only offered when that row is active AND credentialed. Without this the
            // picker would advertise models the learner cannot actually run, and pinning one would
            // leave the thread on a dead provider until it failed over.
            if (AssistantModelCatalog.IsZaiModel(model)
                && !await ProviderIsServingAsync(providerRegistry, ZaiProviderDefaults.ProviderCode, model, ct,
                    loggerFactory.CreateLogger("AiAssistantThreadModel")))
            {
                return new ApiErrorResult(400, "ai_assistant_model_unavailable", "This model is not available right now.");
            }

            var saved = await orchestrator.SetThreadModelAsync(threadId, userId, model, ct);
            return saved ? Results.NoContent() : Results.NotFound();
        }).RequireRateLimiting("PerUserWrite");

        // F-010 — temporary reply-language override for THIS conversation only.
        // english/arabic/mixed; null clears back to the learner's saved preference.
        // Ownership-checked like rename: a foreign thread id reads as 404.
        group.MapPut("/threads/{threadId}/language", async (
            string threadId,
            [FromServices] LearnerDbContext db,
            HttpContext ctx,
            [FromBody] SetAiThreadLanguageRequest? req,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            var raw = string.IsNullOrWhiteSpace(req?.Language) ? null : req.Language.Trim().ToLowerInvariant();
            if (raw is not (null or "english" or "arabic" or "mixed"))
                return new ApiErrorResult(400, "ai_thread_language_unknown", "Language must be english, arabic, mixed, or empty to clear.");

            var thread = await db.AiAssistantThreads
                .FirstOrDefaultAsync(t => t.Id == threadId && t.UserId == userId, ct);
            if (thread is null) return Results.NotFound();

            thread.LanguageOverride = raw;
            thread.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { threadId, languageOverride = raw });
        }).RequireRateLimiting("PerUserWrite");

        // Provider groups share credential/activation checks, with a separate learner allowlist.
        // `claude_web` is a UBAG browser target, not an Anthropic model.
        group.MapGet("/models", async (
            [FromServices] IAiProviderRegistry providerRegistry,
            [FromServices] LearnerDbContext db,
            HttpContext ctx,
            CancellationToken ct = default) =>
        {
            var isLearner = GetUserRole(ctx.User) == ApplicationUserRoles.Learner;
            // Candidates are never shown the underlying provider or model.
            if (isLearner) return Results.Ok(new { groups = Array.Empty<object>(), models = Array.Empty<string>() });

            var probeMap = await LoadProbeMapAsync(db, ZaiProviderDefaults.ProviderCode, ct);
            var ubagRow = await providerRegistry.FindByCodeAsync(UbagProviderRouteDefaults.ProviderCode, ct);
            var ubagAllowed = new HashSet<string>(
                (ubagRow?.AllowedModelsCsv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                StringComparer.OrdinalIgnoreCase);
            // Owner decision 8 (11 Oct 2026): staff see only OpenAI, Gemini, GLM-5.3-Flash and Claude.
            // The learner list is its own allowlist and is not narrowed here.
            var ubagModels = ubagRow?.IsActive != true || string.IsNullOrWhiteSpace(ubagRow.ApiKeyHint)
                ? Array.Empty<string>()
                : AssistantModelCatalog.UbagModels
                    .Where(m => ubagAllowed.Contains(m))
                    .Where(m => isLearner || AssistantModelCatalog.IsStaffSamiModel(m))
                    .ToArray();
            // Claude = the owner's Max subscription (staff only; the learner branch returned above).
            var claudeRow = await providerRegistry.FindByCodeAsync(AssistantModelCatalog.ClaudeSubscriptionProviderCode, ct);
            var claudeModels = AssistantModelCatalog.ClaudeSubscriptionEnabledForStaff
                && claudeRow?.IsActive == true && !string.IsNullOrWhiteSpace(claudeRow.ApiKeyHint)
                ? AssistantModelCatalog.ClaudeApiModels.ToArray()
                : Array.Empty<string>();
            var groups = new List<object>();
            // A group also carries each model's reasoning efforts (and, for OpenCode Go, its display
            // name), so the picker shows a per-model effort dropdown without hardcoding vendor facts.
            object GroupOf(string provider, string label, string[] ids, IReadOnlyList<OpenCodeGoModel>? live = null) => new
            {
                provider,
                label,
                models = ids,
                efforts = ids.Select(id => (Id: id, Efforts: EffortsOf(id, live)))
                    .Where(x => x.Efforts.Length > 0)
                    .ToDictionary(x => x.Id, x => x.Efforts, StringComparer.Ordinal),
                labels = ids.Where(AssistantModelCatalog.IsOpenCodeGoModel)
                    .ToDictionary(id => id, AssistantModelCatalog.SamiModelLabel, StringComparer.Ordinal),
            };
            if (claudeModels.Length > 0)
                groups.Add(GroupOf(AssistantModelCatalog.ClaudeSubscriptionProviderCode, "Claude (Max subscription)", claudeModels));
            if (ubagModels.Length > 0)
                groups.Add(GroupOf(UbagProviderRouteDefaults.ProviderCode, "UBAG", ubagModels));
            var models = claudeModels.Concat(ubagModels);

            // Z.AI group for both roles. Offered only while that row is active and credentialed, so the
            // picker never advertises a model the admin has not actually set up. Free-to-call ids are
            // included; the label in the picker says which they are.
            var zaiRow = await providerRegistry.FindByCodeAsync(ZaiProviderDefaults.ProviderCode, ct);
            if (zaiRow?.IsActive == true && !string.IsNullOrWhiteSpace(zaiRow.ApiKeyHint))
            {
                var zaiAllowed = new HashSet<string>(
                    (zaiRow.AllowedModelsCsv ?? string.Empty)
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    StringComparer.OrdinalIgnoreCase);
                var zaiModels = AssistantModelCatalog.ZaiModels
                    .Where(m => !isLearner || AssistantModelCatalog.IsLearnerSelectable(m))
                    .Where(m => zaiAllowed.Count == 0 || zaiAllowed.Contains(m))
                    .Where(m => isLearner || AssistantModelCatalog.IsStaffSamiModel(m))
                    .Where(m => IsOfferableAssistantModel(
                        probeMap.TryGetValue(m, out var staffCap) ? staffCap : null))
                    .ToArray();
                if (zaiModels.Length > 0)
                {
                    groups.Add(new
                    {
                        provider = ZaiProviderDefaults.ProviderCode,
                        label = AssistantModelCatalog.ProviderLabelFor(ZaiProviderDefaults.ProviderCode),
                        models = zaiModels,
                    });
                    models = models.Concat(zaiModels);
                }
            }

            // OpenCode Go (owner directive 12 Oct 2026): offered to STAFF (admin and tutor; the candidate
            // branch returned above), from the subscription row, and only while that row is active, keyed
            // and on the Go endpoint. Ids are qualified (`opencode|<model>`) because several GLM ids also
            // exist on Z.AI, which serves the bare id.
            if (!isLearner)
            {
                var openCode = await GetOpenCodeReadinessAsync(providerRegistry, db, ct);
                if (openCode.Ready)
                {
                    var openCodeIds = openCode.Models.Select(m => AssistantModelCatalog.OpenCodeModelPrefix + m).ToArray();
                    groups.Add(GroupOf(OpenCodeProviderDefaults.ProviderCode, "OpenCode Go (subscription)", openCodeIds, openCode.Catalog));
                    models = models.Concat(openCodeIds);
                }
            }

            return Results.Ok(new { groups, models = models.ToArray() });
        }).RequireRateLimiting("PerUser");

        group.MapGet("/threads/{threadId}/messages", async (
            string threadId,
            [FromServices] IAiAssistantOrchestrator orchestrator,
            HttpContext ctx,
            [FromQuery] int skip = 0,
            [FromQuery] int take = 200,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            // Newest `take` rows, oldest first; `skip` counts back from the newest.
            var messages = await orchestrator.GetMessagesAsync(threadId, userId, skip, take, ct);
            return Results.Ok(messages);
        }).RequireRateLimiting("PerUser");

        // Recovery state for a reconnecting client: is a turn still running on the server, is the
        // learner's last message unanswered, how many documents are attached. A turn runs on the
        // server independently of the socket, so "running" is true across a dropped connection.
        group.MapGet("/threads/{threadId}/state", async (
            string threadId,
            [FromServices] IAiAssistantOrchestrator orchestrator,
            HttpContext ctx,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            var state = await orchestrator.GetThreadStateAsync(threadId, userId, ct);
            return state is null ? Results.NotFound() : Results.Ok(state);
        }).RequireRateLimiting("PerUser");

        // Attach a PDF to the conversation. Read on the server so the outcome is typed
        // (encrypted / corrupt / scanned / too large) instead of a browser-side "could not
        // be read", and so the text survives for the follow-up questions.
        group.MapPost("/threads/{threadId}/documents", async (
            string threadId,
            IFormFile file,
            [FromServices] IAssistantDocumentService documents,
            [FromServices] ICompanionAccessResolver access,
            HttpContext ctx,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            if (file is null || file.Length == 0)
                return new ApiErrorResult(400, "pdf_empty", "That file is empty. Please choose a PDF that has content.");
            if (file.Length > AssistantDocumentService.MaxPdfBytes)
                return new ApiErrorResult(413, "pdf_too_large", "That PDF is larger than 20 MB. Please upload a smaller file or split it into parts.");

            // Same entitlement decision as the chat turn: a learner who may not chat to Sami may
            // not park documents on a conversation either. An unreadable gate does not block (the
            // turn gate applies the same fail-open rule), staff are exempt.
            if (string.Equals(GetUserRole(ctx.User), ApplicationUserRoles.Learner, StringComparison.OrdinalIgnoreCase))
            {
                CompanionAccessDecision? decision = null;
                try { decision = await access.ResolveAsync(userId, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { decision = null; }

                if (decision is { CanChat: false })
                    return new ApiErrorResult(403, "COMPANION_ACCESS_DENIED", "Sami is not available on your account right now.");

                // The Free Sami Trial is text only (D-016): PDFs are a Full Sami feature.
                if (decision is { FreeTrial.TextOnly: true })
                    return new ApiErrorResult(403, "FREE_TRIAL_TEXT_ONLY", OetLearner.Api.Hubs.AiAssistantHub.FreeTrialTextOnlyMessage);
            }

            await using var buffer = new MemoryStream((int)file.Length);
            await file.CopyToAsync(buffer, ct);

            var result = await documents.AddPdfAsync(threadId, userId, file.FileName, buffer.ToArray(), ct);
            if (!result.Ok)
                return new ApiErrorResult(result.StatusCode, result.ErrorCode ?? "pdf_error", result.ErrorMessage ?? "That PDF could not be read.");

            return Results.Created(
                $"/v1/ai-assistant/threads/{threadId}/documents/{result.Document!.Id}", result.Document);
        }).RequireRateLimiting("PerUserWrite").DisableAntiforgery();

        group.MapDelete("/threads/{threadId}/documents/{documentId}", async (
            string threadId,
            string documentId,
            [FromServices] IAssistantDocumentService documents,
            HttpContext ctx,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            var removed = await documents.RemoveAsync(threadId, userId, documentId, ct);
            return removed ? Results.NoContent() : Results.NotFound();
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/threads/{threadId}", async (
            string threadId,
            [FromServices] IAiAssistantOrchestrator orchestrator,
            HttpContext ctx,
            CancellationToken ct = default) =>
        {
            var userId = ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrWhiteSpace(userId)) return Results.Unauthorized();

            var success = await orchestrator.ArchiveThreadAsync(threadId, userId, ct);
            return success ? Results.NoContent() : Results.NotFound();
        // Archiving is database-only CRUD, not an AI request. Repeated deletes
        // must not consume the group's six-per-minute model-call budget.
        }).RequireRateLimiting("PerUserWrite");

        // Admin endpoints for thread monitoring
        var adminGroup = app.MapGroup("/v1/admin/ai-assistant")
            .RequireAuthorization("AdminAiConfig")
            .WithTags("AI Assistant Admin");

        // Paged envelope + display fields matching the admin threads console
        // (its only consumer). It sends page/pageSize/user/role/from/to and
        // reads items/totalCount, so a bare array left the page permanently
        // empty. skip/take are still accepted for direct/API callers.
        adminGroup.MapGet("/threads", async (
            [FromServices] LearnerDbContext db,
            [FromQuery] int? skip = null,
            [FromQuery] int? take = null,
            [FromQuery] int? page = null,
            [FromQuery] int? pageSize = null,
            [FromQuery] string? userId = null,
            [FromQuery] string? user = null,
            [FromQuery] string? role = null,
            [FromQuery] DateTimeOffset? from = null,
            [FromQuery] DateTimeOffset? to = null,
            CancellationToken ct = default) =>
        {
            var size = Math.Clamp(pageSize ?? take ?? 20, 1, 200);
            var pageNumber = Math.Max(page ?? 1, 1);
            var offset = skip ?? (pageNumber - 1) * size;

            var query = db.AiAssistantThreads.AsQueryable();
            var userFilter = string.IsNullOrWhiteSpace(userId) ? user : userId;
            if (!string.IsNullOrWhiteSpace(userFilter))
                query = query.Where(t => t.UserId == userFilter);
            if (!string.IsNullOrWhiteSpace(role))
                query = query.Where(t => t.Role == role);
            if (from is not null)
                query = query.Where(t => t.UpdatedAt >= from);
            if (to is not null)
                query = query.Where(t => t.UpdatedAt <= to);

            var totalCount = await query.CountAsync(ct);
            var threads = await query
                .OrderByDescending(t => t.UpdatedAt)
                .Skip(offset).Take(size)
                .Select(t => new
                {
                    t.Id, t.UserId, t.Role, t.Title,
                    t.IsArchived, t.CreatedAt, t.UpdatedAt,
                    MessageCount = db.AiAssistantMessages.Count(m => m.ThreadId == t.Id)
                })
                .ToListAsync(ct);

            var names = await ResolveUserDisplayAsync(db, threads.Select(t => t.UserId), ct);

            return Results.Ok(new
            {
                items = threads.Select(t => new
                {
                    id = t.Id,
                    userId = t.UserId,
                    userName = names.TryGetValue(t.UserId, out var display) ? display.Name : t.UserId,
                    userRole = t.Role,
                    title = t.Title,
                    messageCount = t.MessageCount,
                    createdAt = t.CreatedAt,
                    lastActiveAt = t.UpdatedAt,
                    status = t.IsArchived ? "archived" : "active",
                }),
                totalCount,
                page = pageNumber,
                pageSize = size,
            });
        });

        // Thread detail — the console links to it from every row; without it
        // the detail page could never load.
        adminGroup.MapGet("/threads/{threadId}", async (
            string threadId,
            [FromServices] LearnerDbContext db,
            CancellationToken ct = default) =>
        {
            var thread = await db.AiAssistantThreads.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == threadId, ct);
            if (thread is null) return Results.NotFound();

            var names = await ResolveUserDisplayAsync(db, [thread.UserId], ct);
            var display = names.TryGetValue(thread.UserId, out var found) ? found : (Name: thread.UserId, Email: string.Empty);

            return Results.Ok(new
            {
                id = thread.Id,
                userId = thread.UserId,
                userName = display.Name,
                userEmail = display.Email,
                userRole = thread.Role,
                title = thread.Title,
                status = thread.IsArchived ? "archived" : "active",
                createdAt = thread.CreatedAt,
                lastActiveAt = thread.UpdatedAt,
                messageCount = await db.AiAssistantMessages.CountAsync(m => m.ThreadId == threadId, ct),
            });
        });

        adminGroup.MapGet("/threads/{threadId}/messages", async (
            string threadId,
            [FromServices] LearnerDbContext db,
            [FromQuery] int skip = 0,
            [FromQuery] int take = 100,
            CancellationToken ct = default) =>
        {
            // A stored document row carries a whole PDF's page text; the console shows a one-line
            // marker instead, and its descriptor is not a tool-call list.
            var messages = await db.AiAssistantMessages
                .AsNoTracking()
                .Where(m => m.ThreadId == threadId)
                .OrderBy(m => m.CreatedAt)
                .Skip(skip).Take(take)
                .Select(m => new
                {
                    m.Id,
                    m.Role,
                    Content = m.Role == AssistantDocumentRows.Role
                        ? "[Uploaded document: " + m.ToolName + "]"
                        : m.Content,
                    ToolCallsJson = m.Role == AssistantDocumentRows.Role ? null : m.ToolCallsJson,
                    m.CreatedAt,
                })
                .ToListAsync(ct);

            // The console reads `{ items: [...] }`; a bare array rendered nothing.
            return Results.Ok(new
            {
                items = messages.Select(m => new
                {
                    id = m.Id,
                    role = m.Role,
                    content = m.Content ?? string.Empty,
                    createdAt = m.CreatedAt,
                    toolCalls = ParseToolCalls(m.ToolCallsJson),
                }),
            });
        });

        adminGroup.MapGet("/stats", async (
            [FromServices] LearnerDbContext db,
            CancellationToken ct = default) =>
        {
            var now = DateTimeOffset.UtcNow;
            var today = now.Date;
            var weekAgo = now.AddDays(-7);

            var totalThreads = await db.AiAssistantThreads.CountAsync(ct);
            var activeToday = await db.AiAssistantThreads
                .CountAsync(t => t.UpdatedAt >= today, ct);
            var totalMessages = await db.AiAssistantMessages.CountAsync(ct);
            var messagesToday = await db.AiAssistantMessages
                .CountAsync(m => m.CreatedAt >= today, ct);
            var uniqueUsersWeek = await db.AiAssistantThreads
                .Where(t => t.UpdatedAt >= weekAgo)
                .Select(t => t.UserId)
                .Distinct()
                .CountAsync(ct);

            return Results.Ok(new
            {
                totalThreads, activeToday, totalMessages,
                messagesToday, uniqueUsersWeek,
            });
        });

        // Admin thread deletion. Mirrors the learner-scoped delete above
        // (soft archive — messages are retained for audit) but deliberately
        // omits the ownership filter: admins may archive any user's thread.
        // Authorisation is still enforced by the "AdminAiConfig" policy on
        // adminGroup.
        adminGroup.MapDelete("/threads/{threadId}", async (
            string threadId,
            [FromServices] LearnerDbContext db,
            CancellationToken ct = default) =>
        {
            var thread = await db.AiAssistantThreads
                .FirstOrDefaultAsync(t => t.Id == threadId, ct);
            if (thread == null) return Results.NotFound();

            // Idempotent: archiving an already-archived thread is a no-op.
            if (!thread.IsArchived)
            {
                thread.IsArchived = true;
                thread.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);
            }

            return Results.NoContent();
        });

        // Engagement / cost / reliability analytics for the assistant.
        // Aggregated from real rows: AiAssistantThreads, AiAssistantMessages,
        // AiUsageRecords and AiToolInvocations (the latter two filtered to the
        // three ai_assistant.* feature codes so unrelated AI traffic — writing
        // grading, speaking, etc. — never pollutes these numbers).
        adminGroup.MapGet("/stats/analytics", async (
            [FromServices] LearnerDbContext db,
            [FromQuery] int days = 30,
            CancellationToken ct = default) =>
        {
            var windowDays = Math.Clamp(days, 1, 365);
            var now = DateTimeOffset.UtcNow;
            var firstDay = now.UtcDateTime.Date.AddDays(-(windowDays - 1));
            var windowStart = new DateTimeOffset(firstDay, TimeSpan.Zero);
            var weekAgo = now.AddDays(-7);

            // Bucket message timestamps in memory rather than relying on
            // provider-specific date-part translation for DateTimeOffset.
            var messageTimestamps = await db.AiAssistantMessages
                .AsNoTracking()
                .Where(m => m.CreatedAt >= windowStart)
                .Select(m => m.CreatedAt)
                .ToListAsync(ct);

            var countsByDay = messageTimestamps
                .GroupBy(ts => ts.UtcDateTime.Date)
                .ToDictionary(g => g.Key, g => g.Count());

            // Dense series: every day in the window, zero-filled, so the chart
            // renders a stable 30-bar axis instead of collapsing empty days.
            var messagesPerDay = Enumerable.Range(0, windowDays)
                .Select(offset =>
                {
                    var day = firstDay.AddDays(offset);
                    return new
                    {
                        date = day.ToString("yyyy-MM-dd"),
                        count = countsByDay.TryGetValue(day, out var c) ? c : 0,
                    };
                })
                .ToArray();

            var usageInWindow = db.AiUsageRecords
                .AsNoTracking()
                .Where(u => u.CreatedAt >= windowStart
                            && AssistantFeatureCodes.Contains(u.FeatureCode));

            var totalRequests = await usageInWindow.CountAsync(ct);
            var totalErrors = await usageInWindow
                .CountAsync(u => u.Outcome != AiCallOutcome.Success, ct);

            // Latency is only meaningful for calls that actually reached a
            // provider; refused/errored calls would drag the average to zero.
            var avgResponseTimeMs = await usageInWindow
                .Where(u => u.Outcome == AiCallOutcome.Success)
                .Select(u => (double?)u.LatencyMs)
                .AverageAsync(ct) ?? 0d;

            var tokenCostEstimate = await usageInWindow
                .Select(u => (decimal?)u.CostEstimateUsd)
                .SumAsync(ct) ?? 0m;

            var toolUsageRaw = await db.AiToolInvocations
                .AsNoTracking()
                .Where(i => i.CreatedAt >= windowStart
                            && AssistantFeatureCodes.Contains(i.FeatureCode))
                .GroupBy(i => i.ToolCode)
                .Select(g => new
                {
                    tool = g.Key,
                    callCount = g.Count(),
                    avgDurationMs = g.Average(x => x.LatencyMs),
                    errorCount = g.Count(x => x.Outcome != AiToolOutcome.Success),
                })
                .ToListAsync(ct);

            var toolUsage = toolUsageRaw
                .Select(t => new
                {
                    t.tool,
                    t.callCount,
                    avgDurationMs = (int)Math.Round(t.avgDurationMs),
                    t.errorCount,
                })
                .ToArray();

            // Engagement ratios are lifetime figures (the UI labels them
            // "Avg Threads per User" / "Avg Messages per Thread", not windowed).
            var totalThreads = await db.AiAssistantThreads.CountAsync(ct);
            var totalMessages = await db.AiAssistantMessages.CountAsync(ct);
            var totalUsers = await db.AiAssistantThreads
                .Select(t => t.UserId).Distinct().CountAsync(ct);
            var activeUsers7d = await db.AiAssistantThreads
                .Where(t => t.UpdatedAt >= weekAgo)
                .Select(t => t.UserId).Distinct().CountAsync(ct);

            return Results.Ok(new
            {
                messagesPerDay,
                avgResponseTimeMs = (int)Math.Round(avgResponseTimeMs),
                toolUsage,
                errorRate = totalRequests > 0 ? (double)totalErrors / totalRequests : 0d,
                totalErrors,
                totalRequests,
                tokenCostEstimate = (double)tokenCostEstimate,
                threadsPerUser = totalUsers > 0 ? (double)totalThreads / totalUsers : 0d,
                messagesPerThread = totalThreads > 0 ? (double)totalMessages / totalThreads : 0d,
                activeUsers7d,
                totalUsers,
            });
        });

        // Effective per-role assistant configuration, assembled from the
        // sources that actually drive runtime behaviour:
        //   model        → AiFeatureRoute.Model for the role's feature code
        //   enabledTools → active AiFeatureToolGrant rows for that feature code
        //   maxIterations→ the DB-over-env runtime setting the ReAct loop reads
        //   systemPrompt → ISystemPromptProvider (compiled-in prompt text)
        //   maxTokensPerRequest → AiAssistantConfiguration.RoleDefaults
        // Fields with no backing store anywhere (maxTokensPerDay,
        // rateLimitPerMinute, rateLimitPerHour) are reported as 0 rather than
        // invented — see the POST handler below.
        adminGroup.MapGet("/config", async (
            [FromServices] LearnerDbContext db,
            [FromServices] ISystemPromptProvider systemPrompts,
            [FromServices] IRuntimeSettingsProvider settingsProvider,
            [FromServices] IAiProviderRegistry providerRegistry,
            CancellationToken ct = default) =>
        {
            var routes = await db.AiFeatureRoutes
                .AsNoTracking()
                .Where(r => AssistantFeatureCodes.Contains(r.FeatureCode))
                .ToListAsync(ct);

            var grants = await db.AiFeatureToolGrants
                .AsNoTracking()
                .Where(g => g.IsActive && AssistantFeatureCodes.Contains(g.FeatureCode))
                .Select(g => new { g.FeatureCode, g.ToolCode })
                .ToListAsync(ct);

            var catalogTools = await db.AiTools
                .AsNoTracking()
                .Where(t => t.IsActive)
                .Select(t => t.Code)
                .ToListAsync(ct);

            // The fallback model per audience (feature flag `sami_fallback:<role>`: enabled = on,
            // description = model id). Empty string = no fallback.
            var fallbackFlags = await db.FeatureFlags
                .AsNoTracking()
                .Where(f => f.Key.StartsWith("sami_fallback:"))
                .Select(f => new { f.Key, f.Enabled, f.Description })
                .ToListAsync(ct);

            var roles = AssistantRoles.Select(role =>
            {
                var featureCode = AssistantFeatureCodeForRole(role);
                var defaults = AiAssistantConfiguration.RoleDefaults[role];
                var routedModel = routes
                    .FirstOrDefault(r => r.FeatureCode == featureCode && r.IsActive)?.Model;

                return new
                {
                    role,
                    model = string.IsNullOrWhiteSpace(routedModel) ? defaults.DefaultModel : routedModel,
                    fallbackModel = fallbackFlags
                        .FirstOrDefault(f => f.Key == $"sami_fallback:{role}" && f.Enabled)?.Description ?? string.Empty,
                    systemPrompt = systemPrompts.GetSystemPrompt(role, "{userId}"),
                    enabledTools = grants
                        .Where(g => g.FeatureCode == featureCode)
                        .Select(g => g.ToolCode)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                        .ToArray(),
                    rateLimitPerMinute = 0,
                    rateLimitPerHour = 0,
                };
            }).ToArray();

            // Owner decision 8 (11 Oct 2026): the selector offers only OpenAI, Gemini, GLM-5.3-Flash and
            // Claude (admin / tutor roles). Whatever a role is routed to today is still included so the
            // <select> always contains the value it is asked to display. Claude is staff-only, so the
            // candidate (learner) role gets the same list without it.
            // Each role contributes only the model it is actually on (its route, else its built-in
            // default) - not every role's default, which used to leak a stray "glm-5" entry.
            var effectiveModels = AssistantRoles.Select(role =>
            {
                var code = AssistantFeatureCodeForRole(role);
                var routed = routes.FirstOrDefault(r => r.FeatureCode == code && r.IsActive)?.Model;
                return string.IsNullOrWhiteSpace(routed) ? AiAssistantConfiguration.RoleDefaults[role].DefaultModel : routed;
            });
            var routedModels = effectiveModels
                .Concat(fallbackFlags.Where(f => f.Enabled).Select(f => f.Description ?? string.Empty))
                .Where(m => !string.IsNullOrWhiteSpace(m))
                // The effort is a separate control (the picker selects by the part before "|effort="), so a
                // route saved with an effort must not list the same model a second time.
                .Select(m => m.Split("|effort=", 2, StringSplitOptions.None)[0].Trim());
            var curated = AssistantModelCatalog.StaffSamiNonClaudeModels
                .Concat(AssistantModelCatalog.ClaudeSubscriptionEnabledForStaff
                    ? AssistantModelCatalog.ClaudeApiModels
                    : Array.Empty<string>())
                .Concat(routedModels)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            // ONE list for every audience (owner directive 12 Oct 2026): what an admin can pick for the
            // admin assistant is what an admin can pick for the tutor and the candidate assistants, with
            // the same reasoning efforts. The only exception is Claude: it is the owner's Max subscription
            // and a candidate is never served by it. A route already saved on a model is always listed
            // (through routedModels) so the dropdown can show it.
            var openCodeStatus = await GetOpenCodeReadinessAsync(providerRegistry, db, ct);
            var openCodeIds = openCodeStatus.Ready
                ? openCodeStatus.Models.Select(m => AssistantModelCatalog.OpenCodeModelPrefix + m).ToArray()
                : Array.Empty<string>();
            var availableModels = curated.Concat(openCodeIds)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var expertAvailableModels = availableModels;
            var learnerFeatureCode = AssistantFeatureCodeForRole(ApplicationUserRoles.Learner);
            var learnerCurrent = new[]
            {
                routes.FirstOrDefault(r => r.FeatureCode == learnerFeatureCode && r.IsActive)?.Model,
                AiAssistantConfiguration.RoleDefaults[ApplicationUserRoles.Learner].DefaultModel,
            };
            var learnerAvailableModels = availableModels
                .Where(m => !AssistantModelCatalog.IsClaudeApiModel(m))
                .Concat(learnerCurrent.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m!.Split("|effort=", 2, StringSplitOptions.None)[0].Trim()))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var modelLabels = availableModels.ToDictionary(m => m, AssistantModelCatalog.SamiModelLabel, StringComparer.Ordinal);
            // Per model: what the live check observed the gateway ACCEPT (OpenCode Go), else what the
            // model family documents (Claude).
            var modelEfforts = availableModels
                .Select(m => (Id: m, Efforts: EffortsOf(m, openCodeStatus.Catalog)))
                .Where(x => x.Efforts.Length > 0)
                .ToDictionary(x => x.Id, x => x.Efforts, StringComparer.Ordinal);

            var availableTools = catalogTools
                .Concat(grants.Select(g => g.ToolCode))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return Results.Ok(new
            {
                roles,
                availableModels,
                expertAvailableModels,
                learnerAvailableModels,
                modelLabels,
                modelEfforts,
                availableTools,
                openCode = new
                {
                    ready = openCodeStatus.Ready,
                    endpoint = openCodeStatus.Endpoint,
                    message = openCodeStatus.Message,
                    modelCount = openCodeStatus.Models.Length,
                    verified = openCodeStatus.Verified,
                },
            });
        });

        // NOT IMPLEMENTED BY DESIGN.
        //
        // Six of the eight per-role fields the admin UI edits have no backing
        // store in this schema and cannot be added without an EF migration:
        //   maxTokensPerRequest, maxTokensPerDay, systemPrompt, maxIterations
        //   (per-role; only a single global column exists),
        //   rateLimitPerMinute, rateLimitPerHour.
        //
        // Returning 200 here would make the UI report "saved successfully"
        // while silently discarding token caps and rate limits — i.e. an admin
        // could believe they had capped spend or throttled abuse when they had
        // not. That failure mode is worse than an honest error, so this route
        // refuses until the storage exists. Wire it up in the same change that
        // adds the columns.
        // Persists only the two settings that have real storage: the per-role
        // model (AiFeatureRoute.Model) and tool access (AiFeatureToolGrant).
        // The remaining fields the editor renders — maxTokensPerRequest,
        // maxTokensPerDay, systemPrompt, per-role maxIterations, and the rate
        // limits — have no column in this schema, so they are reported back as
        // `ignoredFields` rather than silently dropped. Silently accepting a
        // spend cap or rate limit that is not stored would be worse than
        // refusing it.
        adminGroup.MapPost("/config", async (
            [FromBody] AssistantConfigSaveRequest request,
            HttpContext http,
            [FromServices] LearnerDbContext db,
            CancellationToken ct = default) =>
        {
            if (request?.Roles is null || request.Roles.Count == 0)
            {
                return new ApiErrorResult(400, "ai_assistant_roles_required", "At least one role configuration is required.");
            }

            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var now = DateTimeOffset.UtcNow;
            var applied = new List<string>();

            foreach (var roleConfig in request.Roles)
            {
                var role = (roleConfig.Role ?? string.Empty).Trim().ToLowerInvariant();
                if (!AssistantRoles.Contains(role))
                {
                    return new ApiErrorResult(400, "ai_assistant_role_unknown", $"Unknown assistant role '{roleConfig.Role}'.");
                }

                var featureCode = AssistantFeatureCodeForRole(role);

                // At most one row per feature code exists (unique index), active or not. GET shows only
                // an ACTIVE route's model, so `shownModel` mirrors that.
                var route = await db.AiFeatureRoutes
                    .FirstOrDefaultAsync(r => r.FeatureCode == featureCode, ct);
                var activeRouteModel = route is { IsActive: true } ? route.Model : null;
                var shownModel = string.IsNullOrWhiteSpace(activeRouteModel)
                    ? AiAssistantConfiguration.RoleDefaults[role].DefaultModel
                    : activeRouteModel;

                // The screen posts back the model GET showed. That value can be one the selector no
                // longer offers (a seeded route model, the built-in "glm-5" default, an older Claude
                // pick), and validating it here refused the WHOLE save, so even tool and fallback
                // changes were lost behind "Failed to save configuration". An unchanged model is not
                // a change and is never re-validated; a model the admin actually picks still is.
                if (!string.IsNullOrWhiteSpace(roleConfig.Model)
                    && !string.Equals(roleConfig.Model.Trim(), shownModel?.Trim(), StringComparison.Ordinal))
                {
                    // Same guardrail PATCH /threads/{threadId}/model already
                    // enforces: AssistantModelCatalog.cs's "two catalogs,
                    // never mixed" contract (Claude Anthropic ids vs UBAG
                    // browser ids) wasn't checked at this entry point, so an
                    // unrecognized model string could be persisted with no
                    // rejection, silently breaking the role's assistant.
                    //
                    // A BARE OpenCode id is a per-conversation pick only: the catalog's provider
                    // overrides the route's, so saving one here would make OpenCode the feature
                    // default with no route approval. The qualified OpenCode Go entry
                    // (`opencode|<model>`) is the selectable form, for every audience.
                    if (AssistantModelCatalog.IsServedByOpenCode(roleConfig.Model.Trim())
                        && !AssistantModelCatalog.IsOpenCodeGoModel(roleConfig.Model.Trim()))
                    {
                        return new ApiErrorResult(400, "ai_assistant_model_not_defaultable", $"OpenCode model '{roleConfig.Model.Trim()}' can only be chosen per conversation; it cannot be the default for role '{role}'. Use the OpenCode Go entry.");
                    }

                    if (string.Equals(role, ApplicationUserRoles.Learner, StringComparison.OrdinalIgnoreCase)
                        && AssistantModelCatalog.IsClaudeApiModel(roleConfig.Model.Trim()))
                    {
                        return new ApiErrorResult(400, "ai_assistant_model_role_not_allowed", "Claude is available to admins and tutors only, never to candidates.");
                    }

                    if (!AssistantModelCatalog.IsSelectable(roleConfig.Model.Trim()))
                    {
                        return new ApiErrorResult(400, "ai_assistant_model_unknown", $"Unknown assistant model '{roleConfig.Model}' for role '{role}'.");
                    }

                    var pickedModel = roleConfig.Model.Trim();
                    var pickedProvider = AssistantModelCatalog.ProviderCodeForModel(pickedModel);
                    if (route is null)
                    {
                        // No route row yet: the screen showed the built-in default, and dropping the pick
                        // quietly made "Save" look successful while nothing changed.
                        db.AiFeatureRoutes.Add(new AiFeatureRoute
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            FeatureCode = featureCode,
                            ProviderCode = pickedProvider ?? string.Empty,
                            Model = pickedModel,
                            IsActive = true,
                            CreatedAt = now,
                            UpdatedAt = now,
                            UpdatedByAdminId = adminId,
                        });
                        applied.Add($"{role}.model");
                    }
                    else if (!route.IsActive || !string.Equals(route.Model, pickedModel, StringComparison.Ordinal))
                    {
                        route.Model = pickedModel;
                        if (pickedProvider is not null) route.ProviderCode = pickedProvider;
                        route.IsActive = true;
                        route.UpdatedAt = now;
                        route.UpdatedByAdminId = adminId;
                        applied.Add($"{role}.model");
                    }
                }

                if (roleConfig.FallbackModel is not null)
                {
                    // "" clears the fallback; anything else must be a model the staff selector offers.
                    var fallback = roleConfig.FallbackModel.Trim();
                    if (fallback.Length > 0)
                    {
                        if (!AssistantModelCatalog.IsStaffSamiModel(fallback))
                        {
                            return new ApiErrorResult(400, "ai_assistant_model_unknown", $"Unknown fallback model '{roleConfig.FallbackModel}' for role '{role}'.");
                        }

                        if (string.Equals(role, ApplicationUserRoles.Learner, StringComparison.OrdinalIgnoreCase)
                            && AssistantModelCatalog.IsClaudeApiModel(fallback))
                        {
                            return new ApiErrorResult(400, "ai_assistant_model_role_not_allowed", "Claude is available to admins and tutors only, never to candidates.");
                        }

                    }

                    var flagKey = $"sami_fallback:{role}";
                    var flag = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == flagKey, ct);
                    var wasOn = flag is { Enabled: true } && !string.IsNullOrWhiteSpace(flag.Description);
                    var currentModel = wasOn ? flag!.Description!.Trim() : string.Empty;
                    if (!string.Equals(currentModel, fallback, StringComparison.Ordinal))
                    {
                        if (flag is null)
                        {
                            flag = new FeatureFlag
                            {
                                Id = $"ff-{Guid.NewGuid():N}",
                                Key = flagKey,
                                Name = $"Sami fallback model ({role})",
                                FlagType = FeatureFlagType.Operational,
                                RolloutPercentage = 100,
                                Owner = adminId,
                                CreatedAt = now,
                            };
                            db.FeatureFlags.Add(flag);
                        }

                        flag.Enabled = fallback.Length > 0;
                        flag.Description = fallback.Length > 0 ? fallback : null;
                        flag.UpdatedAt = now;
                        applied.Add($"{role}.fallbackModel");
                    }
                }

                if (roleConfig.EnabledTools is not null)
                {
                    var desired = roleConfig.EnabledTools
                        .Where(code => !string.IsNullOrWhiteSpace(code))
                        .Select(code => code.Trim())
                        .Where(code => !SafetyGuard.IsMutationTool(code))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    var existing = await db.AiFeatureToolGrants
                        .Where(g => g.FeatureCode == featureCode)
                        .ToListAsync(ct);

                    var changed = false;
                    foreach (var grant in existing)
                    {
                        var shouldBeActive = desired.Contains(grant.ToolCode);
                        if (grant.IsActive != shouldBeActive)
                        {
                            grant.IsActive = shouldBeActive;
                            grant.UpdatedAt = now;
                            grant.UpdatedByAdminId = adminId;
                            changed = true;
                        }
                        desired.Remove(grant.ToolCode);
                    }

                    foreach (var toolCode in desired)
                    {
                        db.AiFeatureToolGrants.Add(new AiFeatureToolGrant
                        {
                            Id = $"aftg-{Guid.NewGuid():N}",
                            FeatureCode = featureCode,
                            ToolCode = toolCode,
                            IsActive = true,
                            CreatedAt = now,
                            UpdatedAt = now,
                            UpdatedByAdminId = adminId,
                        });
                        changed = true;
                    }

                    if (changed)
                    {
                        applied.Add($"{role}.enabledTools");
                    }
                }
            }

            await db.SaveChangesAsync(ct);

            return Results.Ok(new
            {
                applied = applied.ToArray(),
                ignoredFields = UnstorableAssistantConfigFields,
                message = applied.Count == 0
                    ? "No changes to apply."
                    : $"Saved {applied.Count} change(s). System prompt and rate limits are not stored in this schema and were not applied.",
            });
        });

        // OpenCode Go live check (owner directive 12 Oct 2026, "test everything end to end"): on demand,
        // admin only, never CI and never a schedule (the same owner-confirmed in-app self-check pattern as
        // the Pipeline self-check and the provider capability probe). Start returns immediately; the
        // screen polls the GET for progress.
        adminGroup.MapPost("/opencode/live-check", async (
            [FromServices] IOpenCodeGoLiveCheck liveCheck,
            [FromServices] LearnerDbContext db,
            HttpContext http,
            [FromBody] OpenCodeLiveCheckRequest? request = null,
            CancellationToken ct = default) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            // Optional: check only these model ids (nothing else is re-measured). Ids are shape-checked;
            // the live gateway is what says whether the key can use one.
            var only = (request?.Models ?? [])
                .Select(m => m?.Trim() ?? string.Empty)
                .Where(OpenCodeGoCatalog.IsPlausibleModelId)
                .Distinct(StringComparer.Ordinal)
                .Take(6)
                .ToArray();
            if (request?.Models is { Length: > 0 } && only.Length == 0)
                return new ApiErrorResult(400, "opencode_model_invalid", "That is not a valid OpenCode model id.");
            var run = liveCheck.Start(adminId, only.Length > 0 ? only : null);
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = adminId,
                ActorName = http.User.FindFirstValue(ClaimTypes.Name) ?? adminId,
                Action = "OpenCodeGoLiveCheckStarted",
                ResourceType = "AiConfig",
                ResourceId = OpenCodeProviderDefaults.ProviderCode,
                Details = only.Length > 0 ? $"run={run.Id};models={string.Join(',', only)}" : $"run={run.Id}",
            });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { run = ToLiveCheckDto(run) });
        }).RequireRateLimiting("PerUserWrite");

        adminGroup.MapGet("/opencode/live-check", async (
            [FromServices] IOpenCodeGoLiveCheck liveCheck,
            [FromServices] LearnerDbContext db,
            CancellationToken ct = default) =>
        {
            var run = liveCheck.Latest();
            // A FINISHED one-model check shows the whole saved table (its own row is already saved in it)
            // rather than a table of just that model.
            if (run is not null && !(run.Partial && run.Status == "completed"))
                return Results.Ok(new { run = ToLiveCheckDto(run) });

            // No run in this process (a deploy replaced it): show the last SAVED results instead.
            var saved = await OpenCodeGoCatalog.SavedResultsAsync(db, ct);
            if (saved.Count == 0) return Results.Ok(new { run = (object?)null });
            var restored = new OpenCodeGoCheckRun
            {
                Id = run?.Id ?? "saved",
                AdminUserId = string.Empty,
                StartedAt = DateTimeOffset.UtcNow,
            };
            restored.SetTargets(saved.Count, "last saved results");
            foreach (var item in saved) restored.Add(item);
            restored.Complete();
            return Results.Ok(new { run = ToLiveCheckDto(restored) });
        });

        // Safety controls
        adminGroup.MapGet("/safety", async (
            [FromServices] LearnerDbContext db,
            CancellationToken ct = default) =>
        {
            // Return current safety settings from global policy
            var policy = await db.AiGlobalPolicies.FirstOrDefaultAsync(ct);
            return Results.Ok(new
            {
                killSwitchEnabled = policy?.KillSwitchEnabled ?? false,
                requireApprovalAlways = true, // Default until admin opts out
            });
        });
    }

    /// <summary>Roles the assistant exposes, in admin-UI display order.</summary>
    private static readonly string[] AssistantRoles = [ApplicationUserRoles.Admin, ApplicationUserRoles.Expert, ApplicationUserRoles.Learner];

    /// <summary>
    /// Fields the config editor renders that have no column in this schema.
    /// Returned to the caller on save so the UI can say plainly what was not
    /// persisted instead of implying a successful write.
    /// </summary>
    private static readonly string[] UnstorableAssistantConfigFields =
        ["systemPrompt", "rateLimitPerMinute", "rateLimitPerHour"];

    /// <summary>
    /// The three gateway feature codes that belong to the AI Assistant. Used to
    /// scope usage/tool telemetry so unrelated AI features are excluded.
    /// </summary>
    private static readonly string[] AssistantFeatureCodes =
    [
        AiFeatureCodes.AiAssistantAdmin,
        AiFeatureCodes.AiAssistantExpert,
        AiFeatureCodes.AiAssistantLearner,
    ];

    /// <summary>
    /// Mirrors <c>AiAssistantOrchestrator.GetFeatureCode</c> so config reads
    /// resolve the same route/grant rows the runtime loop resolves.
    /// </summary>
    /// <summary>
    /// Display name/email for thread owners. Threads belong to learners
    /// (<c>Users</c>) as well as experts/admins (<c>ApplicationUserAccounts</c>),
    /// so both are consulted and the id is used as a last resort.
    /// </summary>
    private static async Task<Dictionary<string, (string Name, string Email)>> ResolveUserDisplayAsync(
        LearnerDbContext db, IEnumerable<string> userIds, CancellationToken ct)
    {
        var ids = userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        var resolved = new Dictionary<string, (string Name, string Email)>(StringComparer.Ordinal);
        if (ids.Count == 0) return resolved;

        var learners = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.Email })
            .ToListAsync(ct);
        foreach (var learner in learners)
        {
            resolved[learner.Id] = (learner.DisplayName, learner.Email);
        }

        var missing = ids.Where(id => !resolved.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            var accounts = await db.ApplicationUserAccounts.AsNoTracking()
                .Where(a => missing.Contains(a.Id))
                .Select(a => new { a.Id, a.Email })
                .ToListAsync(ct);
            foreach (var account in accounts)
            {
                resolved[account.Id] = (account.Email, account.Email);
            }
        }

        return resolved;
    }

    /// <summary>
    /// Best-effort parse of OpenAI-format tool calls for the admin transcript.
    /// Returns null when absent or unparseable — the field is optional in the
    /// console, so a malformed row must not fail the whole request.
    /// </summary>
    private static object[]? ParseToolCalls(string? toolCallsJson)
    {
        if (string.IsNullOrWhiteSpace(toolCallsJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(toolCallsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;

            return document.RootElement.EnumerateArray().Select(element => (object)new
            {
                id = element.TryGetProperty("id", out var id) ? id.GetString() ?? string.Empty : string.Empty,
                name = element.TryGetProperty("function", out var fn) && fn.TryGetProperty("name", out var fnName)
                    ? fnName.GetString() ?? string.Empty
                    : element.TryGetProperty("name", out var direct) ? direct.GetString() ?? string.Empty : string.Empty,
                arguments = element.TryGetProperty("function", out var fn2) && fn2.TryGetProperty("arguments", out var args)
                    ? args.ToString()
                    : string.Empty,
            }).ToArray();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<Dictionary<string, AiProviderModelCapability>> LoadProbeMapAsync(
        LearnerDbContext db, string providerCode, CancellationToken ct)
    {
        var rows = await db.AiProviderModelCapabilities.AsNoTracking()
            .Where(c => c.ProviderCode == providerCode)
            .ToListAsync(ct);
        return rows.ToDictionary(c => c.Model, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Is this model safe to OFFER on an assistant surface, given what the live probe observed?
    ///
    /// <para>
    /// Two filters, deliberately. <b>Tools and streaming are required</b>: every assistant turn ships a
    /// toolset and the UI renders incremental tokens. <b>Vision is required because the surfaces
    /// ACCEPT image attachments</b> — measured against a real key on 2026-10-09, <c>glm-4.5-flash</c>
    /// returns <c>400</c> on an <c>image_url</c> part, because vision lives in the <c>v</c> variants
    /// (<c>glm-4.5v</c>, <c>glm-4.6v</c>), not in the plain Flash line. Offering it would 400 on every
    /// image turn; failover would rescue the turn, but the user would still eat the delay.
    /// </para>
    ///
    /// <para>
    /// <b>A model with no probe row is allowed through.</b> Requiring a probe would empty every picker
    /// until an admin pressed the button, which is worse than offering an unverified model that still
    /// fails over. Unknown means "not yet established", not "incapable" — deliberately the opposite of
    /// the FEATURE ROUTE gate, which fails closed on unprobed models, because a route is a standing
    /// owner decision whereas a picker entry is only a suggestion.
    /// </para>
    /// </summary>
    private static bool IsOfferableAssistantModel(AiProviderModelCapability? capability)
        => capability is null
           || (capability.SupportsTools && capability.SupportsStreaming && capability.SupportsVision);

    /// <summary>The OpenCode models usable right now: the row exists, is active, keyed and on a direct gateway URL.</summary>
    private static async Task<string[]> GetOpenCodeModelsAsync(IAiProviderRegistry providerRegistry, LearnerDbContext db, CancellationToken ct)
        => (await GetOpenCodeReadinessAsync(providerRegistry, db, ct)).Models;

    /// <summary>
    /// Whether OpenCode Go can serve the admin assistant, and if not, why in words an admin can act on.
    /// <c>Ready</c> needs the Go endpoint specifically (<c>/zen/go/v1</c>): the Zen endpoint bills per
    /// token and is not the subscription the owner asked for. An empty allow-list on the row means "no
    /// restriction", exactly as the registry enforces it.
    /// </summary>
    private sealed record OpenCodeReadiness(
        bool Ready, string[] Models, string? Endpoint, string? Message, IReadOnlyList<OpenCodeGoModel> Catalog, bool Verified);

    /// <summary>Efforts for a model id: observed by the live check for OpenCode Go, else the family's.</summary>
    private static string[] EffortsOf(string id, IReadOnlyList<OpenCodeGoModel>? live)
    {
        if (live is not null && AssistantModelCatalog.IsOpenCodeGoModel(id))
        {
            var native = AssistantModelCatalog.NativeOpenCodeModel(id);
            var hit = live.FirstOrDefault(m => string.Equals(m.Id, native, StringComparison.Ordinal));
            if (hit is not null) return hit.Efforts;
        }

        return AssistantModelCatalog.EffortsFor(id);
    }

    private static object ToLiveCheckDto(OpenCodeGoCheckRun run)
    {
        var results = run.Snapshot();
        return new
        {
            id = run.Id,
            status = run.Status,
            error = run.Error,
            startedAt = run.StartedAt,
            completedAt = run.CompletedAt,
            total = run.Total,
            done = results.Count,
            source = run.DiscoverySource,
            results = results.Select(r => new
            {
                model = r.Model,
                label = r.Label,
                free = r.Free,
                protocol = r.Protocol,
                status = r.Status,
                chatOk = r.ChatOk,
                chatLatencyMs = r.ChatLatencyMs,
                returnedReasoning = r.ReturnedReasoning,
                streamingOk = r.StreamingOk,
                toolsAccepted = r.ToolsAccepted,
                toolCalled = r.ToolCalled,
                visionOk = r.VisionOk,
                efforts = r.Efforts.Select(e => new
                {
                    effort = e.Effort,
                    accepted = e.Accepted,
                    completionTokens = e.CompletionTokens,
                    reasoningTokens = e.ReasoningTokens,
                    latencyMs = e.LatencyMs,
                    error = e.Error,
                }),
                endToEndOk = r.EndToEndOk,
                endToEndLatencyMs = r.EndToEndLatencyMs,
                endToEndError = r.EndToEndError,
                note = r.Note,
            }),
        };
    }

    private static async Task<OpenCodeReadiness> GetOpenCodeReadinessAsync(
        IAiProviderRegistry providerRegistry, LearnerDbContext db, CancellationToken ct)
    {
        var row = await providerRegistry.FindByCodeAsync(OpenCodeProviderDefaults.ProviderCode, ct);
        if (row is null)
            return new(false, [], null, "The OpenCode provider row does not exist yet. Open Admin > AI Providers and add OpenCode.", [], false);
        if (!row.IsActive)
            return new(false, [], null, "OpenCode is switched off. Open Admin > AI Providers > OpenCode and turn Active on.", [], false);
        if (row.Dialect != AiProviderDialect.OpenAiCompatible || !OpenCodeProviderDefaults.IsDirectGatewayBaseUrl(row.BaseUrl))
            return new(false, [], null, "OpenCode's Base URL must be https://opencode.ai/zen/go/v1 (the OpenCode Go endpoint). Fix it in Admin > AI Providers > OpenCode.", [], false);
        if (string.IsNullOrWhiteSpace(await providerRegistry.GetPlatformKeyAsync(row.Code, ct)))
            return new(false, [], null, "No API key is saved for OpenCode. Open Admin > AI Providers > OpenCode and paste your OpenCode Go API key (an API key, not OAuth).", [], false);

        var endpoint = Uri.TryCreate(row.BaseUrl, UriKind.Absolute, out var uri) && uri.AbsolutePath.TrimEnd('/') == "/zen/go/v1" ? "go" : "zen";
        var allowed = row.AllowedModelsCsv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        // The offered list: what the live check verified on this key (or, before it has run, the
        // built-in chat-completions list), narrowed by the row's allow-list when it has one.
        var (catalog, verified) = await OpenCodeGoCatalog.LoadAsync(db, ct);
        var offered = catalog
            .Where(m => allowed.Length == 0 || allowed.Contains(m.Id, StringComparer.Ordinal))
            .ToArray();
        var models = offered.Select(m => m.Id).ToArray();
        if (models.Length == 0)
            return new(false, [], endpoint,
                verified
                    ? "The live check found no OpenCode Go model that works through Sami. See its results below, fix the cause and run it again."
                    : "OpenCode's allowed-model list contains none of the Go models. Clear that list (empty means all) in Admin > AI Providers > OpenCode.",
                [], verified);
        if (endpoint != "go")
            return new(false, models, endpoint, "OpenCode is pointed at the pay-per-token Zen endpoint, not your Go subscription. Set its Base URL to https://opencode.ai/zen/go/v1.", offered, verified);
        return new(true, models, endpoint, null, offered, verified);
    }

    /// <summary>
    /// Is this provider actually able to serve that model right now — an active row, a usable key,
    /// and the model inside its declared allow-list?
    ///
    /// <para>
    /// Used when a learner or staff member pins a Z.AI model. Without it the picker would advertise
    /// models the provider cannot actually serve, and pinning one would leave the thread on a dead
    /// provider until it failed over — surfacing as a vague outage rather than "pick another".
    /// </para>
    ///
    /// <para>
    /// An EMPTY allow-list means "no restriction" (the documented meaning of that column), so it must
    /// never be read as "nothing is allowed".
    /// </para>
    /// </summary>
    private static async Task<bool> ProviderIsServingAsync(
        IAiProviderRegistry providerRegistry, string providerCode, string? model, CancellationToken ct,
        ILogger? logger = null)
    {
        var row = await providerRegistry.FindByCodeAsync(providerCode, ct);
        if (row is null)
        {
            logger?.LogWarning("Assistant model {Model}: provider '{Provider}' row is missing or inactive.", model, providerCode);
            return false;
        }
        if (string.IsNullOrWhiteSpace(await providerRegistry.GetPlatformKeyAsync(row.Code, ct)))
        {
            // The usual cause is a key that no longer unprotects (Data Protection key ring rotated),
            // not a missing key: EncryptedApiKey is present but Unprotect throws and the registry
            // returns null. Saying so here is what turns a silent "Failed to change model" into a
            // diagnosable one.
            logger?.LogWarning(
                "Assistant model {Model}: the stored key for '{Provider}' could not be read. "
                + "EncryptedApiKey present={Present}, length={Length} — a key that fails to unprotect "
                + "looks identical to a missing one here.",
                model, providerCode, !string.IsNullOrEmpty(row.EncryptedApiKey), row.EncryptedApiKey?.Length ?? 0);
            return false;
        }
        var allowed = (row.AllowedModelsCsv ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (allowed.Length > 0 && (model is null || !allowed.Contains(model, StringComparer.OrdinalIgnoreCase)))
        {
            logger?.LogWarning(
                "Assistant model {Model}: not in the allow-list for '{Provider}' ({AllowList}).",
                model, providerCode, row.AllowedModelsCsv);
            return false;
        }
        return true;
    }

    private static string AssistantFeatureCodeForRole(string role) => role switch
    {
        ApplicationUserRoles.Admin => AiFeatureCodes.AiAssistantAdmin,
        ApplicationUserRoles.Expert => AiFeatureCodes.AiAssistantExpert,
        _ => AiFeatureCodes.AiAssistantLearner,
    };

    /// <summary>Assistant role for a caller; shared by these endpoints and <c>AiAssistantHub</c>.</summary>
    internal static string GetUserRole(ClaimsPrincipal? user)
    {
        if (user?.IsInRole(ApplicationUserRoles.Admin) == true || user?.IsInRole("system_admin") == true) return ApplicationUserRoles.Admin;
        if (user?.IsInRole(ApplicationUserRoles.Expert) == true) return ApplicationUserRoles.Expert;
        return ApplicationUserRoles.Learner;
    }
}

public sealed record CreateAiThreadRequest(string? Title);

public sealed record RenameAiThreadRequest(string? Title);

/// <summary>F-010 — per-thread reply-language override: english, arabic, mixed, or empty to clear.</summary>
public sealed record SetAiThreadLanguageRequest(string? Language);
public sealed record SetAiThreadModelRequest(string? Model);

/// <summary>Body of POST /opencode/live-check. <c>Models</c> empty or absent = the full check.</summary>
public sealed record OpenCodeLiveCheckRequest(string[]? Models);

/// <summary>Per-role slice of the admin AI Assistant config editor.</summary>
public sealed record AssistantRoleConfigSave(
    string? Role,
    string? Model,
    List<string>? EnabledTools,
    string? FallbackModel = null);

/// <summary>Body of <c>POST /v1/admin/ai-assistant/config</c>.</summary>
public sealed record AssistantConfigSaveRequest(List<AssistantRoleConfigSave>? Roles);
