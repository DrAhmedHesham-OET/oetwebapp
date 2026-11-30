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
/// Admin module authoring: grammar (including AI draft), Writing options, vocabulary, pronunciation, and Speaking mock sets and calibration.
/// Moved verbatim out of AdminEndpoints.cs; routes, policies and handlers are unchanged.
/// </summary>
internal static class AdminModuleAuthoringEndpoints
{
    internal static RouteGroupBuilder MapAdminModuleAuthoring(this RouteGroupBuilder admin)
    {
        // ── Grammar Admin CRUD ────────────────────────

        admin.MapGet("/grammar/lessons", async (AdminService service, CancellationToken ct,
            string? profession, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetGrammarLessonsAsync(profession, status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/grammar/lessons/{lessonId}", async (string lessonId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetGrammarLessonDetailAsync(lessonId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/grammar/lessons", async (HttpContext http, AdminGrammarLessonCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateGrammarLessonAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/grammar/lessons/{lessonId}", async (string lessonId, HttpContext http, AdminGrammarLessonUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateGrammarLessonAsync(http.AdminId(), http.AdminName(), lessonId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/grammar/lessons/{lessonId}/archive", async (string lessonId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveGrammarLessonAsync(http.AdminId(), http.AdminName(), lessonId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/grammar/lessons/{lessonId}/force-delete", async (string lessonId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeleteGrammarLessonAsync(http.AdminId(), http.AdminName(), lessonId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Grammar Publish Gate + AI Draft (Grounded) ────────────────

        admin.MapGet("/grammar/lessons/{lessonId}/publish-gate",
            async (string lessonId,
                OetLearner.Api.Services.Grammar.IGrammarPublishGateService gate,
                CancellationToken ct)
            => Results.Ok(await gate.EvaluateAsync(lessonId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/grammar/lessons/{lessonId}/publish",
            async (string lessonId, HttpContext http,
                OetLearner.Api.Services.Grammar.IGrammarPublishGateService gate,
                CancellationToken ct)
            =>
            {
                var result = await gate.PublishAsync(lessonId, http.AdminId(), http.AdminName(), ct);
                return result.CanPublish
                    ? Results.Ok(new { published = true, status = "active", errors = Array.Empty<string>() })
                    : Results.Json(new { code = "grammar_lesson_publish_blocked", message = "Grammar lesson is not ready to publish.", published = false, errors = result.Errors }, statusCode: 422);
            })
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/grammar/lessons/{lessonId}/unpublish",
            async (string lessonId, HttpContext http,
                OetLearner.Api.Services.Grammar.IGrammarPublishGateService gate,
                CancellationToken ct)
            => Results.Ok(await gate.UnpublishAsync(lessonId, http.AdminId(), http.AdminName(), ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapGet("/grammar/lessons/{lessonId}/stats",
            async (string lessonId,
                OetLearner.Api.Services.Grammar.IGrammarPublishGateService gate,
                CancellationToken ct)
            => Results.Ok(await gate.GetStatsAsync(lessonId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/grammar/ai-draft",
            async (HttpContext http,
                AdminGrammarAiDraftRequest body,
                OetLearner.Api.Services.Grammar.IGrammarDraftService draft,
                CancellationToken ct) =>
            {
                if (body is null || string.IsNullOrWhiteSpace(body.Prompt))
                    return new ApiErrorResult(400, "ai_draft_prompt_required", "prompt is required");

                try
                {
                    var result = await draft.GenerateAsync(new OetLearner.Api.Services.Grammar.GrammarDraftRequest(
                        ExamTypeCode: OetLearner.Api.Services.Common.ExamCodes.NormalizeOrNull(body.ExamTypeCode) ?? OetLearner.Api.Services.Common.ExamCodes.DefaultCode,
                        TopicSlug: body.TopicSlug,
                        Prompt: body.Prompt,
                        Level: body.Level ?? "intermediate",
                        TargetExerciseCount: body.TargetExerciseCount ?? 6,
                        Profession: body.Profession),
                        adminId: http.AdminId(),
                        adminName: http.AdminName(),
                        authAccountId: http.User.FindFirst("aid")?.Value,
                        ct);
                    return Results.Ok(new
                    {
                        lessonId = result.LessonId,
                        title = result.Title,
                        contentBlockCount = result.ContentBlockCount,
                        exerciseCount = result.ExerciseCount,
                        rulebookVersion = result.RulebookVersion,
                        appliedRuleIds = result.AppliedRuleIds,
                        warning = result.Warning,
                    });
                }
                catch (OetLearner.Api.Services.AiManagement.AiQuotaDeniedException qex)
                {
                    return new ApiErrorResult(429, qex.ErrorCode, qex.Message);
                }
            })
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/writing/ai-draft",
            async (HttpContext http,
                AdminWritingAiDraftRequest body,
                OetLearner.Api.Services.Writing.IWritingDraftService draft,
                CancellationToken ct) =>
            {
                if (body is null || string.IsNullOrWhiteSpace(body.Prompt))
                    return new ApiErrorResult(400, "ai_draft_prompt_required", "prompt is required");

                try
                {
                    var result = await draft.GenerateAsync(new OetLearner.Api.Services.Writing.WritingDraftRequest(
                        Profession: body.Profession ?? "medicine",
                        LetterType: body.LetterType ?? "routine_referral",
                        RecipientSpecialty: body.RecipientSpecialty,
                        Prompt: body.Prompt,
                        Difficulty: body.Difficulty ?? "medium",
                        TargetCaseNoteCount: body.TargetCaseNoteCount ?? 12),
                        adminId: http.AdminId(),
                        adminName: http.AdminName(),
                        authAccountId: http.User.FindFirst("aid")?.Value,
                        ct);
                    return Results.Ok(new
                    {
                        contentId = result.ContentId,
                        title = result.Title,
                        caseNoteCount = result.CaseNoteCount,
                        modelLetterWordCount = result.ModelLetterWordCount,
                        rulebookVersion = result.RulebookVersion,
                        appliedRuleIds = result.AppliedRuleIds,
                        warning = result.Warning,
                    });
                }
                catch (OetLearner.Api.Services.AiManagement.AiQuotaDeniedException qex)
                {
                    return new ApiErrorResult(429, qex.ErrorCode, qex.Message);
                }
            })
            .WithAdminWrite("AdminContentWrite");

        // ── Writing Options (kill-switch + entitlement) ────────────────

        admin.MapGet("/writing/options",
            async (OetLearner.Api.Services.Writing.IWritingOptionsProvider provider,
                CancellationToken ct) =>
            {
                var opts = await provider.GetAsync(ct);
                return Results.Ok(new
                {
                    aiGradingEnabled = opts.AiGradingEnabled,
                    aiCoachEnabled = opts.AiCoachEnabled,
                    killSwitchReason = opts.KillSwitchReason,
                    freeTierEnabled = opts.FreeTierEnabled,
                    freeTierLimit = opts.FreeTierLimit,
                    freeTierWindowDays = opts.FreeTierWindowDays,
                    updatedAt = opts.UpdatedAt,
                    updatedByAdminId = opts.UpdatedByAdminId,
                });
            })
            .WithAdminRead("AdminAiConfig");

        admin.MapPut("/writing/options",
            async (HttpContext http,
                AdminWritingOptionsUpdateRequest body,
                OetLearner.Api.Services.Writing.IWritingOptionsProvider provider,
                CancellationToken ct) =>
            {
                var update = new OetLearner.Api.Domain.WritingOptions
                {
                    Id = "global",
                    AiGradingEnabled = body.AiGradingEnabled,
                    AiCoachEnabled = body.AiCoachEnabled,
                    KillSwitchReason = body.KillSwitchReason,
                    FreeTierEnabled = body.FreeTierEnabled,
                    FreeTierLimit = body.FreeTierLimit,
                    FreeTierWindowDays = body.FreeTierWindowDays,
                };
                var saved = await provider.UpdateAsync(update, http.AdminId(), ct);
                return Results.Ok(new
                {
                    aiGradingEnabled = saved.AiGradingEnabled,
                    aiCoachEnabled = saved.AiCoachEnabled,
                    killSwitchReason = saved.KillSwitchReason,
                    freeTierEnabled = saved.FreeTierEnabled,
                    freeTierLimit = saved.FreeTierLimit,
                    freeTierWindowDays = saved.FreeTierWindowDays,
                    updatedAt = saved.UpdatedAt,
                    updatedByAdminId = saved.UpdatedByAdminId,
                });
            })
            .WithAdminWrite("AdminAiConfig");

        // ── Vocabulary Admin CRUD ────────────────────────

        admin.MapGet("/vocabulary/items", async (AdminService service, CancellationToken ct,
            string? profession, string? category, string? status, string? search, int? page, int? pageSize, string? recallSet,
            string? wordList)
            => Results.Ok(await service.GetVocabularyItemsAsync(profession, category, status, search, page ?? 1, pageSize ?? 20, ct, recallSet, wordList)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/vocabulary/items/{itemId}", async (string itemId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetVocabularyItemDetailAsync(itemId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/items", async (HttpContext http, AdminVocabularyItemCreateRequestV2 request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateVocabularyItemAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/vocabulary/items/{itemId}", async (string itemId, HttpContext http, AdminVocabularyItemUpdateRequestV2 request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateVocabularyItemAsync(http.AdminId(), http.AdminName(), itemId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/items/bulk-delete", async (HttpContext http, AdminVocabularyBulkDeleteRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteVocabularyItemsBulkAsync(http.AdminId(), http.AdminName(), request, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/items/bulk-activate", async (HttpContext http, AdminVocabularyBulkIdsRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkActivateVocabularyAsync(http.AdminId(), http.AdminName(), request.ItemIds, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/items/bulk-archive", async (HttpContext http, AdminVocabularyBulkIdsRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkArchiveVocabularyAsync(http.AdminId(), http.AdminName(), request.ItemIds, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/items/bulk-draft", async (HttpContext http, AdminVocabularyBulkIdsRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.BulkDraftVocabularyAsync(http.AdminId(), http.AdminName(), request.ItemIds, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        // Set/clear the free-preview flag in bulk. Free-preview terms are the
        // only Recall Vocabulary Bank terms a non-subscribed learner can access.
        admin.MapPost("/vocabulary/items/bulk-free-preview", async (HttpContext http, AdminVocabularyBulkPreviewRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetVocabularyFreePreviewBulkAsync(http.AdminId(), http.AdminName(), request, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        // Add or remove words from the learner "Compound Words" list (Hyphenated Words is automatic).
        admin.MapPost("/vocabulary/items/bulk-compound", async (HttpContext http, AdminVocabularyBulkCompoundRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.SetVocabularyCompoundBulkAsync(http.AdminId(), http.AdminName(), request, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        // Selection-scoped audio generation. ForceRegenerate=false → only
        // absent/broken audio is generated (terms with Ready audio are skipped);
        // true → re-synthesise every found term (per-row "Regenerate audio").
        // DryRun=true returns the counts without enqueuing (cost preview).
        admin.MapPost("/vocabulary/items/audio/generate", async (HttpContext http, AdminVocabularyAudioGenerateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GenerateVocabularyAudioForItemsAsync(http.AdminId(), http.AdminName(), request, ct)))
            .RequireRateLimiting("PerUserWrite")
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/vocabulary/audio/progress", async (HttpContext http, AdminService service, CancellationToken ct) =>
            {
                // Never cache progress — a stale 304/cached body freezes the admin
                // panel at an old "N pending" value even after generation finishes.
                http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
                http.Response.Headers.Pragma = "no-cache";
                return Results.Ok(await service.GetVocabularyAudioProgressAsync(ct));
            })
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/audio/resume", async (AdminService service, CancellationToken ct)
            => Results.Ok(await service.ResumeVocabularyAudioAsync(ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapDelete("/vocabulary/items/{itemId}", async (string itemId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.DeleteVocabularyItemAsync(http.AdminId(), http.AdminName(), itemId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapGet("/vocabulary/categories", async (AdminService service, CancellationToken ct,
            string? examTypeCode, string? professionId)
            => Results.Ok(await service.GetVocabularyCategoriesAdminAsync(examTypeCode, professionId, ct)))
            .WithAdminRead("AdminContentRead");

        // Recall-set registry (year/source dimension) with admin-side counts
        // by status. Companion to /vocabulary/categories. See
        // backend/src/OetLearner.Api/Domain/RecallSetCodes.cs.
        admin.MapGet("/vocabulary/recall-sets", async (AdminService service, CancellationToken ct,
            string? examTypeCode, string? professionId)
            => Results.Ok(await service.GetRecallSetsAdminAsync(examTypeCode, professionId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/import/preview", async (HttpContext http, IFormFile file, AdminService service, CancellationToken ct,
                [FromQuery] string? importBatchId, [FromQuery] string? recallSetCode)
            => Results.Ok(await service.PreviewVocabularyImportAsync(file, importBatchId, recallSetCode, ct)))
            .RequireRateLimiting("PerUserWrite").DisableAntiforgery().WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/import", async (HttpContext http, IFormFile file, AdminService service, CancellationToken ct,
                [FromQuery] bool? dryRun, [FromQuery] string? importBatchId, [FromQuery] string? recallSetCode)
            => Results.Ok(await service.BulkImportVocabularyV2Async(http.AdminId(), http.AdminName(), file, dryRun ?? true, importBatchId, recallSetCode, ct)))
            .RequireRateLimiting("PerUserWrite").DisableAntiforgery().WithAdminRead("AdminContentWrite");

        // Phase 3 — backfill TTS audio for vocabulary terms missing audio.
        // `batchId` (optional) limits to terms imported under that batch;
        // omitted = platform-wide sweep capped at 5000 rows.
        admin.MapPost("/vocabulary/audio/backfill", async (AdminService service, CancellationToken ct,
                [FromQuery] string? batchId, [FromQuery] bool? missingOnly)
            => Results.Ok(await service.EnqueueVocabularyAudioBackfillAsync(batchId, ct)))
            .RequireRateLimiting("PerUserWrite").WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/import/batches/{importBatchId}/audio/cancel", async (string importBatchId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CancelVocabularyImportAudioBackfillAsync(importBatchId, ct)))
            .RequireRateLimiting("PerUserWrite").WithAdminWrite("AdminContentWrite");

        admin.MapGet("/vocabulary/import/batches/{importBatchId}", async (string importBatchId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetVocabularyImportBatchSummaryAsync(importBatchId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/vocabulary/import/batches/{importBatchId}/export", async (string importBatchId, AdminService service, CancellationToken ct) =>
            {
                var export = await service.ExportVocabularyImportBatchCsvAsync(importBatchId, ct);
                return Results.File(export.Bytes, "text/csv; charset=utf-8", export.FileName);
            })
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/import/batches/{importBatchId}/reconcile", async (string importBatchId, IFormFile file, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ReconcileVocabularyImportBatchAsync(importBatchId, file, ct)))
            .RequireRateLimiting("PerUserWrite").DisableAntiforgery().WithAdminRead("AdminContentRead");

        admin.MapPost("/vocabulary/import/batches/{importBatchId}/rollback", async (string importBatchId, HttpContext http, AdminVocabularyImportRollbackRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.RollbackVocabularyImportBatchAsync(http.AdminId(), http.AdminName(), importBatchId, request, ct)))
            .RequireRateLimiting("PerUserWrite").WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/ai/draft", async (HttpContext http, AdminVocabularyAiDraftRequest request,
            VocabularyDraftService draftSvc, CancellationToken ct) =>
        {
            try
            {
                var result = await draftSvc.GenerateAsync(request, http.AdminId(), http.AdminName(), null, ct);
                return Results.Ok(result);
            }
            catch (OetLearner.Api.Services.AiManagement.AiQuotaDeniedException qex)
            {
                return new ApiErrorResult(429, qex.ErrorCode, qex.Message);
            }
        })
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/vocabulary/ai/draft/accept", async (HttpContext http, AdminVocabularyAiDraftAcceptRequest request,
            VocabularyDraftService draftSvc, CancellationToken ct) =>
        {
            var created = await draftSvc.AcceptAsync(request, http.AdminId(), http.AdminName(), ct);
            return Results.Ok(new { createdIds = created, count = created.Count });
        })
            .WithAdminWrite("AdminContentWrite");

        // ── Pronunciation Drill Admin CRUD ──────────────────

        admin.MapGet("/pronunciation/drills", async (AdminService service, CancellationToken ct,
            string? profession, string? difficulty, string? status, string? search, int? page, int? pageSize)
            => Results.Ok(await service.GetPronunciationDrillsAsync(profession, difficulty, status, search, page ?? 1, pageSize ?? 20, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/pronunciation/drills/{drillId}", async (string drillId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetPronunciationDrillDetailAsync(drillId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/pronunciation/drills", async (HttpContext http, AdminPronunciationDrillCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreatePronunciationDrillAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/pronunciation/drills/{drillId}", async (string drillId, HttpContext http, AdminPronunciationDrillUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdatePronunciationDrillAsync(http.AdminId(), http.AdminName(), drillId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/pronunciation/drills/{drillId}/archive", async (string drillId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchivePronunciationDrillAsync(http.AdminId(), http.AdminName(), drillId, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/pronunciation/drills/{drillId}/force-delete", async (string drillId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeletePronunciationDrillAsync(http.AdminId(), http.AdminName(), drillId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // AI-assisted draft of a pronunciation drill. Routes through the
        // grounded gateway (Kind=Pronunciation, Task=GeneratePronunciationDrill,
        // FeatureCode=admin.pronunciation_draft). Platform-only by policy.
        admin.MapPost("/pronunciation/drills/ai-draft", async (
            HttpContext http,
            AdminPronunciationDrillAiDraftRequest request,
            OetLearner.Api.Services.Pronunciation.IPronunciationAdminDraftService draftService,
            CancellationToken ct)
            => Results.Ok(await draftService.GenerateDraftAsync(request, http.AdminId(), ct)))
            .WithAdminWrite("AdminContentWrite");

        // ── Speaking mock sets (Wave 3 of docs/SPEAKING-MODULE-PLAN.md) ──
        // Curatorial pairing of two speaking role-plays. Permissions reuse
        // the existing AdminContent* grants — mock sets are a thin
        // composition over content the AdminContent permission already
        // governs.
        admin.MapGet("/speaking/mock-sets", async (AdminService service, CancellationToken ct,
            string? status, string? professionId)
            => Results.Ok(await service.ListSpeakingMockSetsAsync(status, professionId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/speaking/mock-sets/{mockSetId}", async (string mockSetId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSpeakingMockSetAsync(mockSetId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/speaking/mock-sets", async (HttpContext http, AdminSpeakingMockSetCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateSpeakingMockSetAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/speaking/mock-sets/{mockSetId}", async (string mockSetId, HttpContext http, AdminSpeakingMockSetUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateSpeakingMockSetAsync(http.AdminId(), http.AdminName(), mockSetId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/speaking/mock-sets/{mockSetId}/publish", async (string mockSetId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.PublishSpeakingMockSetAsync(http.AdminId(), http.AdminName(), mockSetId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/speaking/mock-sets/{mockSetId}/archive", async (string mockSetId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveSpeakingMockSetAsync(http.AdminId(), http.AdminName(), mockSetId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/speaking/mock-sets/{mockSetId}/force-delete", async (string mockSetId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ForceDeleteSpeakingMockSetAsync(http.AdminId(), http.AdminName(), mockSetId, ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // ── Speaking calibration (Wave 4 of docs/SPEAKING-MODULE-PLAN.md) ──
        // Admin curates gold-marked recordings; tutors then submit their
        // own rubric for the same recording. Drift report aggregates the
        // per-tutor mean absolute error so admins can spot outliers.
        admin.MapGet("/speaking/calibration/samples", async (AdminService service, CancellationToken ct, string? status)
            => Results.Ok(await service.ListSpeakingCalibrationSamplesAsync(status, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapGet("/speaking/calibration/samples/{sampleId}", async (string sampleId, AdminService service, CancellationToken ct)
            => Results.Ok(await service.GetSpeakingCalibrationSampleAsync(sampleId, ct)))
            .WithAdminRead("AdminContentRead");

        admin.MapPost("/speaking/calibration/samples", async (HttpContext http, AdminSpeakingCalibrationSampleCreateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.CreateSpeakingCalibrationSampleAsync(http.AdminId(), http.AdminName(), request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPut("/speaking/calibration/samples/{sampleId}", async (string sampleId, HttpContext http, AdminSpeakingCalibrationSampleUpdateRequest request, AdminService service, CancellationToken ct)
            => Results.Ok(await service.UpdateSpeakingCalibrationSampleAsync(http.AdminId(), http.AdminName(), sampleId, request, ct)))
            .WithAdminWrite("AdminContentWrite");

        admin.MapPost("/speaking/calibration/samples/{sampleId}/publish", async (string sampleId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.PublishSpeakingCalibrationSampleAsync(http.AdminId(), http.AdminName(), sampleId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapPost("/speaking/calibration/samples/{sampleId}/archive", async (string sampleId, HttpContext http, AdminService service, CancellationToken ct)
            => Results.Ok(await service.ArchiveSpeakingCalibrationSampleAsync(http.AdminId(), http.AdminName(), sampleId, ct)))
            .WithAdminWrite("AdminContentPublish");

        admin.MapGet("/speaking/calibration/drift", async (AdminService service, CancellationToken ct, int? minSubmissions)
            => Results.Ok(await service.GetSpeakingCalibrationDriftAsync(minSubmissions ?? 1, ct)))
            .WithAdminRead("AdminContentRead");

        return admin;
    }

    private static string AdminId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
