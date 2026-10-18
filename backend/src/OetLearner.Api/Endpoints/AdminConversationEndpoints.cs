using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Conversation.Tts;

using static OetLearner.Api.Endpoints.AdminEndpoints;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin conversation templates, sessions and settings.
/// Moved verbatim out of AdminEndpoints.cs; routes, policies and handlers are unchanged.
/// </summary>
internal static class AdminConversationEndpoints
{
    internal static RouteGroupBuilder MapAdminConversation(this RouteGroupBuilder admin)
    {
        // ── Conversation Template Admin CRUD ────────────────

        admin.MapGet("/conversation/templates", async (AdminService service, CancellationToken ct,
            string? profession, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetConversationTemplatesAsync(profession, status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/conversation/templates/{templateId}", async (string templateId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetConversationTemplateDetailAsync(templateId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/conversation/templates", async (HttpContext http, AdminConversationTemplateCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateConversationTemplateAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/conversation/templates/{templateId}", async (string templateId, HttpContext http, AdminConversationTemplateUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateConversationTemplateAsync(http.AdminId(), http.AdminName(), templateId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/conversation/templates/{templateId}/archive", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveConversationTemplateAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/conversation/templates/{templateId}/force-delete", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeleteConversationTemplateAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        admin.MapPost("/conversation/templates/{templateId}/publish", async (string templateId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.PublishConversationTemplateAsync(http.AdminId(), http.AdminName(), templateId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/conversation/settings", async (
                OetLearner.Api.Services.Conversation.IConversationOptionsProvider provider,
                CancellationToken ct) =>
            {
                var merged = await provider.GetAsync(ct);
                // Mask secret material — admins should re-enter to change.
                return Results.Ok(new
                {
                    merged.Enabled,
                    merged.AsrProvider,
                    merged.TtsProvider,
                    merged.AzureSpeechRegion,
                    merged.AzureLocale,
                    merged.WhisperBaseUrl,
                    merged.WhisperModel,
                    merged.DeepgramModel,
                    merged.DeepgramLanguage,
                    merged.RealtimeSttEnabled,
                    merged.RealtimeAsrProvider,
                    merged.RealtimeSttAllowRealProvider,
                    merged.RealtimeSttRealProviderProductionAuthorized,
                    merged.RealtimeSttFallbackToBatch,
                    merged.RealtimeSttProviderConnectTimeoutSeconds,
                    merged.RealtimeSttMaxChunkBytes,
                    merged.RealtimeSttPartialMinIntervalMs,
                    merged.RealtimeSttTurnIdleTimeoutSeconds,
                    merged.RealtimeSttMaxConcurrentStreamsPerUser,
                    merged.RealtimeSttMaxAudioSecondsPerSession,
                    merged.RealtimeSttDailyAudioSecondsPerUser,
                    merged.RealtimeSttMonthlyBudgetCapUsd,
                    merged.RealtimeSttEstimatedCostUsdPerMinute,
                    merged.RealtimeSttProviderSessionTopology,
                    merged.RealtimeSttRegionId,
                    merged.RealtimeSttAssumeLearnersAdult,
                    merged.RealtimeSttAllowManagedLearnerRealProvider,
                    merged.RealtimeSttConsentVersion,
                    merged.RealtimeSttRollbackMode,
                    merged.RealtimeSttAllowedMimeTypes,
                    merged.ElevenLabsSttBaseUrl,
                    merged.ElevenLabsSttModel,
                    merged.ElevenLabsSttLanguage,
                    merged.ElevenLabsSttAudioFormat,
                    merged.ElevenLabsSttCommitStrategy,
                    merged.ElevenLabsSttKeytermsCsv,
                    merged.ElevenLabsSttEnableProviderLogging,
                    merged.ElevenLabsSttTokenTtlSeconds,
                    merged.ElevenLabsTtsBaseUrl,
                    merged.ElevenLabsDefaultVoiceId,
                    merged.ElevenLabsModel,
                    merged.ElevenLabsOutputFormat,
                    merged.ElevenLabsPronunciationDictionaryId,
                    merged.ElevenLabsPronunciationDictionaryVersionId,
                    merged.ElevenLabsStability,
                    merged.ElevenLabsSimilarityBoost,
                    merged.ElevenLabsStyle,
                    merged.ElevenLabsUseSpeakerBoost,
                    merged.MaxAudioBytes,
                    merged.AllowedMimeTypes,
                    merged.AudioRetentionDays,
                    merged.PrepDurationSeconds,
                    merged.MaxSessionDurationSeconds,
                    merged.MaxTurnDurationSeconds,
                    merged.EnabledTaskTypes,
                    merged.FreeTierSessionsLimit,
                    merged.FreeTierWindowDays,
                    merged.ReplyModel,
                    merged.EvaluationModel,
                    merged.ReplyTemperature,
                    merged.EvaluationTemperature,
                    // secret hints only
                    AzureSpeechKeyPresent = !string.IsNullOrEmpty(merged.AzureSpeechKey),
                    WhisperApiKeyPresent = !string.IsNullOrEmpty(merged.WhisperApiKey),
                    DeepgramApiKeyPresent = !string.IsNullOrEmpty(merged.DeepgramApiKey),
                    ElevenLabsSttApiKeyPresent = !string.IsNullOrEmpty(merged.ElevenLabsSttApiKey),
                    ElevenLabsApiKeyPresent = !string.IsNullOrEmpty(merged.ElevenLabsApiKey),
                });
            })
            .WithAdminRead("AdminAiConfig");

        admin.MapPut("/conversation/settings", async (
                HttpContext http,
                OetLearner.Api.Contracts.AdminConversationSettingsRequest request,
                OetLearner.Api.Data.LearnerDbContext db,
                OetLearner.Api.Services.Conversation.IConversationOptionsProvider provider,
                ILaunchReadinessService launchReadinessService,
                IOptions<ConversationOptions> baseConversationOptions,
                OetLearner.Api.Services.Rulebook.IAiProviderRegistry providerRegistry,
                IWebHostEnvironment environment,
                IConfiguration configuration,
                CancellationToken ct) =>
            {
                ValidateConversationSettingsRequest(request);
                var row = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                    .FirstOrDefaultAsync(db.ConversationSettings.Where(r => r.Id == "default"), ct);
                var now = DateTimeOffset.UtcNow;
                if (row is null)
                {
                    row = new OetLearner.Api.Domain.ConversationSettingsRow { Id = "default", UpdatedAt = now };
                    db.ConversationSettings.Add(row);
                }

                // Scalar overrides — null in request = leave stored value untouched.
                if (request.Enabled.HasValue) row.Enabled = request.Enabled;
                if (request.AsrProvider is not null) row.AsrProvider = request.AsrProvider;
                if (request.TtsProvider is not null) row.TtsProvider = request.TtsProvider;
                if (request.AzureSpeechRegion is not null) row.AzureSpeechRegion = request.AzureSpeechRegion;
                if (request.AzureLocale is not null) row.AzureLocale = request.AzureLocale;
                if (request.WhisperBaseUrl is not null) row.WhisperBaseUrl = request.WhisperBaseUrl;
                if (request.WhisperModel is not null) row.WhisperModel = request.WhisperModel;
                if (request.DeepgramModel is not null) row.DeepgramModel = request.DeepgramModel;
                if (request.DeepgramLanguage is not null) row.DeepgramLanguage = request.DeepgramLanguage;
                if (request.RealtimeSttEnabled.HasValue) row.RealtimeSttEnabled = request.RealtimeSttEnabled;
                if (request.RealtimeAsrProvider is not null) row.RealtimeAsrProvider = NormalizeRealtimeAsrProvider(request.RealtimeAsrProvider);
                if (request.RealtimeSttAllowRealProvider.HasValue) row.RealtimeSttAllowRealProvider = request.RealtimeSttAllowRealProvider;
                if (request.RealtimeSttRealProviderProductionAuthorized.HasValue) row.RealtimeSttRealProviderProductionAuthorized = request.RealtimeSttRealProviderProductionAuthorized;
                if (request.RealtimeSttFallbackToBatch.HasValue) row.RealtimeSttFallbackToBatch = request.RealtimeSttFallbackToBatch;
                if (request.RealtimeSttProviderConnectTimeoutSeconds.HasValue) row.RealtimeSttProviderConnectTimeoutSeconds = request.RealtimeSttProviderConnectTimeoutSeconds;
                if (request.RealtimeSttMaxChunkBytes.HasValue) row.RealtimeSttMaxChunkBytes = request.RealtimeSttMaxChunkBytes;
                if (request.RealtimeSttPartialMinIntervalMs.HasValue) row.RealtimeSttPartialMinIntervalMs = request.RealtimeSttPartialMinIntervalMs;
                if (request.RealtimeSttTurnIdleTimeoutSeconds.HasValue) row.RealtimeSttTurnIdleTimeoutSeconds = request.RealtimeSttTurnIdleTimeoutSeconds;
                if (request.RealtimeSttMaxConcurrentStreamsPerUser.HasValue) row.RealtimeSttMaxConcurrentStreamsPerUser = request.RealtimeSttMaxConcurrentStreamsPerUser;
                if (request.RealtimeSttMaxAudioSecondsPerSession.HasValue) row.RealtimeSttMaxAudioSecondsPerSession = request.RealtimeSttMaxAudioSecondsPerSession;
                if (request.RealtimeSttDailyAudioSecondsPerUser.HasValue) row.RealtimeSttDailyAudioSecondsPerUser = request.RealtimeSttDailyAudioSecondsPerUser;
                if (request.RealtimeSttMonthlyBudgetCapUsd.HasValue) row.RealtimeSttMonthlyBudgetCapUsd = request.RealtimeSttMonthlyBudgetCapUsd;
                if (request.RealtimeSttEstimatedCostUsdPerMinute.HasValue) row.RealtimeSttEstimatedCostUsdPerMinute = request.RealtimeSttEstimatedCostUsdPerMinute;
                if (request.RealtimeSttProviderSessionTopology is not null) row.RealtimeSttProviderSessionTopology = NormalizeRealtimeTopology(request.RealtimeSttProviderSessionTopology);
                if (request.RealtimeSttRegionId is not null) row.RealtimeSttRegionId = request.RealtimeSttRegionId;
                if (request.RealtimeSttAssumeLearnersAdult.HasValue) row.RealtimeSttAssumeLearnersAdult = request.RealtimeSttAssumeLearnersAdult;
                if (request.RealtimeSttAllowManagedLearnerRealProvider.HasValue) row.RealtimeSttAllowManagedLearnerRealProvider = request.RealtimeSttAllowManagedLearnerRealProvider;
                if (request.RealtimeSttConsentVersion is not null) row.RealtimeSttConsentVersion = request.RealtimeSttConsentVersion;
                if (request.RealtimeSttRollbackMode is not null) row.RealtimeSttRollbackMode = request.RealtimeSttRollbackMode;
                if (request.RealtimeSttAllowedMimeTypes is not null) row.RealtimeSttAllowedMimeTypesCsv = string.Join(",", request.RealtimeSttAllowedMimeTypes.Select(x => x.Trim()).Where(x => x.Length > 0));
                if (request.ElevenLabsSttBaseUrl is not null) row.ElevenLabsSttBaseUrl = request.ElevenLabsSttBaseUrl;
                if (request.ElevenLabsSttModel is not null) row.ElevenLabsSttModel = request.ElevenLabsSttModel;
                if (request.ElevenLabsSttLanguage is not null) row.ElevenLabsSttLanguage = request.ElevenLabsSttLanguage;
                if (request.ElevenLabsSttAudioFormat is not null) row.ElevenLabsSttAudioFormat = request.ElevenLabsSttAudioFormat;
                if (request.ElevenLabsSttCommitStrategy is not null) row.ElevenLabsSttCommitStrategy = request.ElevenLabsSttCommitStrategy;
                if (request.ElevenLabsSttKeytermsCsv is not null) row.ElevenLabsSttKeytermsCsv = request.ElevenLabsSttKeytermsCsv;
                if (request.ElevenLabsSttEnableProviderLogging.HasValue) row.ElevenLabsSttEnableProviderLogging = request.ElevenLabsSttEnableProviderLogging;
                if (request.ElevenLabsSttTokenTtlSeconds.HasValue) row.ElevenLabsSttTokenTtlSeconds = request.ElevenLabsSttTokenTtlSeconds;
                if (request.ElevenLabsTtsBaseUrl is not null) row.ElevenLabsTtsBaseUrl = ElevenLabsApiEndpoint.NormalizeBaseUrl(request.ElevenLabsTtsBaseUrl);
                if (request.ElevenLabsDefaultVoiceId is not null) row.ElevenLabsDefaultVoiceId = request.ElevenLabsDefaultVoiceId;
                if (request.ElevenLabsModel is not null) row.ElevenLabsModel = request.ElevenLabsModel;
                if (request.ElevenLabsOutputFormat is not null) row.ElevenLabsOutputFormat = NormalizeElevenLabsOutputFormat(request.ElevenLabsOutputFormat);
                if (request.ElevenLabsPronunciationDictionaryId is not null) row.ElevenLabsPronunciationDictionaryId = request.ElevenLabsPronunciationDictionaryId;
                if (request.ElevenLabsPronunciationDictionaryVersionId is not null) row.ElevenLabsPronunciationDictionaryVersionId = request.ElevenLabsPronunciationDictionaryVersionId;
                if (request.ElevenLabsStability.HasValue) row.ElevenLabsStability = request.ElevenLabsStability;
                if (request.ElevenLabsSimilarityBoost.HasValue) row.ElevenLabsSimilarityBoost = request.ElevenLabsSimilarityBoost;
                if (request.ElevenLabsStyle.HasValue) row.ElevenLabsStyle = request.ElevenLabsStyle;
                if (request.ElevenLabsUseSpeakerBoost.HasValue) row.ElevenLabsUseSpeakerBoost = request.ElevenLabsUseSpeakerBoost;
                if (request.MaxAudioBytes.HasValue) row.MaxAudioBytes = request.MaxAudioBytes;
                if (request.AudioRetentionDays.HasValue) row.AudioRetentionDays = request.AudioRetentionDays;
                if (request.PrepDurationSeconds.HasValue) row.PrepDurationSeconds = request.PrepDurationSeconds;
                if (request.MaxSessionDurationSeconds.HasValue) row.MaxSessionDurationSeconds = request.MaxSessionDurationSeconds;
                if (request.MaxTurnDurationSeconds.HasValue) row.MaxTurnDurationSeconds = request.MaxTurnDurationSeconds;
                if (request.EnabledTaskTypes is not null) row.EnabledTaskTypesCsv = string.Join(",", request.EnabledTaskTypes);
                if (request.FreeTierSessionsLimit.HasValue) row.FreeTierSessionsLimit = request.FreeTierSessionsLimit;
                if (request.FreeTierWindowDays.HasValue) row.FreeTierWindowDays = request.FreeTierWindowDays;
                if (request.ReplyModel is not null) row.ReplyModel = request.ReplyModel;
                if (request.EvaluationModel is not null) row.EvaluationModel = request.EvaluationModel;
                if (request.ReplyTemperature.HasValue) row.ReplyTemperature = request.ReplyTemperature;
                if (request.EvaluationTemperature.HasValue) row.EvaluationTemperature = request.EvaluationTemperature;

                // Secrets — encrypt on the way in. Empty string = clear; null = leave.
                var optsProvider = (OetLearner.Api.Services.Conversation.ConversationOptionsProvider)provider;
                if (request.AzureSpeechKey is not null) row.AzureSpeechKeyEncrypted = request.AzureSpeechKey.Length == 0 ? null : optsProvider.Protect(request.AzureSpeechKey);
                if (request.WhisperApiKey is not null) row.WhisperApiKeyEncrypted = request.WhisperApiKey.Length == 0 ? null : optsProvider.Protect(request.WhisperApiKey);
                if (request.DeepgramApiKey is not null) row.DeepgramApiKeyEncrypted = request.DeepgramApiKey.Length == 0 ? null : optsProvider.Protect(request.DeepgramApiKey);
                if (request.ElevenLabsSttApiKey is not null) row.ElevenLabsSttApiKeyEncrypted = request.ElevenLabsSttApiKey.Length == 0 ? null : optsProvider.Protect(request.ElevenLabsSttApiKey);
                if (request.ElevenLabsApiKey is not null) row.ElevenLabsApiKeyEncrypted = request.ElevenLabsApiKey.Length == 0 ? null : optsProvider.Protect(request.ElevenLabsApiKey);

                row.UpdatedAt = now;
                row.UpdatedByUserId = http.AdminId();
                row.UpdatedByUserName = http.AdminName();
                var effectiveAllowRealProvider = row.RealtimeSttAllowRealProvider ?? baseConversationOptions.Value.RealtimeSttAllowRealProvider;
                var effectiveProductionAuthorized = row.RealtimeSttRealProviderProductionAuthorized ?? baseConversationOptions.Value.RealtimeSttRealProviderProductionAuthorized;
                var effectiveRealtimeEnabled = row.RealtimeSttEnabled ?? baseConversationOptions.Value.RealtimeSttEnabled;
                var effectiveRealtimeProvider = NormalizeRealtimeAsrProvider(row.RealtimeAsrProvider ?? baseConversationOptions.Value.RealtimeAsrProvider);
                var allowProductionMocks = configuration.GetValue<bool>(ProductionProviderSafetyValidator.AllowMockProvidersKey);
                if (environment.IsProduction() && !allowProductionMocks && effectiveRealtimeEnabled && effectiveRealtimeProvider == "mock")
                {
                    throw ApiException.Validation(
                        "REALTIME_PRODUCTION_MOCK_FORBIDDEN",
                        "Production realtime STT cannot use the mock provider. Configure a real provider or disable realtime STT.");
                }

                if (effectiveAllowRealProvider || effectiveProductionAuthorized)
                {
                    if (RealtimeCriticalSettingsChanged(request))
                    {
                        throw ApiException.Validation(
                            "REALTIME_LAUNCH_READINESS_STALE",
                            "Disable realtime real-provider authorization before changing provider, model, region, spend, consent, topology, or audio-format settings; re-approve launch readiness after new evidence is attached.");
                    }

                    var effectiveBudgetCap = row.RealtimeSttMonthlyBudgetCapUsd ?? baseConversationOptions.Value.RealtimeSttMonthlyBudgetCapUsd;
                    var effectiveDailySeconds = row.RealtimeSttDailyAudioSecondsPerUser ?? baseConversationOptions.Value.RealtimeSttDailyAudioSecondsPerUser;
                    var effectiveCostPerMinute = row.RealtimeSttEstimatedCostUsdPerMinute ?? baseConversationOptions.Value.RealtimeSttEstimatedCostUsdPerMinute;
                    var effectiveTopology = NormalizeRealtimeTopology(row.RealtimeSttProviderSessionTopology ?? baseConversationOptions.Value.RealtimeSttProviderSessionTopology);
                    var effectiveRegion = row.RealtimeSttRegionId ?? baseConversationOptions.Value.RealtimeSttRegionId;
                    var effectiveAdultAssumption = row.RealtimeSttAssumeLearnersAdult ?? baseConversationOptions.Value.RealtimeSttAssumeLearnersAdult;
                    var effectiveManagedLearnerRealProvider = row.RealtimeSttAllowManagedLearnerRealProvider ?? baseConversationOptions.Value.RealtimeSttAllowManagedLearnerRealProvider;
                    // The runtime key is registry-first (ConversationOptionsProvider.ApplyRegistryVoiceOverridesAsync):
                    // an active, keyed "elevenlabs-stt" row on AI Providers counts as credentials here too.
                    var effectiveElevenLabsSttKeyPresent = row.ElevenLabsSttApiKeyEncrypted is not null
                                                           || !string.IsNullOrWhiteSpace(baseConversationOptions.Value.ElevenLabsSttApiKey)
                                                           || !string.IsNullOrEmpty(await providerRegistry.GetPlatformKeyAsync("elevenlabs-stt", ct));
                    if (effectiveBudgetCap <= 0 || effectiveDailySeconds <= 0 || effectiveCostPerMinute <= 0)
                    {
                        throw ApiException.Validation(
                            "REALTIME_SPEND_GATES_REQUIRED",
                            "Realtime STT real-provider authorization requires positive monthly budget, daily seconds, and estimated cost-per-minute controls.");
                    }

                    if (effectiveRealtimeProvider is not ("elevenlabs" or "elevenlabs-stt" or "elevenlabs-scribe")
                        || !effectiveElevenLabsSttKeyPresent
                        || !effectiveAdultAssumption
                        || effectiveManagedLearnerRealProvider
                        || string.IsNullOrWhiteSpace(effectiveRegion)
                        || !IsApprovedRealtimeTopology(effectiveTopology))
                    {
                        throw ApiException.Validation(
                            "REALTIME_REAL_PROVIDER_GATES_REQUIRED",
                            "Realtime STT real-provider authorization requires ElevenLabs STT credentials, adult-only learner assumption, managed-learner real-provider processing disabled, approved topology, and a region id.");
                    }

                    var readiness = await launchReadinessService.GetSettingsAsync(ct);
                    ValidateRealtimeLaunchReadiness(readiness);
                }
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ActorId = row.UpdatedByUserId ?? "system",
                    ActorName = row.UpdatedByUserName ?? "system",
                    Action = "ConversationSettingsUpdated",
                    ResourceType = "ConversationSettings",
                    ResourceId = row.Id,
                    Details = JsonSupport.Serialize(new
                    {
                        row.Enabled,
                        row.RealtimeSttEnabled,
                        row.RealtimeAsrProvider,
                        row.RealtimeSttAllowRealProvider,
                        row.RealtimeSttRealProviderProductionAuthorized,
                        row.RealtimeSttFallbackToBatch,
                        row.RealtimeSttProviderConnectTimeoutSeconds,
                        row.RealtimeSttMaxChunkBytes,
                        row.RealtimeSttMaxConcurrentStreamsPerUser,
                        row.RealtimeSttMaxAudioSecondsPerSession,
                        row.RealtimeSttDailyAudioSecondsPerUser,
                        row.RealtimeSttMonthlyBudgetCapUsd,
                        row.RealtimeSttEstimatedCostUsdPerMinute,
                        row.RealtimeSttProviderSessionTopology,
                        row.RealtimeSttRegionId,
                        row.RealtimeSttAssumeLearnersAdult,
                        row.RealtimeSttAllowManagedLearnerRealProvider,
                        row.RealtimeSttRollbackMode,
                        row.RealtimeSttAllowedMimeTypesCsv,
                        ElevenLabsSttApiKeyChanged = request.ElevenLabsSttApiKey is not null,
                    }),
                    OccurredAt = now,
                });
                await db.SaveChangesAsync(ct);
                provider.Invalidate();

                return Results.Ok(new { ok = true, updatedAt = now });
            })
            .WithAdminWrite("AdminAiConfig");

        // Admin sessions / evaluations operational viewer
        admin.MapGet("/conversation/sessions", async (
                OetLearner.Api.Data.LearnerDbContext db,
                string? userId, string? state, string? taskTypeCode, int? page, int? pageSize,
                CancellationToken ct) =>
            {
                var p = page is null or < 1 ? 1 : page.Value;
                var ps = pageSize is null or < 1 or > 100 ? 25 : pageSize.Value;
                var q = db.ConversationSessions.AsQueryable();
                if (!string.IsNullOrWhiteSpace(userId)) q = q.Where(s => s.UserId == userId);
                if (!string.IsNullOrWhiteSpace(state)) q = q.Where(s => s.State == state);
                if (!string.IsNullOrWhiteSpace(taskTypeCode)) q = q.Where(s => s.TaskTypeCode == taskTypeCode);
                var total = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(q, ct);
                var items = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    q.OrderByDescending(s => s.CreatedAt).Skip((p - 1) * ps).Take(ps), ct);
                return Results.Ok(new { total, page = p, pageSize = ps, items = items.Select(s => new
                {
                    s.Id, s.UserId, s.TaskTypeCode, s.Profession, s.State, s.TurnCount, s.DurationSeconds,
                    s.TemplateId, s.LastErrorCode, s.CreatedAt, s.StartedAt, s.CompletedAt,
                }) });
            })
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/conversation/sessions/{sessionId}", async (
                string sessionId,
                OetLearner.Api.Data.LearnerDbContext db,
                CancellationToken ct) =>
            {
                var session = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                    .FirstOrDefaultAsync(db.ConversationSessions.AsQueryable(), s => s.Id == sessionId, ct);
                if (session is null) return Results.NotFound();
                var turns = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    db.ConversationTurns.Where(t => t.SessionId == sessionId).OrderBy(t => t.TurnNumber), ct);
                var evaluation = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
                    .FirstOrDefaultAsync(db.ConversationEvaluations.AsQueryable(), e => e.SessionId == sessionId, ct);
                var annotations = evaluation is null
                    ? new List<OetLearner.Api.Domain.ConversationTurnAnnotation>()
                    : await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                        db.ConversationTurnAnnotations.Where(a => a.EvaluationId == evaluation.Id).OrderBy(a => a.TurnNumber), ct);
                return Results.Ok(new
                {
                    session = new
                    {
                        session.Id, session.UserId, session.TaskTypeCode, session.Profession, session.State,
                        session.TurnCount, session.DurationSeconds, session.TemplateId, session.LastErrorCode,
                        session.CreatedAt, session.StartedAt, session.CompletedAt, session.ScenarioJson,
                    },
                    turns = turns.Select(t => new
                    {
                        t.TurnNumber, t.Role, t.Content, t.AudioUrl, t.DurationMs,
                        t.TimestampMs, t.ConfidenceScore, t.AiFeatureCode, t.CreatedAt,
                    }),
                    evaluation = evaluation is null ? null : new
                    {
                        evaluation.Id, evaluation.OverallScaled, evaluation.OverallGrade, evaluation.Passed,
                        evaluation.CriteriaJson, evaluation.StrengthsJson, evaluation.ImprovementsJson,
                        evaluation.SuggestedPracticeJson, evaluation.AppliedRuleIdsJson,
                        evaluation.RulebookVersion, evaluation.Advisory, evaluation.CreatedAt,
                    },
                    annotations = annotations.Select(a => new
                    {
                        a.TurnNumber, a.Type, a.Category, a.RuleId, a.Evidence, a.Suggestion, a.CreatedAt,
                    }),
                });
            })
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/conversation/evaluations.csv", async (
                OetLearner.Api.Data.LearnerDbContext db,
                CancellationToken ct) =>
            {
                var evals = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    db.ConversationEvaluations.OrderByDescending(e => e.CreatedAt).Take(10000), ct);
                var csv = new System.Text.StringBuilder();
                csv.AppendLine("Id,SessionId,UserId,OverallScaled,OverallGrade,Passed,RulebookVersion,CreatedAt");
                foreach (var e in evals)
                    csv.AppendLine($"{e.Id},{e.SessionId},{e.UserId},{e.OverallScaled},{e.OverallGrade},{e.Passed},{e.RulebookVersion},{e.CreatedAt:O}");
                return Results.File(System.Text.Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", "conversation-evaluations.csv");
            })
            .WithAdminRead("AdminContentRead");

        // TTS voice preview — posts sample text to the currently-configured TTS
        // and returns the audio bytes so admins can hear the configured voice.
        admin.MapPost("/conversation/tts-preview", async (
                OetLearner.Api.Contracts.AdminConversationTtsPreviewRequest request,
                OetLearner.Api.Services.Conversation.Tts.IConversationTtsProviderSelector selector,
                CancellationToken ct) =>
            {
                var provider = await selector.TrySelectAsync(ct);
                if (provider is null) return new ApiErrorResult(400, "tts_disabled", "Text-to-speech is not configured.");
                var text = string.IsNullOrWhiteSpace(request.Text)
                    ? "Good morning. Thank you for coming in today. How can I help you?"
                    : request.Text;
                var voice = request.Voice ?? "";
                var locale = string.IsNullOrWhiteSpace(request.Locale) ? "en-GB" : request.Locale;
                var result = await provider.SynthesizeAsync(
                    new OetLearner.Api.Services.Conversation.Tts.ConversationTtsRequest(
                        text, voice, locale,
                        ModelVariant: request.ModelVariant,
                        Instructions: request.Instructions),
                    ct);
                if (result.Audio.Length == 0) return Results.NoContent();
                return Results.File(result.Audio, result.MimeType, "tts-preview.mp3");
            })
            .RequireRateLimiting("PerUserWrite")
            .WithAdminRead("AdminContentRead");

        return admin;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";

    private static string NormalizeRealtimeAsrProvider(string provider)
        => provider.Trim().ToLowerInvariant() switch
        {
            "mock" => "mock",
            "elevenlabs" or "elevenlabs-stt" or "elevenlabs-scribe" => "elevenlabs-stt",
            _ => throw ApiException.Validation("REALTIME_PROVIDER_UNSUPPORTED", "Realtime STT provider must be mock or elevenlabs-stt."),
        };

    private static string NormalizeRealtimeTopology(string topology)
        => topology.Trim().ToLowerInvariant() switch
        {
            "unconfigured" => "unconfigured",
            "single-instance" => "single-instance",
            "single-region-sticky" => "single-region-sticky",
            "distributed" => "distributed",
            _ => throw ApiException.Validation("REALTIME_TOPOLOGY", "Realtime STT provider topology must be unconfigured, single-instance, single-region-sticky, or distributed."),
        };

    private static string NormalizeElevenLabsOutputFormat(string outputFormat)
        => outputFormat.Trim().StartsWith("mp3_", StringComparison.OrdinalIgnoreCase)
            ? outputFormat.Trim()
            : "mp3_44100_128";

    private static void ValidateConversationSettingsRequest(AdminConversationSettingsRequest request)
    {
        if (request.RealtimeAsrProvider is not null)
        {
            _ = NormalizeRealtimeAsrProvider(request.RealtimeAsrProvider);
        }

        if (request.RealtimeSttProviderConnectTimeoutSeconds is < 1 or > 60)
        {
            throw ApiException.Validation("REALTIME_PROVIDER_CONNECT_TIMEOUT", "Realtime STT provider connect timeout must be between 1 and 60 seconds.");
        }

        if (request.RealtimeSttMaxChunkBytes is < 1024 or > OetLearner.Api.Services.Conversation.ConversationRealtimeTransportLimits.MaxBinaryChunkBytes)
        {
            throw ApiException.Validation("REALTIME_CHUNK_LIMIT", $"Realtime STT chunk size must be between 1024 and {OetLearner.Api.Services.Conversation.ConversationRealtimeTransportLimits.MaxBinaryChunkBytes} bytes.");
        }

        if (request.RealtimeSttPartialMinIntervalMs is < 100 or > 5000)
        {
            throw ApiException.Validation("REALTIME_PARTIAL_INTERVAL", "Realtime STT partial interval must be between 100 and 5000 ms.");
        }

        if (request.RealtimeSttTurnIdleTimeoutSeconds is < 2 or > 120)
        {
            throw ApiException.Validation("REALTIME_IDLE_TIMEOUT", "Realtime STT idle timeout must be between 2 and 120 seconds.");
        }

        if (request.RealtimeSttMaxConcurrentStreamsPerUser is not null && request.RealtimeSttMaxConcurrentStreamsPerUser != 1)
        {
            throw ApiException.Validation("REALTIME_CONCURRENCY", "Realtime STT currently supports exactly one active stream per user.");
        }

        if (request.RealtimeSttMaxAudioSecondsPerSession is < 5 or > 1800)
        {
            throw ApiException.Validation("REALTIME_SESSION_SECONDS", "Realtime STT audio seconds per session must be between 5 and 1800.");
        }

        if (request.RealtimeSttDailyAudioSecondsPerUser is < 60 or > 86400)
        {
            throw ApiException.Validation("REALTIME_DAILY_SECONDS", "Realtime STT daily audio seconds per user must be between 60 and 86400.");
        }

        if (request.RealtimeSttMonthlyBudgetCapUsd is < 1 or > 10000)
        {
            throw ApiException.Validation("REALTIME_BUDGET_CAP", "Realtime STT monthly budget cap must be between 1 and 10000 USD.");
        }

        if (request.RealtimeSttEstimatedCostUsdPerMinute is < 0.0001m or > 10m)
        {
            throw ApiException.Validation("REALTIME_COST_PER_MINUTE", "Realtime STT estimated cost per minute must be between 0.0001 and 10 USD.");
        }

        if (request.RealtimeSttProviderSessionTopology is not null)
        {
            _ = NormalizeRealtimeTopology(request.RealtimeSttProviderSessionTopology);
        }

        if (request.RealtimeSttRegionId is { Length: > 96 } || request.RealtimeSttRegionId is not null && string.IsNullOrWhiteSpace(request.RealtimeSttRegionId))
        {
            throw ApiException.Validation("REALTIME_REGION", "Realtime STT region id must be non-empty and at most 96 characters.");
        }

        if (request.RealtimeSttConsentVersion is { Length: > 96 } || request.RealtimeSttConsentVersion is not null && string.IsNullOrWhiteSpace(request.RealtimeSttConsentVersion))
        {
            throw ApiException.Validation("REALTIME_CONSENT_VERSION", "Realtime STT consent version must be non-empty and at most 96 characters.");
        }

        if (request.RealtimeSttRollbackMode is not null)
        {
            var rollbackMode = request.RealtimeSttRollbackMode.Trim();
            var allowed = new[] { "disable-conversation-audio", "disable-realtime-stt", "fallback-only" };
            if (!allowed.Contains(rollbackMode, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.Validation("REALTIME_ROLLBACK_MODE", "Realtime STT rollback mode must be disable-conversation-audio, disable-realtime-stt, or fallback-only.");
            }
        }

        if (request.RealtimeSttAllowedMimeTypes is { Length: 0 })
        {
            throw ApiException.Validation("REALTIME_MIME_TYPES", "Realtime STT allowed MIME types cannot be empty.");
        }

        if (request.RealtimeSttAllowedMimeTypes is not null)
        {
            foreach (var mime in request.RealtimeSttAllowedMimeTypes)
            {
                if (string.IsNullOrWhiteSpace(mime) || mime.Length > 96 || !mime.Contains('/', StringComparison.Ordinal))
                {
                    throw ApiException.Validation("REALTIME_MIME_TYPES", "Realtime STT MIME types must be non-empty media types such as audio/pcm.");
                }
            }
        }
    }

    private static void ValidateRealtimeLaunchReadiness(AdminLaunchReadinessSettingsResponse readiness)
    {
        if (!IsLaunchApproved(readiness.RealtimeLegalApprovalStatus)
            || !IsLaunchApproved(readiness.RealtimePrivacyApprovalStatus)
            || !IsLaunchApproved(readiness.RealtimeProtectedSmokeStatus)
            || !readiness.RealtimeSpendCapApproved
            || !readiness.RealtimeTopologyApproved
            || string.IsNullOrWhiteSpace(readiness.RealtimeEvidenceUrl))
        {
            throw ApiException.Validation(
                "REALTIME_LAUNCH_READINESS_REQUIRED",
                "Realtime STT real-provider authorization requires approved legal, privacy, protected-smoke, spend-cap, topology, and evidence URL launch-readiness gates.");
        }
    }

    private static bool RealtimeCriticalSettingsChanged(AdminConversationSettingsRequest request)
        => request.RealtimeAsrProvider is not null
           || request.RealtimeSttMonthlyBudgetCapUsd.HasValue
           || request.RealtimeSttEstimatedCostUsdPerMinute.HasValue
           || request.RealtimeSttDailyAudioSecondsPerUser.HasValue
           || request.RealtimeSttMaxAudioSecondsPerSession.HasValue
           || request.MaxTurnDurationSeconds.HasValue
           || request.RealtimeSttProviderSessionTopology is not null
           || request.RealtimeSttRegionId is not null
           || request.RealtimeSttAssumeLearnersAdult.HasValue
           || request.RealtimeSttAllowManagedLearnerRealProvider.HasValue
           || request.RealtimeSttConsentVersion is not null
           || request.RealtimeSttAllowedMimeTypes is not null
           || request.ElevenLabsSttBaseUrl is not null
           || request.ElevenLabsSttModel is not null
           || request.ElevenLabsSttLanguage is not null
           || request.ElevenLabsSttAudioFormat is not null
           || request.ElevenLabsSttCommitStrategy is not null
           || request.ElevenLabsSttKeytermsCsv is not null
           || request.ElevenLabsSttEnableProviderLogging.HasValue
           || request.ElevenLabsSttTokenTtlSeconds.HasValue
           || request.ElevenLabsSttApiKey is not null;

    private static bool IsApprovedRealtimeTopology(string? value)
        => value is "single-instance" or "single-region-sticky" or "distributed";
}
