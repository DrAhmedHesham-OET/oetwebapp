using System.Net;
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

/// <summary>What the person who listened confirms. The later items (owner briefs, Speaking Factory; PatientAudible 7 Dec 2026) default to false, so a
/// record written before they existed reads as not confirmed and a request that leaves one out cannot pass. A short audio check does not ask for
/// DisclosedOnlyWhenAllowed or NaturalClose (the text card test proves disclosure; the long check proves the close).</summary>
public sealed record AiccSpLiveChecklist(
    bool FollowedPersona, bool DisclosedOnlyWhenAllowed, bool NoCoaching, bool VoiceSuitable,
    bool NoInventedFacts = false, bool NaturalTurnTaking = false, bool NaturalClose = false, bool PatientAudible = false);

public sealed record AiccSpLiveTestOffer(string TestId, string Voice, string Model, string AnswerSdp, int MaxSeconds, string ContentHash, string VoiceSource,
    string Profile = AiccSpLive.ProfileShort, int MinSeconds = 0);

/// <summary>What the server worked out from the provider's own transcription when the check finished (owner brief 7 Dec 2026): genuine two-way
/// exchanges (a tester line the provider transcribed from the microphone, answered aloud by the patient), the lines on each side and how the call ended.</summary>
public sealed record AiccSpLiveEvidence(int Exchanges, int TesterLines, int PatientLines, string EndReason, int MinSeconds, int MinExchanges, int MinWordsPerTurn);

/// <summary>One line of a live test as the provider's own transcription events reported it in the browser (speaker "patient" or "tester").</summary>
public sealed record AiccSpLiveTurn(string Speaker, string Text);

/// <summary>One saved real-audio check (PASS or FAIL) as the coverage view shows it (owner handover, 10 Dec 2026, "evidence per microphone sample"; the QA
/// register of 18 Dec 2026 adds failed checks, the attempt number and the estimated cost): profession, card and exact version, the provider/model route,
/// voice, time, length, exchange count and result. Never the transcript or audio. <paramref name="Counts"/> = it is the card's pass on the current route, one of
/// the cards the two-card rule counts (a failed check never counts). <paramref name="AttemptNumber"/> = the ordinal of this check among the card's finished
/// checks, oldest first. <paramref name="EstimatedCostUsd"/> = an ESTIMATE (minutes x the assumed live-voice rate), never provider billing.</summary>
public sealed record AiccSpMicSample(
    string TestId, string Profession, string AssetId, string CardTitle, string VersionId, int? VersionNumber, string ContentHash, string Route, string Model,
    string Voice, string Profile, DateTimeOffset? FinishedAt, int DurationSeconds, int Exchanges, string EndReason, bool OnCurrentRoute, bool Counts,
    bool Passed, int AttemptNumber, string ProviderSessionId, decimal? EstimatedCostUsd, int? FirstReplyMs, IReadOnlyList<string> Blockers);

public sealed record AiccSpMicProfession(string Profession, int Needed, int Have, bool Satisfied, IReadOnlyList<AiccSpMicSample> Samples);

/// <summary><paramref name="CostRatePerMinuteUsd"/> is the assumed live-voice rate the cost estimates use (setting ai.rate.live_voice_openai_per_minute_usd).</summary>
public sealed record AiccSpMicCoverage(string Route, bool Required, int Needed, IReadOnlyList<AiccSpMicProfession> Professions,
    double CostRatePerMinuteUsd = 0, string EvidenceNote = "");

/// <summary>Transcript (optional): the lines the browser captured from the provider's events during the call; null on records written before it existed.
/// EstimatedCostUsd (optional): the call's length x the assumed live-voice rate when it finished (an estimate, not provider billing). FirstReplyMs (optional):
/// the browser's own measure of the wait between the tester's last transcribed words and the patient's first. Both are null on earlier records.</summary>
public sealed record AiccSpLiveTestBody(
    string VersionId, string AssetId, string ContentHash, string Tester, string TesterName, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    string Voice, string VoiceSource, string Model, string ProviderSessionId, int DurationSeconds, bool Passed, AiccSpLiveChecklist? Checklist,
    string? Notes, bool? AdminSaysPass, List<string> Blockers, List<AiccSpLiveTurn>? Transcript = null,
    string? Profile = null, string? RouteSignature = null, string? Profession = null, AiccSpLiveEvidence? Evidence = null,
    decimal? EstimatedCostUsd = null, int? FirstReplyMs = null);

public static class AiccSpLive
{
    public const string DocKind = "live_card_test";

    /// <summary>The short per-card audio check and the long end-to-end check (owner brief 7 Dec 2026). A record without a profile predates them.</summary>
    public const string ProfileShort = "short";
    public const string ProfileLong = "long";

    public static string NormalizeProfile(string? profile) =>
        string.Equals(profile?.Trim(), ProfileLong, StringComparison.OrdinalIgnoreCase) ? ProfileLong : ProfileShort;

    /// <summary>The shortest call of a profile that can pass: the short check reuses aicc.speaking.live_test_min_seconds.</summary>
    public static int MinSecondsFor(string profile) =>
        profile == ProfileLong ? Tunables.AiccSpLiveLongMinSeconds.Value : Tunables.AiccSpLiveTestMinSeconds.Value;

    /// <summary>When the browser ends the call: the short check at its own length (never below its minimum), the long check as before.</summary>
    public static int MaxSecondsFor(string profile) =>
        profile == ProfileLong ? EffectiveMaxSeconds() : Math.Max(Tunables.AiccSpLiveShortCheckSeconds.Value, Tunables.AiccSpLiveTestMinSeconds.Value);

    /// <summary>The live voice route a learner session would use now: the saved provider order with each provider's model. A passing real-audio check
    /// covers its profession only while this is unchanged, so a model or voice-routing change needs new passes (owner rule, 10 Dec 2026).</summary>
    public static string RouteSignature(LiveVoiceOptions o) => string.Join(">", o.ProviderOrder().Select(p =>
        p == LiveVoiceProviders.OpenAi ? $"{p}:{o.OpenAiModel}" : p == LiveVoiceProviders.Gemini ? $"{p}:{o.GeminiModel}" : p));

    /// <summary>The cards of one profession whose LATEST finished real-audio check on <paramref name="route"/> passed, one record per card. Pure; pass the
    /// failed checks in too, so a later failure takes its card out. A check of another profession, with no recorded route (made before routes were recorded)
    /// or on another route is never counted; the same card passing twice is one card (owner rule, 10 Dec 2026).</summary>
    public static IReadOnlyList<AiccSpLiveTestBody> PassingCards(IEnumerable<AiccSpLiveTestBody?> bodies, string? profession, string route)
        => bodies
            .Where(b => b is not null && !string.IsNullOrWhiteSpace(b.AssetId) && string.Equals(b.RouteSignature, route, StringComparison.Ordinal)
                        && string.Equals(b.Profession ?? "", profession ?? "", StringComparison.OrdinalIgnoreCase))
            .Select(b => b!)
            .GroupBy(b => b.AssetId, StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(b => b.FinishedAt ?? DateTimeOffset.MinValue).First())
            .Where(b => b.Passed)
            .ToList();

    /// <summary>The versions whose LATEST finished check (passed or failed; an abandoned one decides nothing) failed. Pure.</summary>
    public static IReadOnlyList<string> LatestFailed(IEnumerable<(string VersionId, string? Status, DateTimeOffset At)> finished)
        => finished.GroupBy(c => c.VersionId, StringComparer.Ordinal)
            .Where(g => g.OrderByDescending(c => c.At).First().Status == AiccSp.StatusFailed)
            .Select(g => g.Key)
            .ToList();

    /// <summary>The publish-gate verdict of the two-card rule (owner, 10 Dec 2026): null when <paramref name="needed"/> different cards of the profession have
    /// passed a real-audio check on the current route, so an otherwise eligible card needs no audio result of its own; otherwise the refusal text. Pure.</summary>
    public static string? CoverageBlock(IEnumerable<AiccSpLiveTestBody?> bodies, string? profession, string route, int needed)
    {
        var have = PassingCards(bodies, profession, route).Count;
        if (have >= needed) return null;
        var name = string.IsNullOrWhiteSpace(profession) ? "(none)" : profession;
        return $"A Speaking scenario cannot be published until {needed} different cards of the profession '{name}' have each passed a live-route audio check on the current live voice route ({route}); "
               + $"{have} so far (the setting 'Require real-audio evidence per profession' is on). Run 'Test this card live' on {needed - have} more card(s) of this profession. "
               + $"Once {needed} have passed, a live-route audio check is optional for every other card of the profession. This is route evidence recorded from the saved check, never a per-card human microphone test.";
    }

    private static int Words(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>Genuine two-way exchanges in the provider's transcription: a tester line of at least <paramref name="minWords"/> words followed by
    /// a patient line of at least that many. The patient speaking first, or twice in a row, adds nothing.</summary>
    public static (int Exchanges, int TesterLines, int PatientLines) CountExchanges(IReadOnlyList<AiccSpLiveTurn>? turns, int minWords)
    {
        int exchanges = 0, tester = 0, patient = 0;
        var waiting = false;
        foreach (var t in turns ?? [])
        {
            if (Words(t.Text) < minWords) continue;
            if (t.Speaker == "tester") { tester++; waiting = true; }
            else
            {
                patient++;
                if (waiting) { exchanges++; waiting = false; }
            }
        }
        return (exchanges, tester, patient);
    }

    /// <summary>The verdict rules of a finished real-audio check, as a pure function (Speaking self-check rows run it on written-out cases). The
    /// browser's end reason is "tester" (ended by the tester) or "time" (ended at the check's length); anything else did not finish normally.</summary>
    public static (List<string> Blockers, AiccSpLiveEvidence Evidence) Evaluate(
        string profile, int seconds, AiccSpLiveChecklist checklist, IReadOnlyList<AiccSpLiveTurn>? transcript, string? endReason)
    {
        var minSeconds = MinSecondsFor(profile);
        var minExchanges = Tunables.AiccSpLiveMinExchanges.Value;
        var minWords = Tunables.AiccSpLiveMinWordsPerTurn.Value;
        var (exchanges, tester, patient) = CountExchanges(transcript, minWords);
        var end = string.IsNullOrWhiteSpace(endReason) ? "unknown" : endReason.Trim().ToLowerInvariant();
        var blockers = new List<string>();
        var name = profile == ProfileLong ? "long end-to-end check" : "short audio check";
        if (seconds < minSeconds) blockers.Add($"The call lasted {seconds} seconds; a {name} needs at least {minSeconds}.");
        if (tester == 0) blockers.Add("The provider never transcribed the tester's audio input, so the tester's voice did not reach it.");
        if (patient == 0) blockers.Add("The provider never reported a spoken patient reply.");
        if (exchanges < minExchanges)
            blockers.Add($"Only {exchanges} genuine two-way exchange(s) were transcribed (a tester line of at least {minWords} words answered aloud by the patient); at least {minExchanges} are needed.");
        if (end is not ("tester" or "time")) blockers.Add("The call did not finish normally (it was not ended by the tester or at the check's length).");
        if (!checklist.PatientAudible) blockers.Add("The tester did not confirm that the patient's replies were clearly audible.");
        if (!checklist.FollowedPersona) blockers.Add("The patient did not follow the persona on the card.");
        if (!checklist.NoCoaching) blockers.Add("The patient coached the candidate.");
        if (!checklist.VoiceSuitable) blockers.Add("The voice is not suitable for this patient.");
        if (!checklist.NoInventedFacts) blockers.Add("The patient invented a fact that is not in the scenario.");
        if (!checklist.NaturalTurnTaking) blockers.Add("Interruptions and pauses were not handled naturally.");
        if (profile == ProfileLong)
        {
            if (!checklist.DisclosedOnlyWhenAllowed) blockers.Add("The patient disclosed hidden information when its rule did not allow it, or did not disclose it when it should have.");
            if (!checklist.NaturalClose) blockers.Add("The conversation did not close naturally.");
        }
        return (blockers, new AiccSpLiveEvidence(exchanges, tester, patient, end, minSeconds, minExchanges, minWords));
    }

    // Payload sanity bounds for a browser-sent transcript (not owner knobs: a 5-minute call is far below them).
    private const int MaxTurns = 400;
    private const int MaxTurnChars = 4000;
    private const int MaxFirstReplyMs = 300_000;

    /// <summary>What a call of this length would cost at the assumed OpenAI live-voice rate (ai.rate.live_voice_openai_per_minute_usd): an ESTIMATE for the
    /// QA register, never provider billing (this check runs outside the AI usage ledger).</summary>
    public static decimal EstimateCostUsd(int durationSeconds) =>
        Math.Round(Math.Max(0, durationSeconds) / 60m * (decimal)Tunables.AiRateLiveVoiceOpenAiPerMinuteUsd.Value, 4);

    /// <summary>The browser-reported wait for the patient's first words, kept only when it is a believable figure.</summary>
    public static int? CleanFirstReplyMs(int? ms) => (ms is >= 0 and <= MaxFirstReplyMs) ? ms : null;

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
    Task<AiccSpLiveTestOffer> StartAsync(string versionId, string sdp, AiccActor actor, CancellationToken ct, string? profile = null);
    Task<AiccSpDocView> FinishAsync(string testId, bool passed, AiccSpLiveChecklist checklist, int durationSeconds, string? notes, AiccActor actor, CancellationToken ct,
        IReadOnlyList<AiccSpLiveTurn>? transcript = null, string? endReason = null, int? firstReplyMs = null);
    /// <summary>Discards an unfinished real-audio test (status abandoned, audited) so that a fresh one can be started. Never a pass or a fail.</summary>
    Task<AiccSpDocView> AbandonAsync(string testId, AiccActor actor, CancellationToken ct);
    Task<IReadOnlyList<AiccSpDocView>> ListAsync(string versionId, CancellationToken ct);
    /// <summary>Per profession, the cards with a saved real-audio check (passed or failed) and whether the two-card rule is met on the current live voice route (read only).</summary>
    Task<AiccSpMicCoverage> CoverageAsync(CancellationToken ct);
}

public sealed class AiccSpLiveTestService(
    IHttpClientFactory httpFactory, IOptions<LiveVoiceOptions> options, LearnerDbContext db, IAiccSpendGuard spendGuard, IAiccTransaction tx, IAiccAuditService audit,
    ILogger<AiccSpLiveTestService> logger)
    : IAiccSpLiveTestService
{
    public async Task<AiccSpLiveTestOffer> StartAsync(string versionId, string sdp, AiccActor actor, CancellationToken ct, string? profile = null)
    {
        var checkProfile = AiccSpLive.NormalizeProfile(profile);
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");
        if (string.IsNullOrWhiteSpace(sdp)) throw ApiException.Validation("live_voice_sdp_required", "A WebRTC SDP offer is required.");
        if (sdp.Length > 128_000) throw ApiException.Validation("live_voice_sdp_too_large", "The WebRTC SDP offer is too large.");

        var (asset, version, scenario) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        if (!AiccSpCardTestService.TestableStatuses.Contains(version.Status) && !await AiccSpOwnerReviewService.IsMarkedAsync(db, version, ct))
            throw ApiException.Conflict("aicc_sp_test_state", $"Only a reviewed version can be tested; this one is {version.Status}. Run the review, or mark it Owner reviewed once its automatic checks pass.");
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
        // Owner brief 5 Dec 2026 (S-03): once the platform card has been prepared from THIS exact content, test the learner runtime's own instructions
        // built from that card and script; before that, the scenario composer the text test uses.
        var instructions = await LearnerInstructionsAsync(version, ct);
        var promptSource = instructions is null ? "scenario_composer" : "learner_runtime";
        instructions ??= AiccSpPatientPrompt.Build(scenario).Replace("TEXT ROLE-PLAY CONTRACT.", "LIVE VOICE ROLE-PLAY CONTRACT.", StringComparison.Ordinal)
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
        var route = AiccSpLive.RouteSignature(o);
        var test = new AiccSpLiveTestBody(
            version.Id, asset.Id, version.ContentHash, actor.Id, actor.Name, DateTimeOffset.UtcNow, null, voiceName, voiceSource, o.OpenAiModel, providerSessionId,
            0, false, null, null, null, [], null, checkProfile, route, asset.Profession);
        var doc = AiccSpDocs.NewDoc(AiccSpLive.DocKind, version.Id, AiccSp.StatusInProgress, test, actor.Id);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "speaking.live_test_started", "asset_version", version.Id, null,
                new { testId = doc.Id, version.ContentHash, scenario = scenario.Title, voice = voiceName, model = o.OpenAiModel, promptSource, profile = checkProfile, route }, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return new AiccSpLiveTestOffer(doc.Id, voiceName, o.OpenAiModel, answerSdp, AiccSpLive.MaxSecondsFor(checkProfile), version.ContentHash, voiceSource,
            checkProfile, AiccSpLive.MinSecondsFor(checkProfile));
    }

    /// <summary>The learner runtime's instructions (<see cref="LiveVoiceService.BuildInstructions"/>) for the platform card prepared from this exact
    /// version, or null when no card has been prepared yet, it was prepared from other content, or its card or script is missing.</summary>
    private async Task<string?> LearnerInstructionsAsync(AiccAssetVersion version, CancellationToken ct)
    {
        var linkDoc = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Kind == AiccSp.DocCardLink && d.RefId == version.Id, ct);
        if (linkDoc is null) return null;
        var link = AiccSpLinks.Read(linkDoc);
        if (!string.Equals(link.ContentHash, version.ContentHash, StringComparison.Ordinal)) return null;
        var card = await db.RolePlayCards.AsNoTracking().FirstOrDefaultAsync(c => c.Id == link.CardId, ct);
        var script = card is null ? null : await db.InterlocutorScripts.AsNoTracking().FirstOrDefaultAsync(x => x.RolePlayCardId == card.Id, ct);
        if (card is null || script is null) return null;
        // An authored script, exactly as the learner runtime reads it (Generated = false: no projection notice).
        return LiveVoiceService.BuildInstructions(card, script, new LiveVoiceContentReadiness(script, false, false, "aicc_card_link", "not_applicable"));
    }

    /// <summary>Ends the provider session server-side exactly as the learner runtime does (POST {base}/{id}/hangup), so a call the browser left open stops
    /// billing. Best effort: the outcome is logged (status only, never the key or the provider's text) and never fails the request.</summary>
    private async Task HangUpAsync(string testId, string providerSessionId)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(providerSessionId) || !o.IsOpenAiConfigured) return;
        try
        {
            // Not the request's token: the record is already saved, and the hang-up must still go out if the admin closes the page now.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(Tunables.SpeakingLiveHangupTimeoutSeconds.Value));
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{o.OpenAiBaseUrl.TrimEnd('/')}/{Uri.EscapeDataString(providerSessionId)}/hangup");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.OpenAiApiKey);
            using var response = await httpFactory.CreateClient("LiveVoiceProvider").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var ended = response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound;
            logger.Log(ended ? LogLevel.Information : LogLevel.Warning,
                "Real-audio card test hang-up returned HTTP {StatusCode} for test {TestId}.", (int)response.StatusCode, testId);
        }
        catch (Exception ex)
        {
            // Type only: never the message, which can carry the request URI.
            logger.LogWarning("Real-audio card test hang-up failed for test {TestId}: {ErrorType}.", testId, ex.GetType().Name);
        }
    }

    public async Task<AiccSpDocView> FinishAsync(string testId, bool passed, AiccSpLiveChecklist checklist, int durationSeconds, string? notes, AiccActor actor, CancellationToken ct,
        IReadOnlyList<AiccSpLiveTurn>? transcript = null, string? endReason = null, int? firstReplyMs = null)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");
        if ((notes?.Length ?? 0) > 1000) throw ApiException.Validation("aicc_sp_notes_long", "Notes may be at most 1000 characters.");

        var providerSessionId = string.Empty;
        var view = await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == testId && d.Kind == AiccSpLive.DocKind, ct)
                      ?? throw ApiException.NotFound("aicc_sp_test_not_found", "That live test does not exist.");
            if (doc.Status != AiccSp.StatusInProgress) throw ApiException.Conflict("aicc_sp_test_finished", "That live test is already finished.");
            if (doc.CreatedBy != actor.Id) throw ApiException.Forbidden("aicc_forbidden", "Only the person who started a live test can finish it.");

            var body = JsonSerializer.Deserialize<AiccSpLiveTestBody>(doc.BodyJson, JsonSupport.Options)
                       ?? throw ApiException.Conflict("aicc_sp_test_unreadable", "That live test record cannot be read.");
            providerSessionId = body.ProviderSessionId;
            var seconds = Math.Clamp(durationSeconds, 0, AiccSpLive.EffectiveMaxSeconds() + 120);
            // A check started before the short/long profiles existed is judged as a short check (its 90-second-era record is never rewritten).
            var profile = AiccSpLive.NormalizeProfile(body.Profile);
            var cleaned = AiccSpLive.CleanTranscript(transcript);
            var (blockers, evidence) = AiccSpLive.Evaluate(profile, seconds, checklist, cleaned, endReason);

            var result = passed && blockers.Count == 0;
            var finished = body with
            {
                FinishedAt = DateTimeOffset.UtcNow, DurationSeconds = seconds, Passed = result, Checklist = checklist, Notes = notes?.Trim(), AdminSaysPass = passed, Blockers = blockers,
                Transcript = cleaned, Profile = profile, Evidence = evidence,
                EstimatedCostUsd = AiccSpLive.EstimateCostUsd(seconds), FirstReplyMs = AiccSpLive.CleanFirstReplyMs(firstReplyMs),
            };
            doc.BodyJson = JsonSupport.Serialize(finished);
            doc.Status = result ? AiccSp.StatusPassed : AiccSp.StatusFailed;
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "speaking.live_test_finished", "asset_version", body.VersionId, null,
                new { testId = doc.Id, body.ContentHash, passed = result, adminSaysPass = passed, blockers, seconds, transcriptLines = finished.Transcript?.Count ?? 0,
                    profile, evidence.Exchanges, evidence.EndReason, route = body.RouteSignature, estimatedCostUsd = finished.EstimatedCostUsd, finished.FirstReplyMs }, notes, ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
        await HangUpAsync(testId, providerSessionId);
        return view;
    }

    public async Task<AiccSpDocView> AbandonAsync(string testId, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Testing a card needs the Content Editor role.");

        var providerSessionId = string.Empty;
        var view = await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == testId && d.Kind == AiccSpLive.DocKind, ct)
                      ?? throw ApiException.NotFound("aicc_sp_test_not_found", "That live test does not exist.");
            if (doc.Status != AiccSp.StatusInProgress) throw ApiException.Conflict("aicc_sp_test_finished", "That live test is already finished.");
            if (doc.CreatedBy != actor.Id && !actor.IsSuperAdmin)
                throw ApiException.Forbidden("aicc_forbidden", "Only the person who started a live test, or a Super Admin, can discard it.");

            // The same document, kept as evidence: it is marked abandoned (never passed or failed). The browser ends the call; the server hangs up as well.
            var body = JsonSerializer.Deserialize<AiccSpLiveTestBody>(doc.BodyJson, JsonSupport.Options)
                       ?? throw ApiException.Conflict("aicc_sp_test_unreadable", "That live test record cannot be read.");
            providerSessionId = body.ProviderSessionId;
            doc.BodyJson = JsonSupport.Serialize(body with { FinishedAt = DateTimeOffset.UtcNow, Passed = false });
            doc.Status = AiccSp.StatusAbandoned;
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "speaking.live_test_abandoned", "asset_version", body.VersionId, null,
                new { testId = doc.Id, body.ContentHash }, "The unfinished real-audio test was discarded so that a fresh one can be started.", ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
        await HangUpAsync(testId, providerSessionId);
        return view;
    }

    public async Task<IReadOnlyList<AiccSpDocView>> ListAsync(string versionId, CancellationToken ct)
    {
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccSpLive.DocKind && d.RefId == versionId)
            .OrderByDescending(d => d.CreatedAt).Take(50).ToListAsync(ct);
        return rows.Select(AiccSpDocs.View).ToList();
    }

    public async Task<AiccSpMicCoverage> CoverageAsync(CancellationToken ct)
    {
        var route = AiccSpLive.RouteSignature(options.Value);
        var needed = Tunables.AiccSpLiveCardsPerProfession.Value;
        var docs = await db.AiccDocuments.AsNoTracking()
            .Where(d => d.Kind == AiccSpLive.DocKind && (d.Status == AiccSp.StatusPassed || d.Status == AiccSp.StatusFailed))
            .OrderByDescending(d => d.CreatedAt).Take(2000).ToListAsync(ct);
        // Every finished check, passed or failed (an abandoned one is never listed).
        var all = new List<(string TestId, AiccSpLiveTestBody Body)>();
        foreach (var doc in docs)
        {
            try
            {
                var body = JsonSerializer.Deserialize<AiccSpLiveTestBody>(doc.BodyJson, JsonSupport.Options);
                if (body is not null) all.Add((doc.Id, body));
            }
            catch (JsonException)
            {
                // An unreadable record is never shown as evidence and never counts.
            }
        }

        // Attempt number: the ordinal of a check among the finished checks of the same card, oldest first (only the newest 2,000 checks are read).
        var attempts = all.GroupBy(c => c.Body.AssetId, StringComparer.Ordinal)
            .SelectMany(g => g.OrderBy(c => c.Body.FinishedAt ?? c.Body.StartedAt).Select((c, i) => (TestId: c.TestId, Attempt: i + 1)))
            .ToDictionary(x => x.TestId, x => x.Attempt, StringComparer.Ordinal);

        var assetIds = all.Select(c => c.Body.AssetId).Distinct().ToList();
        var versionIds = all.Select(c => c.Body.VersionId).Distinct().ToList();
        var titles = await db.AiccAssets.AsNoTracking().Where(a => assetIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Title, ct);
        var numbers = await db.AiccAssetVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.VersionNumber, ct);

        // Every profession the generation form offers, plus any profession that has a saved check; spelled as the card's own profession.
        var names = Tunables.AiccSpProfessions.Value.Concat(all.Select(c => c.Body.Profession ?? "")).Where(n => !string.IsNullOrWhiteSpace(n))
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        var result = new List<AiccSpMicProfession>();
        foreach (var name in names)
        {
            var mine = all.Where(c => string.Equals(c.Body.Profession ?? "", name, StringComparison.OrdinalIgnoreCase)).ToList();
            var counted = AiccSpLive.PassingCards(mine.Select(c => (AiccSpLiveTestBody?)c.Body), name, route).Select(b => b.ProviderSessionId + "|" + b.AssetId).ToHashSet(StringComparer.Ordinal);
            var samples = mine.OrderByDescending(c => c.Body.FinishedAt ?? DateTimeOffset.MinValue).Select(c =>
            {
                var b = c.Body;
                return new AiccSpMicSample(
                    c.TestId, name, b.AssetId, titles.GetValueOrDefault(b.AssetId, ""), b.VersionId, numbers.TryGetValue(b.VersionId, out var n) ? n : null,
                    b.ContentHash.Length > 12 ? b.ContentHash[..12] : b.ContentHash, b.RouteSignature ?? "(not recorded)", b.Model, b.Voice, b.Profile ?? AiccSpLive.ProfileShort,
                    b.FinishedAt, b.DurationSeconds, b.Evidence?.Exchanges ?? 0, b.Evidence?.EndReason ?? "unknown",
                    string.Equals(b.RouteSignature, route, StringComparison.Ordinal), b.Passed && counted.Contains(b.ProviderSessionId + "|" + b.AssetId),
                    b.Passed, attempts.GetValueOrDefault(c.TestId, 1), b.ProviderSessionId,
                    // A check saved after this register existed keeps the cost frozen when it finished; an older one is priced from its saved length at the current rate.
                    b.EstimatedCostUsd ?? AiccSpLive.EstimateCostUsd(b.DurationSeconds), b.FirstReplyMs, b.Blockers ?? []);
            }).ToList();
            var have = samples.Count(s => s.Counts);
            result.Add(new AiccSpMicProfession(name, needed, have, have >= needed, samples));
        }

        return new AiccSpMicCoverage(route, Tunables.AiccSpLiveTestRequired.Value, needed, result.OrderBy(p => p.Profession, StringComparer.OrdinalIgnoreCase).ToList(),
            Tunables.AiRateLiveVoiceOpenAiPerMinuteUsd.Value,
            "These are saved live-route audio checks (route, voice, length, exchanges and result), not proof of who or what produced the tester's audio input. "
            + "A check driven by synthetic speech is never a human microphone test.");
    }
}
