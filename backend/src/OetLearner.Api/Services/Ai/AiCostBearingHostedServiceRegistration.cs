using Microsoft.Extensions.DependencyInjection.Extensions;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.Playground;
using OetLearner.Api.Services.AiCommandCentre.Writing;
using OetLearner.Api.Services.AiManagement;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Listening;
using OetLearner.Api.Services.Reading;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.Writing;
using OetLearner.Api.Services.Writing.Crons;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Services.Ai;

/// <summary>
/// W4 — single registration point for cost-bearing AI hosted services so
/// API mode can drain them without hunting <c>Program.cs</c>, and tests can
/// assert the set without booting Kestrel.
///
/// <para>
/// <see cref="ContentTextExtractionWorker"/> sits here although PdfPig itself
/// is free: <c>AutoPdfTextExtractor</c> can fall through to a paid OCR tier, so
/// the worker belongs behind the same drain switch (<c>Ai:HostedWorkers:Enabled</c>,
/// default off for Production API slots, always on for the <c>ai-worker</c>).
/// The name of that switch is therefore a misnomer for this one member of the
/// set; setting it true on an API slot runs the extraction there again.
/// </para>
/// </summary>
public static class AiCostBearingHostedServiceRegistration
{
    public static readonly Type[] CostBearingWorkerTypes =
    [
        typeof(ListeningPartAAiScoringWorker),
        typeof(ListeningTtsJobWorker),
        typeof(SpeakingExamAutoAdvanceWorker),
        typeof(AiCreditRenewalWorker),
        typeof(AiAccountQuotaResetWorker),
        typeof(WritingDailyPlanCron),
        typeof(WritingReadinessCron),
        typeof(WritingBatchGradingCron),
        typeof(WritingAnalyticsAggregationCron),
        typeof(WritingTutorQueueAlertCron),
        typeof(WritingDraftCleanupCron),
        typeof(WritingContentAuditCron),
        typeof(WritingPaperProcessingCron),
        typeof(ContentTextExtractionWorker),
        typeof(ListeningScriptRepairWorker),
        typeof(ListeningAuthoredVariantRemarkWorker),
        typeof(ListeningScriptTranscriptionWorker),
        typeof(ListeningScriptMaintenanceWorker),
        typeof(ListeningScriptAudioAuditWorker),
        typeof(ReadingReasoningWorker),
        typeof(ReadingAuthoredVariantRemarkWorker),
        typeof(WritingCaseNoteReadingWorker),
        typeof(WritingReReviewWorker),
        typeof(AiccReviewWorker),
        typeof(AiccJobWorker),
        typeof(AiccWrAssessWorker),
        typeof(AiccPgBenchmarkWorker),
    ];

    public static void Add(
        IServiceCollection services,
        IConfiguration configuration,
        bool enableCostBearing,
        bool isWorker)
    {
        if (enableCostBearing)
        {
            // Registered always: the worker's loop reads the admin tunable listening.parta_ai_scoring_enabled
            // (default off) each cycle, so an admin can switch the paid Part A advisory marking on or off live.
            services.AddHostedService<ListeningPartAAiScoringWorker>();

            services.AddHostedService<ListeningTtsJobWorker>();
            services.AddHostedService<SpeakingExamAutoAdvanceWorker>();
            services.AddHostedService<AiCreditRenewalWorker>();
            services.AddHostedService<AiAccountQuotaResetWorker>();
            services.AddHostedService<WritingDailyPlanCron>();
            services.AddHostedService<WritingReadinessCron>();
            services.AddHostedService<WritingBatchGradingCron>();
            services.AddHostedService<WritingAnalyticsAggregationCron>();
            services.AddHostedService<WritingTutorQueueAlertCron>();
            services.AddHostedService<WritingDraftCleanupCron>();
            services.AddHostedService<WritingContentAuditCron>();
            services.AddHostedService<WritingPaperProcessingCron>();
            services.AddHostedService<ContentTextExtractionWorker>();
            // Listening post-submission remediation (owner spec 21 Oct 2026): script text repair (the OCR tier
            // is paid, so it sits behind the same switch) and the one-time re-mark of attempts that lost credit
            // for an accepted alternative. Both are idempotent and run in the ai-worker only.
            services.AddHostedService<ListeningScriptRepairWorker>();
            services.AddHostedService<ListeningAuthoredVariantRemarkWorker>();
            // Listening script recovery (owner brief 21 Oct 2026): a paper whose Audio Script was never supplied gets
            // its script transcribed from its own audio (Gemini, cross-read by Whisper). Paid, so ai-worker only.
            services.AddHostedService<ListeningScriptTranscriptionWorker>();
            // Exact audited corrections to supplied scripts, the per-part script PDFs and the integrity snapshot. The
            // worker is the only writer of script text besides the repair/transcription workers, so it runs in the ai-worker.
            services.AddHostedService<ListeningScriptMaintenanceWorker>();
            // Measures how closely each supplied script matches its own audio (Whisper reads, kept so none is paid for twice).
            services.AddHostedService<ListeningScriptAudioAuditWorker>();
            // Reading review (owner brief 21 Oct 2026): generates, validates and refreshes each question's stored
            // "Source Evidence & Reasoning". Paid provider calls, so ai-worker only.
            services.AddHostedService<ReadingReasoningWorker>();
            // One-time audited re-mark of Reading attempts that lost a mark for an authored accepted answer (owner decision 23 Oct 2026).
            services.AddHostedService<ReadingAuthoredVariantRemarkWorker>();
            // Reads scanned Writing case-note PDFs once with OCR so the answer guard can check them (owner decision 5 Nov 2026). Paid, so ai-worker only.
            services.AddHostedService<WritingCaseNoteReadingWorker>();
            services.AddHostedService<WritingReReviewWorker>();
            // AI Command Centre independent reviews (owner specification 12 Nov 2026): paid provider calls, so ai-worker only. Idle while
            // the tunable aicc.review.enabled is off (the shipped default).
            services.AddHostedService<AiccReviewWorker>();
            // AI Command Centre jobs (generation, simulation ...): requested by an admin, run here so long model calls never sit inside a web request.
            services.AddHostedService<AiccJobWorker>();
            // AI Command Centre Writing Factory letter tests (an administrator's pasted letter graded by the platform's own grader): paid
            // provider calls, so ai-worker only.
            services.AddHostedService<AiccWrAssessWorker>();
            // AI Command Centre cost benchmarks (owner quality audit brief, 1 Dec 2026, section 09): started by a Super Admin, paid runs, so ai-worker only.
            services.AddHostedService<AiccPgBenchmarkWorker>();
        }

        if (isWorker)
        {
            services.TryAddSingleton<IAiOperationLeaseClaimer, AiOperationLeaseClaimer>();
            services.TryAddSingleton<IAiLeasedOperationHandler, AiLeasedOperationHandler>();
            services.AddHostedService<AiOperationWorker>();
        }
    }
}
