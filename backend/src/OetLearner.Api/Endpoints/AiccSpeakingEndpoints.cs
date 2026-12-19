using System.Text.Json;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre;
using OetLearner.Api.Services.AiCommandCentre.Library;
using OetLearner.Api.Services.AiCommandCentre.Speaking;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Speaking Factory and Voice Studio of the AI Command Centre (owner specification v2.1, section 07). Mapped on the Command Centre's route group, so every
/// path starts with <c>/v1/admin/ai-command-centre</c>. Reads need <c>AdminAiccReview</c>; drafting, generating, testing and assigning an existing permitted
/// voice need <c>AdminAiccEdit</c>; preparing the platform card, adding or approving a voice licence or consent record need <c>AdminSystemAdmin</c> (publishing
/// itself is the Command Centre's own publish endpoint). The services enforce the same rules again. Nothing here changes a live runtime, and nothing returns a
/// hidden fact to a candidate: these are admin routes only.
/// </summary>
public static class AiccSpeakingEndpoints
{
    public sealed record ContentRequest(string? Profession, string ContentJson);
    public sealed record VariantRequest(JsonElement Patch, string? Title);
    public sealed record VariantJobRequest(string PersonaBrief, string? Title, string? BundleId);
    public sealed record AssignVoiceRequest(string PresetId);
    public sealed record LineRequest(string Line);
    public sealed record FinishRequest(bool Passed, string? Notes);
    public sealed record LiveStartRequest(string Sdp, string? Profile = null);
    public sealed record LiveFinishRequest(bool Passed, AiccSpLiveChecklist Checklist, int DurationSeconds, string? Notes, List<AiccSpLiveTurn>? Transcript = null,
        string? EndReason = null, int? FirstReplyMs = null);
    public sealed record ReplayRequest(string SourceTranscriptId, string VersionId);
    public sealed record VoiceIdRequest(string VoiceId);
    public sealed record PreviewRequest(string VoiceId, string Text);
    public sealed record ReasonRequest(string Reason);
    public sealed record StatusRequest(string Status, string Reason);
    public sealed record LibrarySelectionRequest(IReadOnlyList<AiccSpLibrarySelection>? Items);
    public sealed record LibraryPublishRequest(IReadOnlyList<AiccSpLibrarySelection>? Items, bool? Confirmed);

    private static object Audio(AiccSpPreviewAudio audio) => new
    {
        mimeType = audio.MimeType, durationMs = audio.DurationMs, provider = audio.Provider, model = audio.Model, audioBase64 = Convert.ToBase64String(audio.Audio),
    };

    public static RouteGroupBuilder MapAiccSpeaking(this RouteGroupBuilder g)
    {
        // Readiness and analysis
        g.MapGet("/speaking/readiness", async (IAiccSpScenarioService scenarios, CancellationToken ct)
                => Results.Ok(await scenarios.ReadinessAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/speaking/versions/{versionId}/analysis", async (string versionId, IAiccSpScenarioService scenarios, CancellationToken ct)
                => Results.Ok(await scenarios.AnalyseAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        // Exam-style PDFs: kind = candidate | interlocutor | persona | pack. Three separate outputs from one scenario: the candidate card, the role-player
        // card (kind interlocutor: setting, role, background and prompts only) and the CONFIDENTIAL internal persona (kind persona: the hidden facts with
        // their disclosure rules and the patient's behaviour). pack = the two cards. An approved scenario gives the clean file; a draft is refused unless
        // reviewCopy=true, which prints a watermarked DRAFT - NOT APPROVED copy for the owner's checking (owner brief 17 Nov 2026). Admin routes only.
        g.MapGet("/speaking/versions/{versionId}/pdf", async (string versionId, string? kind, bool? reviewCopy, HttpContext http, IAiccOetPdfService pdf, CancellationToken ct) =>
            {
                var file = await pdf.SpeakingAsync(versionId, kind ?? "candidate", reviewCopy ?? false, AiccActor.FromPrincipal(http.User), ct);
                return Results.File(file.Bytes, "application/pdf", file.FileName);
            })
            .WithAdminRead("AdminAiccReview");

        // Previews the paired cards, the coverage report and every validator issue for content that is being edited. Pure: stores nothing and calls no provider.
        g.MapPost("/speaking/preview", (ContentRequest body, IAiccSpScenarioService scenarios)
                => Results.Ok(scenarios.AnalyseContent(body.Profession, body.ContentJson ?? "")))
            .WithAdminWrite("AdminAiccReview");

        // Generation, batches and persona variants
        g.MapPost("/speaking/generate", async (AiccSpGenerateRequest body, HttpContext http, IAiccSpScenarioService scenarios, CancellationToken ct)
                => Results.Ok(new { items = await scenarios.QueueGenerationAsync(body, AiccActor.FromPrincipal(http.User), ct) }))
            .WithAdminWrite("AdminAiccEdit");

        // One click (owner brief 17 Nov 2026): the patient problem in plain words in, the card job(s) created AND asked to run. Refused with the exact reasons when the factory is not set up.
        g.MapPost("/speaking/generate-now", async (AiccSpGenerateRequest body, HttpContext http, IAiccSpScenarioService scenarios, CancellationToken ct)
                => Results.Ok(await scenarios.GenerateNowAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/speaking/versions/{versionId}/variants", async (string versionId, VariantRequest body, HttpContext http, IAiccSpVariantService variants, CancellationToken ct)
                => Results.Ok(await variants.CreateVariantAsync(versionId, body.Patch.GetRawText(), body.Title, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/speaking/versions/{versionId}/variants/generate", async (string versionId, VariantJobRequest body, HttpContext http, IAiccSpScenarioService scenarios, CancellationToken ct)
                => Results.Ok(await scenarios.QueueVariantJobAsync(versionId, body.PersonaBrief, body.Title, body.BundleId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/speaking/versions/{versionId}/variants", async (string versionId, IAiccSpVariantService variants, CancellationToken ct)
                => Results.Ok(new { items = await variants.ListVariantsAsync(versionId, ct) }))
            .WithAdminRead("AdminAiccReview");

        // Simulations (stored by the conversation QA role) and transcript replay (F21, stored simulations only)
        g.MapGet("/speaking/versions/{versionId}/simulations", async (string versionId, IAiccSpSimulationService simulations, CancellationToken ct)
                => Results.Ok(new { items = await simulations.ListTranscriptsAsync(versionId, ct) }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/speaking/transcripts/{docId}", async (string docId, IAiccSpSimulationService simulations, CancellationToken ct)
                => Results.Ok(await simulations.GetTranscriptAsync(docId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/speaking/replay", async (ReplayRequest body, HttpContext http, IAiccSpSimulationService simulations, CancellationToken ct)
                => Results.Ok(await simulations.ReplayAsync(body.SourceTranscriptId, body.VersionId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Test this card (text test; the real-audio live test is pending staging acceptance and owner approval)
        g.MapPost("/speaking/versions/{versionId}/card-tests", async (string versionId, HttpContext http, IAiccSpCardTestService tests, CancellationToken ct)
                => Results.Ok(await tests.StartAsync(versionId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Owner reviewed - ready for audio testing: a free, person-made mark on this exact version that only unlocks the two tests above (no model call).
        g.MapGet("/speaking/versions/{versionId}/owner-review", async (string versionId, IAiccSpOwnerReviewService svc, CancellationToken ct)
                => Results.Ok(await svc.GetAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/speaking/versions/{versionId}/owner-review", async (string versionId, HttpContext http, IAiccSpOwnerReviewService svc, CancellationToken ct)
                => Results.Ok(await svc.MarkAsync(versionId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // The two exam-style countdowns (the live test's preparation and speaking settings) travel with the list; the text test shows them for information only.
        g.MapGet("/speaking/versions/{versionId}/card-tests", async (string versionId, IAiccSpCardTestService tests, CancellationToken ct)
                => Results.Ok(new
                {
                    items = await tests.ListAsync(versionId, ct),
                    prepSeconds = Tunables.AiccSpLiveTestPrepSeconds.Value,
                    speakSeconds = Tunables.AiccSpLiveTestSpeakSeconds.Value,
                }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/speaking/card-tests/{testId}", async (string testId, IAiccSpCardTestService tests, CancellationToken ct)
                => Results.Ok(await tests.GetAsync(testId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/speaking/card-tests/{testId}/turn", async (string testId, LineRequest body, HttpContext http, IAiccSpCardTestService tests, CancellationToken ct)
                => Results.Ok(await tests.TurnAsync(testId, body.Line, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/speaking/card-tests/{testId}/finish", async (string testId, FinishRequest body, HttpContext http, IAiccSpCardTestService tests, CancellationToken ct)
                => Results.Ok(await tests.FinishAsync(testId, body.Passed, body.Notes, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Discard and restart: the unfinished test is marked abandoned (kept and audited, never a pass or a fail) so the next start creates a fresh one.
        g.MapPost("/speaking/card-tests/{testId}/abandon", async (string testId, HttpContext http, IAiccSpCardTestService tests, CancellationToken ct)
                => Results.Ok(await tests.AbandonAsync(testId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Test this card live: a real spoken conversation with the patient on the live voice provider (admin only, no candidate record or credit)
        g.MapPost("/speaking/versions/{versionId}/live-tests", async (string versionId, LiveStartRequest body, HttpContext http, IAiccSpLiveTestService live, CancellationToken ct)
                => Results.Ok(await live.StartAsync(versionId, body.Sdp, AiccActor.FromPrincipal(http.User), ct, body.Profile)))
            .WithAdminWrite("AdminAiccEdit");

        // The list also carries the two countdowns of the test screen (preparation, then speaking), both admin tunables.
        // Since 7 Dec 2026 it also carries the short/long audio check rules, so the screen states exactly what a pass needs.
        g.MapGet("/speaking/versions/{versionId}/live-tests", async (string versionId, IAiccSpLiveTestService live, IOptions<LiveVoiceOptions> liveVoice, CancellationToken ct)
                => Results.Ok(new
                {
                    items = await live.ListAsync(versionId, ct),
                    prepSeconds = Tunables.AiccSpLiveTestPrepSeconds.Value,
                    speakSeconds = Tunables.AiccSpLiveTestSpeakSeconds.Value,
                    endAtTime = Tunables.AiccSpLiveTestEndAtTime.Value,
                    graceSeconds = Tunables.AiccSpLiveTestGraceSeconds.Value,
                    shortSeconds = AiccSpLive.MaxSecondsFor(AiccSpLive.ProfileShort),
                    shortMinSeconds = AiccSpLive.MinSecondsFor(AiccSpLive.ProfileShort),
                    longMinSeconds = AiccSpLive.MinSecondsFor(AiccSpLive.ProfileLong),
                    minExchanges = Tunables.AiccSpLiveMinExchanges.Value,
                    minWordsPerTurn = Tunables.AiccSpLiveMinWordsPerTurn.Value,
                    // Owner rule, 10 Dec 2026: no real-audio test of the card itself is required; its profession needs this many different cards with a pass on the current route.
                    audioRequired = Tunables.AiccSpLiveTestRequired.Value,
                    cardsPerProfession = Tunables.AiccSpLiveCardsPerProfession.Value,
                    route = AiccSpLive.RouteSignature(liveVoice.Value),
                }))
            .WithAdminRead("AdminAiccReview");

        // Per profession: every saved real-audio check, passed or failed (card, exact version, route, voice, attempt, time, length, exchanges, result, estimated cost; never the
        // transcript or audio) and whether the two-card rule is met on the live voice route learners get now (only a PASS counts).
        g.MapGet("/speaking/live-coverage", async (IAiccSpLiveTestService live, CancellationToken ct)
                => Results.Ok(await live.CoverageAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        // Learner live-voice evidence (final engineer handoff 10 Dec 2026, S3): the provider route, the provider's own echo of its model and voice, the endpoint host,
        // the fallback legs and the provider-billed seconds the server recorded for a learner's real Speaking sessions. Read-only; never the transcript or audio.
        g.MapGet("/speaking/live-voice-sessions", async (string? sessionId, int? days, int? limit, LearnerDbContext db, CancellationToken ct)
                => Results.Ok(await AiccSpVoiceTelemetry.LoadAsync(db, sessionId, DateTimeOffset.UtcNow.AddDays(-Math.Clamp(days ?? 14, 1, 120)), limit ?? 20, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/speaking/live-tests/{testId}/finish", async (string testId, LiveFinishRequest body, HttpContext http, IAiccSpLiveTestService live, CancellationToken ct)
                => Results.Ok(await live.FinishAsync(testId, body.Passed, body.Checklist, body.DurationSeconds, body.Notes, AiccActor.FromPrincipal(http.User), ct, body.Transcript,
                    body.EndReason, body.FirstReplyMs)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/speaking/live-tests/{testId}/abandon", async (string testId, HttpContext http, IAiccSpLiveTestService live, CancellationToken ct)
                => Results.Ok(await live.AbandonAsync(testId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        // Voice assignment and the opening-line preview of a version
        g.MapGet("/speaking/versions/{versionId}/voice-check", async (string versionId, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.CheckScenarioAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/speaking/versions/{versionId}/assign-voice", async (string versionId, AssignVoiceRequest body, HttpContext http, IAiccSpScenarioService scenarios, CancellationToken ct)
                => Results.Ok(await scenarios.AssignVoiceAsync(versionId, body.PresetId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/speaking/versions/{versionId}/opening-preview", async (string versionId, HttpContext http, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(Audio(await voices.OpeningPreviewAsync(versionId, AiccActor.FromPrincipal(http.User), ct))))
            .WithAdminWrite("AdminAiccEdit");

        // Speaking Library release (owner handoff, 19 Dec 2026): one reconciled list of every Speaking scenario by stable asset id and exact current
        // version, an exact preview before a person confirms, one confirmed release of eligible cards to the candidate practice Library only
        // (never a mock set), and the per-card audit trail. Read/preview never write; release needs a Super Admin and never overrides a blocker.
        g.MapGet("/speaking/library/inventory", async (bool? includeExcluded, IAiccSpLibraryService library, CancellationToken ct)
                => Results.Ok(await library.InventoryAsync(includeExcluded ?? false, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/speaking/library/preview", async (LibrarySelectionRequest body, IAiccSpLibraryService library, CancellationToken ct)
                => Results.Ok(await library.PreviewAsync(body?.Items ?? [], ct)))
            .WithAdminWrite("AdminAiccReview");

        g.MapPost("/speaking/library/publish", async (LibraryPublishRequest body, HttpContext http, IAiccSpLibraryService library, CancellationToken ct)
                => Results.Ok(await library.PublishAsync(body?.Items ?? [], body?.Confirmed ?? false, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapGet("/speaking/library/versions/{versionId}/history", async (string versionId, IAiccSpLibraryService library, CancellationToken ct)
                => Results.Ok(new { items = await library.HistoryAsync(versionId, ct) }))
            .WithAdminRead("AdminAiccReview");

        // Publication: the platform card, then the Command Centre's own publish endpoint with the chosen targets
        g.MapGet("/speaking/versions/{versionId}/publish-plan", async (string versionId, IAiccSpPublishService publish, CancellationToken ct)
                => Results.Ok(await publish.PlanAsync(versionId, ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/speaking/versions/{versionId}/prepare-card", async (string versionId, HttpContext http, IAiccSpPublishService publish, CancellationToken ct)
                => Results.Ok(await publish.PrepareCardAsync(versionId, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        // AT-S8 evidence: a static check of the learner and live-session types. Writes nothing, calls no provider, never runs in CI.
        g.MapPost("/speaking/exposure-check", () => Results.Ok(AiccSpExposureCheck.Run()))
            .WithAdminWrite("AdminAiccReview");

        // Voice Studio
        g.MapGet("/voice/live-voices", () => Results.Ok(new
            {
                voices = AiccSpVoiceMapper.LiveVoices(),
                olderFromAge = Tunables.SpeakingLeftPatientOlderFromAge.Value,
                note = "These are the live runtime's own OpenAI and Gemini patient voices, read from the same settings the live runtime uses. Voice Studio never changes them.",
            }))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/voice/map", (string gender, int ageFrom, int ageTo, IAiccSpVoiceService voices)
                => Results.Ok(voices.Map((gender ?? "").Trim().ToLowerInvariant(), ageFrom, ageTo)))
            .WithAdminRead("AdminAiccReview");

        g.MapGet("/voice/library", async (IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.LibraryAsync(ct)))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/voice/validate", async (VoiceIdRequest body, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.ValidateVoiceAsync(body.VoiceId, ct)))
            .WithAdminWrite("AdminAiccReview");

        g.MapPost("/voice/preview", async (PreviewRequest body, HttpContext http, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(Audio(await voices.PreviewAsync(body.VoiceId, body.Text, AiccActor.FromPrincipal(http.User), ct))))
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/voice/presets", async (IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(new { items = await voices.ListAsync(AiccSp.DocVoicePreset, ct), warnDays = Tunables.AiccSpLicenceWarnDays.Value }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/voice/presets", async (AiccSpPresetInput body, HttpContext http, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.CreatePresetAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPut("/voice/presets/{presetId}", async (string presetId, AiccSpPresetInput body, HttpContext http, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.UpdatePresetAsync(presetId, body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapPost("/voice/presets/{presetId}/retire", async (string presetId, ReasonRequest body, HttpContext http, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.RetirePresetAsync(presetId, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminAiccEdit");

        g.MapGet("/voice/licences", async (IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(new { items = await voices.ListAsync(AiccSp.DocLicensedVoice, ct), warnDays = Tunables.AiccSpLicenceWarnDays.Value }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/voice/licences", async (AiccSpLicenceInput body, HttpContext http, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.AddLicenceAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/voice/licences/{id}/status", async (string id, StatusRequest body, HttpContext http, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.SetRecordStatusAsync(AiccSp.DocLicensedVoice, id, body.Status, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapGet("/voice/consents", async (IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(new { items = await voices.ListAsync(AiccSp.DocConsentRecord, ct), warnDays = Tunables.AiccSpLicenceWarnDays.Value }))
            .WithAdminRead("AdminAiccReview");

        g.MapPost("/voice/consents", async (AiccSpConsentInput body, HttpContext http, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.AddConsentAsync(body, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        g.MapPost("/voice/consents/{id}/status", async (string id, StatusRequest body, HttpContext http, IAiccSpVoiceService voices, CancellationToken ct)
                => Results.Ok(await voices.SetRecordStatusAsync(AiccSp.DocConsentRecord, id, body.Status, body.Reason, AiccActor.FromPrincipal(http.User), ct)))
            .WithAdminWrite("AdminSystemAdmin");

        return g;
    }
}
