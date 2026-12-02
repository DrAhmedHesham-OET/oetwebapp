using System.Text.Json;
using OetLearner.Api.Services.Placement.Engine;

namespace OetLearner.Api.Services.Placement;

/// <summary>
/// Facade over the native placement engine (the General English Placement
/// Assessment, merged into this API on 2026-10-20). The learner and admin
/// endpoints call it exactly as they once called the HTTP client of the separate
/// engine: it verifies session ownership against the OET learner id, delegates to
/// <see cref="PlacementAssessmentService"/> / <see cref="PlacementProductiveService"/>,
/// maps engine failures to the API errors the learner app understands, and returns
/// the JSON bodies the learner app already reads.
/// </summary>
public sealed class PlacementGateway(
    PlacementAssessmentService assessment,
    PlacementProductiveService productive,
    IPlacementRatingService rating,
    PlacementSeedBankProvider banks,
    PlacementAudioCatalog audioCatalog,
    TimeProvider clock,
    ILogger<PlacementGateway> logger)
{
    private static JsonDocument Doc(object value) => JsonSerializer.SerializeToDocument(value, PlacementJson.Options);

    // ── Error mapping ────────────────────────────────────────────────

    /// <summary>Engine messages are written for candidates and carry no internals,
    /// so they are safe to show; unexpected failures are logged and generalised.</summary>
    internal static ApiException Map(PlacementEngineException ex)
    {
        var concurrent = ex.Message.Contains("concurrently", StringComparison.OrdinalIgnoreCase);
        return ex.Kind switch
        {
            "not_found" => ApiException.NotFound("placement_not_found", ex.Message),
            "forbidden" => ApiException.Forbidden("placement_not_your_session", "That placement session belongs to another account."),
            "conflict" when concurrent => ApiException.Conflict(
                "placement_concurrent_update", "Another request updated this attempt at the same time - please try again."),
            "conflict" => ApiException.Conflict(
                "placement_stale_submission", "Your submission arrived after the session moved on - refresh and continue."),
            "limit" => ApiException.Conflict("placement_attempt_limit", ex.Message),
            "invalid" when ex.Message.StartsWith("audio_not_started", StringComparison.Ordinal) => ApiException.Conflict(
                "placement_audio_not_started",
                "Your answers are safe. The start of the audio has not reached our server yet - please press Continue again."),
            "unavailable" when ex.Message.StartsWith("assessment_not_ready", StringComparison.Ordinal) => ApiException.ServiceUnavailable(
                "placement_not_ready", "The placement test is not available right now - please try again shortly."),
            "unavailable" => ApiException.ServiceUnavailable("placement_unavailable", ex.Message),
            _ => ApiException.Validation("placement_request_invalid", ex.Message),
        };
    }

    private async Task<T> RunAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (PlacementEngineException ex)
        {
            throw Map(ex);
        }
    }

    private Task OwnerAsync(string uid, string sessionId, CancellationToken ct) =>
        assessment.AssertOwnerAsync(sessionId, uid, ct);

    // ── Session lifecycle ────────────────────────────────────────────

    public Task<PlacementCreateSessionResult> CreateSessionAsync(
        string candidateUid, PlacementCreateSessionParams parameters, CancellationToken ct) =>
        RunAsync(() => assessment.CreateSessionAsync(candidateUid, parameters, ct));

    public Task<JsonDocument> GetSessionStateAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            var session = await assessment.AssertOwnerAsync(sessionId, uid, ct);
            return Doc(PlacementAssessmentService.StateBody(session, banks.Bank.RulesetVersion));
        });

    /// <summary>The learner's newest unfinished attempt (cross-device resume), wrapped as <c>{session}</c>.</summary>
    public Task<JsonDocument> GetActiveSessionAsync(string uid, CancellationToken ct) =>
        RunAsync(async () => Doc(new { session = await assessment.GetActiveSessionAsync(uid, ct) }));

    public Task<JsonDocument> StartModuleAsync(string uid, string sessionId, string module, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            var unit = await assessment.GetNextUnitAsync(sessionId, module, ct);
            if (unit == null)
            {
                throw ApiException.Validation("placement_unit_unavailable", "Unable to initialize module delivery unit.");
            }
            return Doc(unit);
        });

    private static PlacementSingleResponse ParseOneResponse(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object
            || !el.TryGetProperty("item_id", out var id) || id.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(id.GetString()))
        {
            throw ApiException.Validation("placement_response_invalid", "Each response needs an item_id.");
        }
        string? selected = null;
        if (el.TryGetProperty("selected_option_id", out var sel) && sel.ValueKind == JsonValueKind.String)
        {
            selected = sel.GetString();
        }
        long ms = 0;
        if (el.TryGetProperty("response_ms", out var rms) && rms.ValueKind == JsonValueKind.Number && rms.TryGetInt64(out var parsed))
        {
            ms = Math.Max(parsed, 0);
        }
        var timedOut = el.TryGetProperty("timed_out", out var to) && to.ValueKind == JsonValueKind.True;
        return new PlacementSingleResponse { ItemId = id.GetString()!, SelectedOptionId = selected, ResponseMs = ms, TimedOut = timedOut };
    }

    public Task<JsonDocument> SubmitResponsesAsync(string uid, string sessionId, JsonElement body, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            if (body.ValueKind != JsonValueKind.Object)
            {
                throw ApiException.Validation("placement_response_invalid", "Missing item_id or responses.");
            }
            var replay = 0;
            if (body.TryGetProperty("replay_count", out var rc) && rc.ValueKind == JsonValueKind.Number && rc.TryGetInt32(out var r))
            {
                replay = Math.Max(r, 0);
            }
            var items = new List<PlacementSingleResponse>();
            if (body.TryGetProperty("responses", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray()) items.Add(ParseOneResponse(el));
            }
            else if (body.TryGetProperty("item_id", out _))
            {
                items.Add(ParseOneResponse(body));
            }
            if (items.Count == 0 || items.Count > 12)
            {
                throw ApiException.Validation("placement_response_invalid", "Missing item_id or responses.");
            }
            return Doc(await assessment.SubmitResponsesAsync(sessionId, items, replay, ct));
        });

    /// <summary>Start the server clock on the module's current unit (idempotent).</summary>
    public Task<JsonDocument> StartUnitAsync(string uid, string sessionId, string module, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await assessment.StartUnitAsync(sessionId, module, ct));
        });

    /// <summary>Record one audio start on the current unit, so the replay allowance survives a reload.</summary>
    public Task<JsonDocument> RecordUnitPlayAsync(string uid, string sessionId, string module, string? unitKey, int? playNumber, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await assessment.RecordUnitPlayAsync(sessionId, module, unitKey, playNumber, ct));
        });

    /// <summary>Exclude the current unit from scoring after a media failure and serve a replacement.</summary>
    public Task<JsonDocument> ReportUnitTechnicalAsync(string uid, string sessionId, string module, string reason, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await assessment.ReportTechnicalFailureAsync(sessionId, module, reason, ct));
        });

    // ── Results ──────────────────────────────────────────────────────

    public Task<JsonDocument> GetReceptiveResultAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.ComputeReceptiveProfileAsync(sessionId, ct));
        });

    public Task<JsonDocument> GetResultsStatusAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.GetResultStatusAsync(sessionId, ct));
        });

    /// <summary>The candidate's own "Retry assessment": restarts, at no cost and with no new test, the parts whose automatic
    /// retries ended. The saved responses are reused.</summary>
    public Task<JsonDocument> RetryAssessmentAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            var restarted = await productive.RetryAssessmentAsync(sessionId, ct);
            return Doc(new { restarted });
        });

    public Task<JsonDocument> GetFullResultAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.ComputeFullResultAsync(sessionId, ct));
        });

    /// <summary>The candidate's downloadable Placement Test report (PDF): the same sanitised report the result screen shows. Only a
    /// finished result has one, never progress so far or a result that is still being assessed.</summary>
    public Task<byte[]> GetResultPdfAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            var report = await productive.ComputeFullResultAsync(sessionId, ct);
            if (report.Processing || string.Equals(report.ProfileType, "partial", StringComparison.Ordinal))
            {
                throw ApiException.Validation("placement_report_not_ready", "Your report is available once your results are ready.");
            }
            var candidateJson = PlacementCandidateView.Sanitise(PlacementJson.Serialize(report));
            var candidateReport = JsonSerializer.Deserialize<PlacementResultReport>(candidateJson, PlacementJson.Options) ?? report;
            return PlacementReportPdf.Render(candidateReport);
        });

    /// <summary>The report "so far" for an attempt that is still open (never stored, never finishes the attempt).</summary>
    public Task<JsonDocument> GetProgressResultAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.ComputeProgressReportAsync(sessionId, ct));
        });

    /// <summary>The candidate finishes a complete attempt with the parts they have done.</summary>
    public Task<JsonDocument> FinishAttemptAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            var finished = await productive.FinishAttemptAsync(sessionId, ct);
            return Doc(new { finished });
        });

    /// <summary>Where each of the five ways of taking the test stands for this candidate (the landing page).</summary>
    public Task<JsonDocument> GetOverviewAsync(string uid, CancellationToken ct) =>
        RunAsync(async () => Doc(new { modes = await assessment.GetOverviewAsync(uid, ct) }));

    // ── Speaking ─────────────────────────────────────────────────────

    public Task<JsonDocument> GetSpeakingTasksAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.GetSpeakingTasksAsync(sessionId, ct));
        });

    /// <summary>Store one recording attempt for a Speaking task (at most two per task).</summary>
    public Task<JsonDocument> UploadRecordingAsync(
        string uid, string sessionId, string taskId, byte[] bytes, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.StoreSpeakingRecordingAsync(sessionId, taskId, bytes, ct));
        });

    /// <summary>Readiness-check upload: the recording is measured and thrown away - nothing is stored,
    /// no session or attempt is touched.</summary>
    public JsonDocument ProbeRecording(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > PlacementLimits.MaxRecordingBytes)
        {
            throw ApiException.Validation("placement_recording_invalid", "The test recording is empty or too large.");
        }
        if (PlacementAudioProbe.ExtensionForBytes(bytes) == null)
        {
            throw ApiException.Validation("placement_recording_format", "Unsupported recording format - upload webm, m4a/mp4, or wav.");
        }
        return Doc(new { status = "probed", metrics = PlacementAudioProbe.Probe(bytes) });
    }

    public Task<JsonDocument> SubmitSpeakingAsync(
        string uid, string sessionId, string taskId, string storagePath, int uploadFailures, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.SubmitSpeakingAsync(sessionId, taskId, storagePath, uploadFailures, ct));
        });

    /// <summary>A Speaking response whose recording is not on the server: it is closed as an honest "could not be
    /// assessed" outcome, so the candidate is never stuck on it. A stored recording is refused here (it must be
    /// submitted).</summary>
    public Task<JsonDocument> ReportSpeakingRecordingUnavailableAsync(
        string uid, string sessionId, string taskId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.ReportSpeakingRecordingUnavailableAsync(sessionId, taskId, ct));
        });

    // ── Writing ──────────────────────────────────────────────────────

    public Task<JsonDocument> GetWritingTasksAsync(string uid, string sessionId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.GetWritingTasksAsync(sessionId, ct));
        });

    /// <summary>PostgreSQL jsonb rejects the NUL character, which would make every later save of the
    /// session fail; free text from a candidate never carries it.</summary>
    private static string CleanText(string? text) => (text ?? string.Empty).Replace("\0", string.Empty, StringComparison.Ordinal);

    public Task<JsonDocument> SaveWritingDraftAsync(string uid, string sessionId, string taskId, string text, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            await productive.SaveWritingDraftAsync(sessionId, taskId, CleanText(text), ct);
            return Doc(new { saved = true });
        });

    public Task<JsonDocument> SubmitWritingAsync(
        string uid, string sessionId, string taskId, string text, bool autoSubmitted, int autosaveErrors, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.SubmitWritingAsync(sessionId, taskId, CleanText(text), autoSubmitted, autosaveErrors, ct));
        });

    /// <summary>Start (or re-read) the server clock of one Writing task. Idempotent.</summary>
    public Task<JsonDocument> StartWritingTaskAsync(string uid, string sessionId, string taskId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            await OwnerAsync(uid, sessionId, ct);
            return Doc(await productive.StartWritingTaskAsync(sessionId, taskId, ct));
        });

    // ── Browser telemetry ────────────────────────────────────────────

    /// <summary>Count browser-reported events. With a session id the caller must own that session; without
    /// one (the readiness check runs before a session exists) the events only feed the launch counters.</summary>
    public Task<JsonDocument> RecordTelemetryAsync(
        string uid, string? sessionId, IReadOnlyList<PlacementClientEvent> events, CancellationToken ct) =>
        RunAsync(async () =>
        {
            var session = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim();
            if (session != null)
            {
                await OwnerAsync(uid, session, ct);
            }
            await productive.RecordClientEventsAsync(session, events, ct);
            return Doc(new { ok = true });
        });

    // ── Shipped audio (Listening stimuli, Speaking prompts, sound check) ─

    /// <summary>The produced mp3 for a stimulus or Speaking prompt (<c>LSN-B1-S1.mp3</c>,
    /// <c>SPK-A2B1-RT.mp3</c>, <c>sample_tone.mp3</c>). An unknown asset is a 404: a stand-in
    /// tone would let a candidate "answer" items they never heard.</summary>
    public string GetAudioPath(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        var stem = dot > 0 ? fileName.Substring(0, dot) : fileName;
        var assetId = stem == "sample_tone" ? "CALIBRATION-DEMO-TONE" : stem;
        var path = banks.Bank.Mp3PathFor(assetId);
        if (path == null)
        {
            throw ApiException.NotFound("placement_audio_unavailable", "That audio is not available.");
        }
        return path;
    }

    /// <summary>The audio behind a /audio/{fileName} request: a shipped recording on disk
    /// (<c>LSN-B1-S1.mp3</c>) or a clip a person listened to and approved (<c>LSN-B1-S1~3f2a9c01d4be.wav</c>). A variant
    /// that does not exist, belongs to another recording or is not approved is a 404, never another clip.</summary>
    public async Task<PlacementAudioFile> OpenAudioAsync(string fileName, CancellationToken ct)
    {
        var dot = fileName.LastIndexOf('.');
        var stem = dot > 0 ? fileName.Substring(0, dot) : fileName;
        var tilde = stem.IndexOf('~');
        if (tilde > 0 && tilde < stem.Length - 1)
        {
            var found = await audioCatalog.ReadAsync(stem.Substring(tilde + 1), stem.Substring(0, tilde), true, ct);
            if (found == null)
            {
                throw ApiException.NotFound("placement_audio_unavailable", "That audio is not available.");
            }
            return new PlacementAudioFile(null, found.Value.Bytes, found.Value.ContentType);
        }
        return new PlacementAudioFile(GetAudioPath(fileName), null, "audio/mpeg");
    }

    // ── Staff response viewer (OET admin / expert console) ───────────

    public Task<JsonDocument> GetReviewSessionAsync(string sessionId, string? taskId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            var body = await productive.GetReviewSessionAsync(sessionId, taskId, ct);
            if (body == null)
            {
                throw ApiException.NotFound("placement_session_not_found", "That placement session or task does not exist.");
            }
            return Doc(body);
        });

    public Task<(string ContentType, byte[] Bytes)> GetReviewAudioAsync(string sessionId, string taskId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            var recording = await productive.GetReviewRecordingAsync(sessionId, taskId, ct);
            if (recording == null)
            {
                throw ApiException.NotFound("placement_audio_unavailable", "That recording is not available.");
            }
            return recording.Value;
        });

    private static string? TextOf(JsonElement body, string name) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    /// <summary>Re-rate one task. A caller-supplied <c>rubric_version</c> is ignored: the new rating carries
    /// the rubric it was really scored under.</summary>
    public Task<JsonDocument> RescoreAsync(string sessionId, JsonElement body, PlacementActor actor, CancellationToken ct) =>
        RunAsync(async () => Doc(await productive.RescoreAsync(
            sessionId, TextOf(body, "task_id"), TextOf(body, "reason"), actor, ct)));

    // ── Ops ──────────────────────────────────────────────────────────

    public Task<JsonDocument> GetInventoryAsync(CancellationToken ct) =>
        RunAsync(async () => Doc(await productive.GetInventoryAsync(ct)));

    /// <summary>Ids of the content packs that loaded (the only ones an admin can switch on or off).</summary>
    public IReadOnlyList<string> LoadedPackIds() =>
        banks.Bank.PackReports
            .Where(r => string.Equals(r.Status, "loaded", StringComparison.Ordinal))
            .Select(r => r.PackId)
            .ToList();

    /// <summary>On-demand admin self-check: golden cases through the pure engine rules and
    /// integrity checks of the shipped bank. Writes nothing, calls no AI provider.</summary>
    public JsonDocument RunSelfCheck()
    {
        // A pack stimulus with no shipped recording is playable once a clip a person listened to and approved
        // exists; the self-check must not report it as still waiting for audio on the strength of an approval
        // nobody listened to.
        var approved = audioCatalog.Snapshot()
            .Where(PlacementAudioCatalog.ServesCandidates)
            .Select(v => v.AssetId)
            .ToHashSet(StringComparer.Ordinal);
        return Doc(PlacementEngineSelfCheck.Run(banks.Bank, approved));
    }

    /// <summary>On-demand admin live check of the rating chain (owner order 2026-10-21). The Speaking stage rates one
    /// Speaking-prompt clip a person listened to and approved (a real human-sounding English recording from the audio
    /// studio) so the whole listen-then-rate path is exercised; with no such clip it reports the stage as skipped.
    /// Writes nothing but the usual AI usage rows; never runs on a schedule.</summary>
    public async Task<PlacementRatingLiveCheck> RunRatingLiveCheckAsync(string stage, CancellationToken ct)
    {
        byte[]? clip = null;
        string? mime = null;
        if (stage is "speaking" or "audio" or "opencode-audio" or "opencode-audio-formats" or "compare-listening" or "all")
        {
            var variant = audioCatalog.Snapshot().FirstOrDefault(v =>
                PlacementAudioCatalog.ServesCandidates(v)
                && v.AssetId.StartsWith("SPK-", StringComparison.Ordinal));
            if (variant is not null && await audioCatalog.ReadAsync(variant.VariantId, variant.AssetId, approvedOnly: true, ct) is { } file)
            {
                clip = file.Bytes;
                mime = file.ContentType;
            }
        }
        return await rating.RunLiveCheckAsync(stage, clip, mime, ct);
    }

    /// <summary>Readiness of the native engine: item bank, checksums, and whether an
    /// automated rater is configured for Speaking and Writing.</summary>
    public async Task<JsonDocument> GetReadyZAsync(CancellationToken ct)
    {
        var (ready, checks) = assessment.GetReadiness();
        PlacementRatingAvailability availability;
        try
        {
            availability = await rating.GetAvailabilityAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Placement rating availability could not be read.");
            availability = new PlacementRatingAvailability();
        }
        return Doc(new
        {
            ready,
            checks,
            rating = availability,
            engine = "native",
            timestamp = clock.GetUtcNow().ToString("o"),
        });
    }
}
