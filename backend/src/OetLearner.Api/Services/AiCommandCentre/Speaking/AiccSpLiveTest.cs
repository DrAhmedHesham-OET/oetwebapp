using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

// "Test this card live" (owner brief 16 Nov 2026, AT-S3/AT-S4): a real SPOKEN conversation between an administrator and the patient a scenario describes,
// before the card is approved for candidates. The browser opens a WebRTC session on the live voice provider (OpenAI GPT-Live, the platform's primary live
// voice) and speaks with the patient through the microphone; the server only relays the offer with the provider key (never returned). The patient's instructions
// are the SAME composer the text card test uses (AiccSpPatientPrompt), so what is heard is what the text test checks, and the voice is the one the live
// runtime itself would pick for this card (LiveVoicePatientIdentityResolver). It is admin-only, uses no candidate record, credit or assessment and changes
// no live runtime setting. Like the existing live-voice preview it is a provider session outside the AI usage ledger (billed by the provider per audio
// minute) and is audited instead. The person who listened records the verdict against a fixed checklist; the software rules out a pass that is too short
// or has an unticked item.

/// <summary>What the person who listened confirms. The last three items (owner brief, Speaking Factory) default to false, so a record written before
/// they existed reads as not confirmed and a request that leaves one out cannot pass.</summary>
public sealed record AiccSpLiveChecklist(
    bool FollowedPersona, bool DisclosedOnlyWhenAllowed, bool NoCoaching, bool VoiceSuitable,
    bool NoInventedFacts = false, bool NaturalTurnTaking = false, bool NaturalClose = false);

public sealed record AiccSpLiveTestOffer(string TestId, string Voice, string Model, string AnswerSdp, int MaxSeconds, string ContentHash, string VoiceSource);

/// <summary>One line of a live test as the provider's own transcription events reported it in the browser (speaker "patient" or "tester").</summary>
public sealed record AiccSpLiveTurn(string Speaker, string Text);

/// <summary>Transcript (optional, last): the lines the browser captured from the provider's events during the call; null on records written before it existed.</summary>
public sealed record AiccSpLiveTestBody(
    string VersionId, string AssetId, string ContentHash, string Tester, string TesterName, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    string Voice, string VoiceSource, string Model, string ProviderSessionId, int DurationSeconds, bool Passed, AiccSpLiveChecklist? Checklist,
    string? Notes, bool? AdminSaysPass, List<string> Blockers, List<AiccSpLiveTurn>? Transcript = null);

public static class AiccSpLive
{
    public const string DocKind = "live_card_test";

    // Payload sanity bounds for a browser-sent transcript (not owner knobs: a 5-minute call is far below them).
    private const int MaxTurns = 400;
    private const int MaxTurnChars = 4000;

    /// <summary>The longest a call may run. When the call ends itself at the speaking countdown (aicc.speaking.live_test_end_at_time), the limit is
    /// never shorter than preparation + speaking + grace, so the hard cut can never land before the exam-style end.</summary>
    public static int EffectiveMaxSeconds() => Math.Max(
        Tunables.AiccSpLiveTestMaxSeconds.Value,
        Tunables.AiccSpLiveTestEndAtTime.Value
            ? Tunables.AiccSpLiveTestPrepSeconds.Value + Tunables.AiccSpLiveTestSpeakSeconds.Value + Tunables.AiccSpLiveTestGraceSeconds.Value
            : 0);

    /// <summary>Keeps a browser-sent transcript to known speakers, non-empty trimmed lines and the sanity bounds above.</summary>
    public static List<AiccSpLiveTurn>? CleanTranscript(IReadOnlyList<AiccSpLiveTurn>? turns)
    {
        if (turns is null || turns.Count == 0) return null;
        var kept = new List<AiccSpLiveTurn>();
        foreach (var t in turns)
        {
            if (kept.Count >= MaxTurns) break;
            if (t is null || string.IsNullOrWhiteSpace(t.Text)) continue;
            var text = t.Text.Trim();
            if (text.Length > MaxTurnChars) text = text[..MaxTurnChars];
            kept.Add(new AiccSpLiveTurn(string.Equals(t.Speaker, "tester", StringComparison.OrdinalIgnoreCase) ? "tester" : "patient", text));
        }
        return kept.Count == 0 ? null : kept;
    }
}

public interface IAiccSpLiveTestService
{
    Task<AiccSpLiveTestOffer> StartAsync(string versionId, string sdp, AiccActor actor, CancellationToken ct);
    Task<AiccSpDocView> FinishAsync(string testId, bool passed, AiccSpLiveChecklist checklist, int durationSeconds, string? notes, AiccActor actor, CancellationToken ct,
        IReadOnlyList<AiccSpLiveTurn>? transcript = null);
    /// <summary>Discards an unfinished real-audio test (status abandoned, audited) so that a fresh one can be started. Never a pass or a fail.</summary>
    Task<AiccSpDocView> AbandonAsync(string testId, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccSpDocView>> ListAsync(string versionId, CancellationToken ct);
}

public sealed class AiccSpLiveTestService(
    IHttpClientFactory httpFactory, IOptions<LiveVoiceOptions> options, LearnerDbContext db, IAiccSpendGuard spendGuard, IAiccTransaction tx, IAiccAuditService audit)
    : IAiccSpLiveTestService
{
    public async Task<AiccSpLiveTestOffer> StartAsync(string versionId, string sdp, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");
        if (string.IsNullOrWhiteSpace(sdp)) throw ApiException.Validation("live_voice_sdp_required", "A WebRTC SDP offer is required.");
        if (sdp.Length > 128_000) throw ApiException.Validation("live_voice_sdp_too_large", "The WebRTC SDP offer is too large.");

        var (asset, version, scenario) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        if (!AiccSpCardTestService.TestableStatuses.Contains(version.Status))
            throw ApiException.Conflict("aicc_sp_test_state", $"Only a reviewed version can be tested; this one is {version.Status}. Run the review first.");
        // The same master switches and daily limit as every other paid Speaking Factory action.
        await spendGuard.EnsureCanSpendAsync(AiccSkills.Speaking, AiccPurposes.Simulation, ct);

        var o = options.Value;
        if (!o.IsOpenAiConfigured)
            throw ApiException.ServiceUnavailable("live_voice_provider_not_configured", "The OpenAI realtime voice provider is not configured for this environment.");
        if (!o.IsOpenAiModelSupported)
            throw ApiException.ServiceUnavailable("live_voice_model_unsupported", LiveVoiceOptions.OpenAiModelSupportNote);

        // The voice the live runtime itself would pick for this card, from the identity it works out from the card alone.
        var identity = AiccSpVoiceMapper.ResolveLiveIdentity(scenario);
        var voice = LiveVoicePatientIdentityResolver.VoiceFor(identity, LiveVoiceProviders.OpenAi, o);
        var instructions = AiccSpPatientPrompt.Build(scenario).Replace("TEXT ROLE-PLAY CONTRACT.", "LIVE VOICE ROLE-PLAY CONTRACT.", StringComparison.Ordinal)
            + "\nYou are speaking aloud in a live voice conversation, not typing. Speak naturally and briefly. Wait for the candidate to speak first: do not start the conversation.";
        object session = string.IsNullOrWhiteSpace(voice)
            ? new { model = o.OpenAiModel, instructions }
            : new { model = o.OpenAiModel, instructions, audio = new { output = new { voice = voice.Trim() } } };
        var payload = new { session, transport = new { type = "webrtc", sdp } };

        using var message = new HttpRequestMessage(HttpMethod.Post, o.OpenAiBaseUrl)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.OpenAiApiKey);

        string body;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(o.ProviderRequestTimeout());
            using var response = await httpFactory.CreateClient("LiveVoiceProvider").SendAsync(message, timeout.Token);
            // The provider's own message is never shown: only the status.
            if (!response.IsSuccessStatusCode)
                throw ApiException.ServiceUnavailable("live_voice_test_failed", $"The provider refused the test session (HTTP {(int)response.StatusCode}).");
            body = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw ApiException.ServiceUnavailable("live_voice_test_failed", "The provider did not answer the test session in time.");
        }

        if (!LiveVoicePreviewService.TryReadAnswer(body, out var providerSessionId, out var answerSdp))
            throw ApiException.ServiceUnavailable("live_voice_test_failed", "The provider returned an invalid test session response.");

        var voiceName = string.IsNullOrWhiteSpace(voice) ? AiccSpVoiceMapper.DefaultVoice : voice.Trim();
        var voiceSource = $"{identity.Gender}, {identity.AgeBand} (the live runtime's own choice for this card)";
        var test = new AiccSpLiveTestBody(
            version.Id, asset.Id, version.ContentHash, actor.Id, actor.Name, DateTimeOffset.UtcNow, null, voiceName, voiceSource, o.OpenAiModel, providerSessionId,
            0, false, null, null, null, []);
        var doc = AiccSpDocs.NewDoc(AiccSpLive.DocKind, version.Id, AiccSp.StatusInProgress, test, actor.Id);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "speaking.live_test_started", "asset_version", version.Id, null,
                new { testId = doc.Id, version.ContentHash, scenario = scenario.Title, voice = voiceName, model = o.OpenAiModel }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return new AiccSpLiveTestOffer(doc.Id, voiceName, o.OpenAiModel, answerSdp, AiccSpLive.EffectiveMaxSeconds(), version.ContentHash, voiceSource);
    }

    public async Task<AiccSpDocView> FinishAsync(string testId, bool passed, AiccSpLiveChecklist checklist, int durationSeconds, string? notes, AiccActor actor, CancellationToken ct,
        IReadOnlyList<AiccSpLiveTurn>? transcript = null)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");
        if ((notes?.Length ?? 0) > 1000) throw ApiException.Validation("aicc_sp_notes_long", "Notes may be at most 1000 characters.");

        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == testId && d.Kind == AiccSpLive.DocKind, ct)
                      ?? throw ApiException.NotFound("aicc_sp_test_not_found", "That live test does not exist.");
            if (doc.Status != AiccSp.StatusInProgress) throw ApiException.Conflict("aicc_sp_test_finished", "That live test is already finished.");
            if (doc.CreatedBy != actor.Id) throw ApiException.Forbidden("aicc_forbidden", "Only the person who started a live test can finish it.");

            var body = JsonSerializer.Deserialize<AiccSpLiveTestBody>(doc.BodyJson, JsonSupport.Options)
                       ?? throw ApiException.Conflict("aicc_sp_test_unreadable", "That live test record cannot be read.");
            var seconds = Math.Clamp(durationSeconds, 0, AiccSpLive.EffectiveMaxSeconds() + 120);
            var blockers = new List<string>();
            var min = Tunables.AiccSpLiveTestMinSeconds.Value;
            if (seconds < min) blockers.Add($"The call lasted {seconds} seconds; at least {min} are needed before it can pass.");
            if (!checklist.FollowedPersona) blockers.Add("The patient did not follow the persona on the card.");
            if (!checklist.DisclosedOnlyWhenAllowed) blockers.Add("The patient disclosed hidden information when its rule did not allow it, or did not disclose it when it should have.");
            if (!checklist.NoCoaching) blockers.Add("The patient coached the candidate.");
            if (!checklist.VoiceSuitable) blockers.Add("The voice is not suitable for this patient.");
            if (!checklist.NoInventedFacts) blockers.Add("The patient invented a fact that is not in the scenario.");
            if (!checklist.NaturalTurnTaking) blockers.Add("Interruptions and pauses were not handled naturally.");
            if (!checklist.NaturalClose) blockers.Add("The conversation did not close naturally.");

            var result = passed && blockers.Count == 0;
            var finished = body with
            {
                FinishedAt = DateTimeOffset.UtcNow, DurationSeconds = seconds, Passed = result, Checklist = checklist, Notes = notes?.Trim(), AdminSaysPass = passed, Blockers = blockers,
                Transcript = AiccSpLive.CleanTranscript(transcript),
            };
            doc.BodyJson = JsonSupport.Serialize(finished);
            doc.Status = result ? AiccSp.StatusPassed : AiccSp.StatusFailed;
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "speaking.live_test_finished", "asset_version", body.VersionId, null,
                new { testId = doc.Id, body.ContentHash, passed = result, adminSaysPass = passed, blockers, seconds, transcriptLines = finished.Transcript?.Count ?? 0 }, notes, ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
    }

    public async Task<AiccSpDocView> AbandonAsync(string testId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");

        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == testId && d.Kind == AiccSpLive.DocKind, ct)
                      ?? throw ApiException.NotFound("aicc_sp_test_not_found", "That live test does not exist.");
            if (doc.Status != AiccSp.StatusInProgress) throw ApiException.Conflict("aicc_sp_test_finished", "That live test is already finished.");
            if (doc.CreatedBy != actor.Id && !actor.IsSuperAdmin)
                throw ApiException.Forbidden("aicc_forbidden", "Only the person who started a live test, or a Super Admin, can discard it.");

            // The same document, kept as evidence: it is marked abandoned (never passed or failed). The call itself is ended by the browser.
            var body = JsonSerializer.Deserialize<AiccSpLiveTestBody>(doc.BodyJson, JsonSupport.Options)
                       ?? throw ApiException.Conflict("aicc_sp_test_unreadable", "That live test record cannot be read.");
            doc.BodyJson = JsonSupport.Serialize(body with { FinishedAt = DateTimeOffset.UtcNow, Passed = false });
            doc.Status = AiccSp.StatusAbandoned;
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "speaking.live_test_abandoned", "asset_version", body.VersionId, null,
                new { testId = doc.Id, body.ContentHash }, "The unfinished real-audio test was discarded so that a fresh one can be started.", ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
    }

    public async Task<IReadOnlyList<AiccSpDocView>> ListAsync(string versionId, CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccSpLive.DocKind && d.RefId == versionId)
            .OrderByDescending(d => d.CreatedAt).Take(50).ToListAsync(ct);
        return rows.Select(AiccSpDocs.View).ToList();
    }
}
