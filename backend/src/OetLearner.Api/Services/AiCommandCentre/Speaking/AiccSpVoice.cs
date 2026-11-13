using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Endpoints;
using OetLearner.Api.Services.Conversation;
using OetLearner.Api.Services.Conversation.Tts;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

// Voice Studio (spec section 07). Owner decisions: a per-card voice is a PRESET on the live runtime's EXISTING OpenAI and Gemini voices (gender, approximate
// age range, characteristics), Voice Studio never changes the live runtime, and ElevenLabs is used ONLY for voice previews, library management and licence
// and consent records. The mapping below mirrors LiveVoicePatientIdentityResolver and reads the very same tunables, read-only: it never calls the live session.

public sealed record AiccSpLiveVoice(string Cell, string Gender, string AgeBand, string OpenAi, string Gemini);

public sealed record AiccSpVoiceMapping(
    string Gender, int AgeFrom, int AgeTo, string AgeBand, int OlderFromAge, bool RangeStraddles, string OpenAi, string Gemini, string Explanation);

public static class AiccSpVoiceMapper
{
    public const string Male = "male";
    public const string Female = "female";
    public const string Younger = "younger";
    public const string Older = "older";
    public const string DefaultVoice = "(the provider's own default voice)";

    public static bool IsGender(string? value) => value is Male or Female;

    /// <summary>The live runtime reads the FIRST number of the patient's age text and calls the patient older from the configured age: the same rule is applied
    /// to the first age of a preset's range.</summary>
    public static string BandOf(int ageFrom) => ageFrom >= Tunables.SpeakingLeftPatientOlderFromAge.Value ? Older : Younger;

    public static string OpenAi(string gender, string band)
    {
        var voice = (gender, band) switch
        {
            (Female, Younger) => Tunables.SpeakingLiveOpenAiVoiceFemaleYounger.Value,
            (Female, Older) => Tunables.SpeakingLiveOpenAiVoiceFemaleOlder.Value,
            (Male, Younger) => Tunables.SpeakingLiveOpenAiVoiceMaleYounger.Value,
            (Male, Older) => Tunables.SpeakingLiveOpenAiVoiceMaleOlder.Value,
            _ => "",
        };
        return string.IsNullOrWhiteSpace(voice) ? DefaultVoice : voice.Trim();
    }

    public static string Gemini(string gender, string band)
    {
        var voice = (gender, band) switch
        {
            (Female, Younger) => Tunables.SpeakingLiveGeminiVoiceFemaleYounger.Value,
            (Female, Older) => Tunables.SpeakingLiveGeminiVoiceFemaleOlder.Value,
            (Male, Younger) => Tunables.SpeakingLiveGeminiVoiceMaleYounger.Value,
            (Male, Older) => Tunables.SpeakingLiveGeminiVoiceMaleOlder.Value,
            _ => "",
        };
        return string.IsNullOrWhiteSpace(voice) ? DefaultVoice : voice.Trim();
    }

    public static IReadOnlyList<AiccSpLiveVoice> LiveVoices()
        =>
        [
            new("female-younger", Female, Younger, OpenAi(Female, Younger), Gemini(Female, Younger)),
            new("female-older", Female, Older, OpenAi(Female, Older), Gemini(Female, Older)),
            new("male-younger", Male, Younger, OpenAi(Male, Younger), Gemini(Male, Younger)),
            new("male-older", Male, Older, OpenAi(Male, Older), Gemini(Male, Older)),
        ];

    public static AiccSpVoiceMapping Map(string gender, int ageFrom, int ageTo)
    {
        if (!IsGender(gender)) throw ApiException.Validation("aicc_voice_gender_invalid", "The gender must be male or female.");
        if (ageFrom is < 0 or > 120 || ageTo is < 0 or > 120 || ageTo < ageFrom)
            throw ApiException.Validation("aicc_voice_age_invalid", "The age range must be between 0 and 120, with the first age not above the second.");
        var older = Tunables.SpeakingLeftPatientOlderFromAge.Value;
        var band = BandOf(ageFrom);
        var straddles = ageFrom < older && ageTo >= older;
        var explanation = $"The live runtime gives a {gender} patient aged {older} or over its older voice and a younger patient its younger voice. This preset reads as the {band} voice."
                          + (straddles ? $" The range crosses {older}: the live runtime decides from the patient's age on the card, so set an exact age on the card." : "")
                          + " Nothing here changes the live runtime.";
        return new AiccSpVoiceMapping(gender, ageFrom, ageTo, band, older, straddles, OpenAi(gender, band), Gemini(gender, band), explanation);
    }

    /// <summary>What the live runtime itself would work out for this scenario's card: the same pure resolver it uses, fed an in-memory card. Read-only.</summary>
    public static LiveVoicePatientIdentity ResolveLiveIdentity(AiccSpScenario s)
    {
        var card = new RolePlayCard
        {
            Id = string.IsNullOrWhiteSpace(s.ScenarioId) ? "aicc-preview" : s.ScenarioId,
            ScenarioTitle = s.Title,
            InterlocutorRole = s.InterlocutorRole,
            PatientName = string.IsNullOrWhiteSpace(s.CandidatePatientName) ? null : s.CandidatePatientName,
            PatientAge = string.IsNullOrWhiteSpace(s.CandidatePatientAge) ? null : s.CandidatePatientAge,
            Background = s.CandidateBackground,
            Tasks = s.Tasks.Select(t => t.Text).ToArray(),
        };
        return LiveVoicePatientIdentityResolver.Resolve(card);
    }
}

public sealed record AiccSpPresetInput(string Name, string Gender, int AgeFrom, int AgeTo, string[]? Characteristics, double? Speed, string? Notes, string? ElevenLabsVoiceId);

public sealed record AiccSpLicenceInput(
    string VoiceId, string Source, string LicenceClass, string LicenceReference, string? ConsentRecordId, string? ExpiresOn, string? Notes);

public sealed record AiccSpConsentInput(string SubjectName, string? VoiceId, string ConsentReference, string Scope, string ObtainedOn, string? ExpiresOn, string? Notes);

public sealed record AiccSpLibraryVoice(string VoiceId, string Name, string? Category, string? PreviewUrl, IReadOnlyDictionary<string, string>? Labels);

public sealed record AiccSpLibrary(bool Configured, IReadOnlyList<AiccSpLibraryVoice> Voices, string? Message);

public sealed record AiccSpVoiceValidation(
    bool Valid, string VoiceId, string? Name, string? Category, string? PreviewUrl, IReadOnlyDictionary<string, string>? Labels, string? Reason);

public sealed record AiccSpPreviewAudio(byte[] Audio, string MimeType, int DurationMs, string Provider, string? Model);

public sealed record AiccSpPresetPermission(bool Exists, bool Active, bool Permitted, string Reason, string? ElevenLabsVoiceId, string? LicenceId, string? PresetName);

public sealed record AiccSpScenarioVoiceCheck(
    bool HasPreset, string? PresetId, string? PresetName, bool Permitted, string Reason, string? PresetGender, string? PresetAgeBand,
    string LiveGender, string LiveAgeBand, bool Matches, string LiveOpenAi, string LiveGemini, string? ElevenLabsVoiceId, string Explanation);

/// <summary>Whether a voice preset may be used on a published scenario. Database only (no provider call), so the publication gate can use it cheaply.
/// A preset on the live runtime's own voices needs no licence; one that names an ElevenLabs voice needs an approved, current licence record, and a
/// cloned or own-recording voice also needs an approved, current documented consent record.</summary>
public static class AiccSpVoicePermissions
{
    public static readonly string[] ConsentLicenceClasses = ["cloned", "own_recording"];

    /// <summary>A record is in force when it is approved and its expiry date (if any) has not passed.</summary>
    public static bool InForce(AiccDocument d)
    {
        if (d.Status != AiccSp.StatusApproved) return false;
        try
        {
            using var doc = JsonDocument.Parse(d.BodyJson);
            var expires = AiccSpJson.Str(doc.RootElement, "expiresOn");
            if (expires.Length == 0) return true;
            return DateTimeOffset.TryParse(expires, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
                   && date.UtcDateTime.Date >= DateTimeOffset.UtcNow.UtcDateTime.Date;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static async Task<AiccSpPresetPermission> CheckAsync(LearnerDbContext db, string presetId, CancellationToken ct)
    {
        var preset = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == presetId && d.Kind == AiccSp.DocVoicePreset, ct);
        if (preset is null) return new AiccSpPresetPermission(false, false, false, "The voice preset does not exist.", null, null, null);
        string name;
        string? voiceId;
        using (var body = JsonDocument.Parse(preset.BodyJson))
        {
            name = AiccSpJson.Str(body.RootElement, "name");
            var raw = AiccSpJson.Str(body.RootElement, "elevenLabsVoiceId");
            voiceId = raw.Length == 0 ? null : raw;
        }

        if (preset.Status != AiccSp.StatusActive) return new AiccSpPresetPermission(true, false, false, $"The preset '{name}' is retired.", voiceId, null, name);
        if (voiceId is null) return new AiccSpPresetPermission(true, true, true, "The preset uses the live runtime's own voices, which need no licence record.", null, null, name);

        var licences = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == AiccSp.DocLicensedVoice && d.RefId == voiceId).OrderByDescending(d => d.CreatedAt).ToListAsync(ct);
        var inForce = licences.FirstOrDefault(InForce);
        if (inForce is null)
            return new AiccSpPresetPermission(true, true, false,
                licences.Count == 0
                    ? $"The ElevenLabs voice on preset '{name}' has no licence record. A Super Admin must add and approve one before it can be used on a published scenario."
                    : $"The licence record of the ElevenLabs voice on preset '{name}' is {licences[0].Status} or has expired. A Super Admin must approve a current one.",
                voiceId, null, name);

        using (var lic = JsonDocument.Parse(inForce.BodyJson))
        {
            var licenceClass = AiccSpJson.Str(lic.RootElement, "licenceClass");
            if (ConsentLicenceClasses.Contains(licenceClass))
            {
                var consentId = AiccSpJson.Str(lic.RootElement, "consentRecordId");
                var consent = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == consentId && d.Kind == AiccSp.DocConsentRecord, ct);
                if (consent is null || !InForce(consent))
                    return new AiccSpPresetPermission(true, true, false, $"The documented consent for the {licenceClass.Replace('_', ' ')} voice on preset '{name}' is missing, not approved or expired.", voiceId, inForce.Id, name);
            }
        }

        return new AiccSpPresetPermission(true, true, true, "The voice has an approved, current licence record.", voiceId, inForce.Id, name);
    }
}

public interface IAiccSpVoiceService
{
    AiccSpVoiceMapping Map(string gender, int ageFrom, int ageTo);
    Task<AiccSpLibrary> LibraryAsync(CancellationToken ct);
    Task<AiccSpVoiceValidation> ValidateVoiceAsync(string voiceId, CancellationToken ct);
    Task<AiccSpPreviewAudio> PreviewAsync(string voiceId, string text, AiccActor actor, CancellationToken ct);
    Task<AiccSpPreviewAudio> OpeningPreviewAsync(string versionId, AiccActor actor, CancellationToken ct);

    Task<IReadOnlyList<AiccSpDocView>> ListAsync(string kind, CancellationToken ct);
    Task<AiccSpDocView> CreatePresetAsync(AiccSpPresetInput input, AiccActor actor, CancellationToken ct);
    Task<AiccSpDocView> UpdatePresetAsync(string presetId, AiccSpPresetInput input, AiccActor actor, CancellationToken ct);
    Task<AiccSpDocView> RetirePresetAsync(string presetId, string reason, AiccActor actor, CancellationToken ct);
    Task<AiccSpDocView> AddLicenceAsync(AiccSpLicenceInput input, AiccActor actor, CancellationToken ct);
    Task<AiccSpDocView> AddConsentAsync(AiccSpConsentInput input, AiccActor actor, CancellationToken ct);
    Task<AiccSpDocView> SetRecordStatusAsync(string kind, string id, string status, string reason, AiccActor actor, CancellationToken ct);

    Task<AiccSpPresetPermission> CheckPresetPermittedAsync(string presetId, CancellationToken ct);
    Task<AiccSpScenarioVoiceCheck> CheckScenarioAsync(string versionId, CancellationToken ct);
}

public sealed class AiccSpVoiceService(
    LearnerDbContext db,
    IConversationOptionsProvider options,
    IHttpClientFactory httpFactory,
    IConversationTtsProviderSelector ttsSelector,
    IAiccTransaction tx,
    IAiccAuditService audit,
    IAiccLedgerService ledger,
    IAiccSpendGuard spendGuard) : IAiccSpVoiceService
{
    private static readonly Regex VoiceIdPattern = new(@"^[A-Za-z0-9]{10,40}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly string[] LicenceClasses = ["library_stock", "professional_licence", "designed", "cloned", "own_recording"];
    private static readonly string[] ConsentLicenceClasses = AiccSpVoicePermissions.ConsentLicenceClasses;

    public AiccSpVoiceMapping Map(string gender, int ageFrom, int ageTo) => AiccSpVoiceMapper.Map(gender, ageFrom, ageTo);

    // ── ElevenLabs library, validation and preview (previews and records only: never the live runtime) ──

    private async Task<ConversationOptions?> ConfiguredOptionsAsync(CancellationToken ct)
    {
        var o = await options.GetAsync(ct);
        return string.IsNullOrWhiteSpace(o.ElevenLabsApiKey) ? null : o;
    }

    private static string Safe(string? body, string key) => AiccSpText.Clip(AiProviderConnectionTester.RedactSecrets(body, key) ?? "", 300);

    public async Task<AiccSpLibrary> LibraryAsync(CancellationToken ct)
    {
        var o = await ConfiguredOptionsAsync(ct);
        if (o is null) return new AiccSpLibrary(false, [], "ElevenLabs is not configured. Add its key under Admin > Voice design to browse and preview library voices.");
        var client = httpFactory.CreateClient("ConversationElevenLabsClient");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ElevenLabsApiEndpoint.NormalizeBaseUrl(o.ElevenLabsTtsBaseUrl)}/voices");
        request.Headers.Add("xi-api-key", o.ElevenLabsApiKey);
        using var response = await client.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw ApiException.ServiceUnavailable("aicc_voice_library_failed", $"ElevenLabs refused the voice list ({(int)response.StatusCode}): {Safe(text, o.ElevenLabsApiKey)}", retryable: false);
        var voices = VoiceDesignAdminEndpoints.ParseElevenLabsVoices(text)
            .Select(v => new AiccSpLibraryVoice(v.VoiceId, v.Name, v.Category, v.PreviewUrl, v.Labels))
            .OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new AiccSpLibrary(true, voices, null);
    }

    public async Task<AiccSpVoiceValidation> ValidateVoiceAsync(string voiceId, CancellationToken ct)
    {
        var id = (voiceId ?? "").Trim();
        if (!VoiceIdPattern.IsMatch(id))
            return new AiccSpVoiceValidation(false, id, null, null, null, null, "A voice id is 10 to 40 letters and digits, with no spaces or symbols.");
        var o = await ConfiguredOptionsAsync(ct)
                ?? throw ApiException.Conflict("aicc_voice_not_configured", "ElevenLabs is not configured, so a voice id cannot be checked. Add its key under Admin > Voice design.");
        var client = httpFactory.CreateClient("ConversationElevenLabsClient");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ElevenLabsApiEndpoint.NormalizeBaseUrl(o.ElevenLabsTtsBaseUrl)}/voices/{Uri.EscapeDataString(id)}");
        request.Headers.Add("xi-api-key", o.ElevenLabsApiKey);
        using var response = await client.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        var status = (int)response.StatusCode;
        if (status is 400 or 404 or 422)
            return new AiccSpVoiceValidation(false, id, null, null, null, null, "ElevenLabs does not know this voice id in your account.");
        if (!response.IsSuccessStatusCode)
            throw ApiException.ServiceUnavailable("aicc_voice_validate_failed", $"ElevenLabs could not check the voice ({status}): {Safe(text, o.ElevenLabsApiKey)}", retryable: false);

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var returned = AiccSpJson.Str(root, "voice_id");
            if (returned.Length == 0)
                return new AiccSpVoiceValidation(false, id, null, null, null, null, "ElevenLabs answered without a voice, so the id is not accepted.");
            Dictionary<string, string>? labels = null;
            var labelObject = AiccSpJson.Obj(root, "labels");
            if (labelObject.ValueKind == JsonValueKind.Object)
            {
                labels = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var property in labelObject.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String) labels[property.Name] = property.Value.GetString() ?? "";
                }
            }

            var previewUrl = AiccSpJson.Str(root, "preview_url");
            var category = AiccSpJson.Str(root, "category");
            return new AiccSpVoiceValidation(true, returned, AiccSpJson.Str(root, "name"), category.Length == 0 ? null : category, previewUrl.Length == 0 ? null : previewUrl, labels, null);
        }
        catch (JsonException)
        {
            return new AiccSpVoiceValidation(false, id, null, null, null, null, "ElevenLabs answered with something that is not a voice, so the id is not accepted.");
        }
    }

    public async Task<AiccSpPreviewAudio> PreviewAsync(string voiceId, string text, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "A voice preview needs the Content Editor role.");
        var id = (voiceId ?? "").Trim();
        if (!VoiceIdPattern.IsMatch(id)) throw ApiException.Validation("aicc_voice_invalid", "A voice id is 10 to 40 letters and digits.");
        var line = (text ?? "").Trim();
        var max = Tunables.AiccSpVoicePreviewMaxChars.Value;
        if (line.Length == 0) throw ApiException.Validation("aicc_voice_text_required", "Give the line to speak.");
        if (line.Length > max) throw ApiException.Validation("aicc_voice_text_long", $"A preview line may be at most {max} characters (Tunables: Longest voice preview line).");

        // A preview is a paid ElevenLabs call: like every paid call of the Command Centre it needs the paid-generation switch and stays inside the daily dollar limit.
        await spendGuard.EnsureCanSpendAsync(AiccSkills.Speaking, AiccPurposes.Generation, ct);

        var provider = await ttsSelector.TrySelectAsync("elevenlabs", ct)
                       ?? throw ApiException.Conflict("aicc_voice_not_configured", "ElevenLabs is not configured. Add its key under Admin > Voice design.");
        var started = DateTimeOffset.UtcNow;
        try
        {
            var result = await provider.SynthesizeAsync(new ConversationTtsRequest(line, id, "en-GB"), ct);
            await ledger.RecordAsync(new AiccLedgerEntry
            {
                Id = Guid.NewGuid().ToString("N"), AgentId = AiccAgentTypes.SpeakingFactory, Kind = "voice", Provider = "elevenlabs", Model = result.ModelName,
                InputUnits = line.Length, AudioSeconds = result.DurationMs / 1000.0, LatencyMs = (int)Math.Min(int.MaxValue, (DateTimeOffset.UtcNow - started).TotalMilliseconds),
                Status = "ok", EstimatedCostUsd = 0, ActorId = actor.Id, CreatedAt = DateTimeOffset.UtcNow,
            }, ct);
            return new AiccSpPreviewAudio(result.Audio, string.IsNullOrWhiteSpace(result.MimeType) ? "audio/mpeg" : result.MimeType, result.DurationMs, result.ProviderName, result.ModelName);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not ApiException)
        {
            await ledger.RecordAsync(new AiccLedgerEntry
            {
                Id = Guid.NewGuid().ToString("N"), AgentId = AiccAgentTypes.SpeakingFactory, Kind = "voice", Provider = "elevenlabs",
                InputUnits = line.Length, LatencyMs = (int)Math.Min(int.MaxValue, (DateTimeOffset.UtcNow - started).TotalMilliseconds),
                Status = "error", ErrorCode = ex.GetType().Name, EstimatedCostUsd = 0, ActorId = actor.Id, CreatedAt = DateTimeOffset.UtcNow,
            }, CancellationToken.None);
            var detail = ex is ConversationTtsException tts ? AiccSpText.Clip(tts.Message, 300) : "The preview could not be made.";
            throw ApiException.ServiceUnavailable("aicc_voice_preview_failed", detail, retryable: false);
        }
    }

    public async Task<AiccSpPreviewAudio> OpeningPreviewAsync(string versionId, AiccActor actor, CancellationToken ct)
    {
        var (_, _, scenario) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        if (scenario.Persona.OpeningLine.Length == 0) throw ApiException.Conflict("aicc_voice_no_opening", "The scenario has no opening line to speak.");
        if (scenario.VoicePresetId.Length == 0)
            throw ApiException.Conflict("aicc_voice_no_preset", "No voice preset is assigned to this version. Assign one first.");
        var permission = await CheckPresetPermittedAsync(scenario.VoicePresetId, ct);
        if (!permission.Exists) throw ApiException.Conflict("aicc_voice_preset_missing", permission.Reason);
        if (permission.ElevenLabsVoiceId is null)
            throw ApiException.Conflict("aicc_voice_native_only",
                "This preset uses the live runtime's own OpenAI and Gemini voices, which can only be heard in a live session, so there is nothing to preview here. Pick an ElevenLabs library voice on the preset to hear an audible preview.");
        return await PreviewAsync(permission.ElevenLabsVoiceId, scenario.Persona.OpeningLine, actor, ct);
    }

    // ── Presets, licences and consent (documents of kind voice_preset, licensed_voice, consent_record) ──

    public async Task<IReadOnlyList<AiccSpDocView>> ListAsync(string kind, CancellationToken ct)
    {
        if (kind is not (AiccSp.DocVoicePreset or AiccSp.DocLicensedVoice or AiccSp.DocConsentRecord))
            throw ApiException.Validation("aicc_voice_kind_invalid", "The record kind must be a voice preset, a licence or a consent record.");
        var rows = await db.AiccDocuments.AsNoTracking().Where(d => d.Kind == kind).OrderByDescending(d => d.CreatedAt).Take(500).ToListAsync(ct);
        return rows.Select(AiccSpDocs.View).ToList();
    }

    private static string[] CleanCharacteristics(string[]? values)
    {
        var list = (values ?? []).Select(v => (v ?? "").Trim()).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (list.Length > 12 || list.Any(v => v.Length > 40))
            throw ApiException.Validation("aicc_voice_characteristics_invalid", "At most 12 characteristics, each up to 40 characters.");
        return list;
    }

    private async Task<(string? Id, string? Name)> CheckedElevenLabsVoiceAsync(string? voiceId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(voiceId)) return (null, null);
        var check = await ValidateVoiceAsync(voiceId, ct);
        if (!check.Valid) throw ApiException.Validation("aicc_voice_invalid", check.Reason ?? "That voice id is not valid.");
        return (check.VoiceId, check.Name);
    }

    private async Task<object> PresetBodyAsync(AiccSpPresetInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 80)
            throw ApiException.Validation("aicc_voice_name_invalid", "A preset needs a name of 1 to 80 characters.");
        var mapping = AiccSpVoiceMapper.Map((input.Gender ?? "").Trim().ToLowerInvariant(), input.AgeFrom, input.AgeTo);
        var speed = input.Speed ?? 1.0;
        if (speed is < 0.7 or > 1.2) throw ApiException.Validation("aicc_voice_speed_invalid", "Speed must be between 0.7 and 1.2.");
        if ((input.Notes?.Length ?? 0) > 500) throw ApiException.Validation("aicc_voice_notes_long", "Notes may be at most 500 characters.");
        var (voiceId, voiceName) = await CheckedElevenLabsVoiceAsync(input.ElevenLabsVoiceId, ct);
        return new
        {
            name = input.Name.Trim(), gender = mapping.Gender, ageFrom = input.AgeFrom, ageTo = input.AgeTo, ageBand = mapping.AgeBand,
            characteristics = CleanCharacteristics(input.Characteristics), speed, notes = input.Notes?.Trim() ?? "",
            elevenLabsVoiceId = voiceId, elevenLabsVoiceName = voiceName,
        };
    }

    public async Task<AiccSpDocView> CreatePresetAsync(AiccSpPresetInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Creating a voice preset needs the Content Editor role.");
        var body = await PresetBodyAsync(input, ct);
        var doc = AiccSpDocs.NewDoc(AiccSp.DocVoicePreset, null, AiccSp.StatusActive, body, actor.Id);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "voice.preset_created", "voice_preset", doc.Id, null, body, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return AiccSpDocs.View(doc);
    }

    public async Task<AiccSpDocView> UpdatePresetAsync(string presetId, AiccSpPresetInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Editing a voice preset needs the Content Editor role.");
        var body = await PresetBodyAsync(input, ct);
        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == presetId && d.Kind == AiccSp.DocVoicePreset, ct)
                      ?? throw ApiException.NotFound("aicc_voice_preset_not_found", "That voice preset does not exist.");
            if (doc.Status == AiccSp.StatusRetired) throw ApiException.Conflict("aicc_voice_preset_retired", "A retired preset cannot be edited.");
            var before = JsonSerializer.Deserialize<JsonElement>(doc.BodyJson);
            doc.BodyJson = JsonSupport.Serialize(body);
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "voice.preset_updated", "voice_preset", doc.Id, before, body, null, ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
    }

    public async Task<AiccSpDocView> RetirePresetAsync(string presetId, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.CanEdit) throw ApiException.Forbidden("aicc_forbidden", "Retiring a voice preset needs the Content Editor role.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3) throw ApiException.Validation("aicc_reason_required", "A reason is required.");
        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == presetId && d.Kind == AiccSp.DocVoicePreset, ct)
                      ?? throw ApiException.NotFound("aicc_voice_preset_not_found", "That voice preset does not exist.");
            var before = new { status = doc.Status };
            doc.Status = AiccSp.StatusRetired;
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, "voice.preset_retired", "voice_preset", doc.Id, before, new { status = doc.Status }, reason, ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
    }

    private static string? DateText(string? value, string field, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required) throw ApiException.Validation("aicc_voice_date_required", $"{field} is required (a date, for example 2026-12-31).");
            return null;
        }

        if (!DateTimeOffset.TryParse(value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            throw ApiException.Validation("aicc_voice_date_invalid", $"{field} is not a valid date. Use the form 2026-12-31.");
        return parsed.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public async Task<AiccSpDocView> AddLicenceAsync(AiccSpLicenceInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can add a voice licence record.");
        var licenceClass = (input.LicenceClass ?? "").Trim().ToLowerInvariant();
        if (!LicenceClasses.Contains(licenceClass)) throw ApiException.Validation("aicc_voice_licence_class", $"The licence class must be one of: {string.Join(", ", LicenceClasses)}.");
        if (string.IsNullOrWhiteSpace(input.Source) || input.Source.Trim().Length > 200) throw ApiException.Validation("aicc_voice_source_required", "Say where the voice comes from (up to 200 characters).");
        if (string.IsNullOrWhiteSpace(input.LicenceReference) || input.LicenceReference.Trim().Length > 500)
            throw ApiException.Validation("aicc_voice_licence_reference", "Give the licence reference or the terms it rests on (up to 500 characters).");
        if ((input.Notes?.Length ?? 0) > 1000) throw ApiException.Validation("aicc_voice_notes_long", "Notes may be at most 1000 characters.");
        var expires = DateText(input.ExpiresOn, "The expiry date", required: false);

        var check = await ValidateVoiceAsync(input.VoiceId, ct);
        if (!check.Valid) throw ApiException.Validation("aicc_voice_invalid", check.Reason ?? "That voice id is not valid.");

        string? consentId = null;
        if (ConsentLicenceClasses.Contains(licenceClass))
        {
            consentId = (input.ConsentRecordId ?? "").Trim();
            if (consentId.Length == 0) throw ApiException.Validation("aicc_voice_consent_required", $"A {licenceClass.Replace('_', ' ')} voice needs a documented consent record. Add the consent record first.");
            var exists = await db.AiccDocuments.AsNoTracking().AnyAsync(d => d.Id == consentId && d.Kind == AiccSp.DocConsentRecord, ct);
            if (!exists) throw ApiException.NotFound("aicc_voice_consent_not_found", "That consent record does not exist.");
        }

        var duplicate = await db.AiccDocuments.AsNoTracking().AnyAsync(d => d.Kind == AiccSp.DocLicensedVoice && d.RefId == check.VoiceId && d.Status != AiccSp.StatusRevoked, ct);
        if (duplicate) throw ApiException.Conflict("aicc_voice_licence_exists", "This voice already has a licence record that is not revoked. Revoke it first to record a new one.");

        var body = new
        {
            voiceId = check.VoiceId, voiceName = check.Name, source = input.Source.Trim(), licenceClass, licenceReference = input.LicenceReference.Trim(),
            consentRecordId = consentId, expiresOn = expires, notes = input.Notes?.Trim() ?? "", category = check.Category,
        };
        var doc = AiccSpDocs.NewDoc(AiccSp.DocLicensedVoice, check.VoiceId, AiccSp.StatusPending, body, actor.Id);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "voice.licence_added", "voice_licence", doc.Id, null, body, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return AiccSpDocs.View(doc);
    }

    public async Task<AiccSpDocView> AddConsentAsync(AiccSpConsentInput input, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can add a consent record.");
        if (string.IsNullOrWhiteSpace(input.SubjectName) || input.SubjectName.Trim().Length > 200) throw ApiException.Validation("aicc_voice_subject_required", "Name the person who gave consent (up to 200 characters).");
        if (string.IsNullOrWhiteSpace(input.ConsentReference) || input.ConsentReference.Trim().Length > 500)
            throw ApiException.Validation("aicc_voice_consent_reference", "Give the reference of the signed consent (document, link or file name, up to 500 characters).");
        if (string.IsNullOrWhiteSpace(input.Scope) || input.Scope.Trim().Length > 500) throw ApiException.Validation("aicc_voice_consent_scope", "Say what the person agreed to (up to 500 characters).");
        var obtained = DateText(input.ObtainedOn, "The date consent was obtained", required: true);
        var expires = DateText(input.ExpiresOn, "The expiry date", required: false);
        var voiceId = string.IsNullOrWhiteSpace(input.VoiceId) ? null : input.VoiceId.Trim();
        if (voiceId is not null && !VoiceIdPattern.IsMatch(voiceId)) throw ApiException.Validation("aicc_voice_invalid", "A voice id is 10 to 40 letters and digits.");

        var body = new
        {
            subjectName = input.SubjectName.Trim(), voiceId, consentReference = input.ConsentReference.Trim(), scope = input.Scope.Trim(),
            obtainedOn = obtained, expiresOn = expires, notes = input.Notes?.Trim() ?? "",
        };
        var doc = AiccSpDocs.NewDoc(AiccSp.DocConsentRecord, voiceId, AiccSp.StatusPending, body, actor.Id);
        await tx.RunAsync(async () =>
        {
            db.AiccDocuments.Add(doc);
            await audit.AppendAsync(actor, "voice.consent_added", "voice_consent", doc.Id, null, body, null, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
        return AiccSpDocs.View(doc);
    }

    public async Task<AiccSpDocView> SetRecordStatusAsync(string kind, string id, string status, string reason, AiccActor actor, CancellationToken ct)
    {
        if (!actor.IsSuperAdmin) throw ApiException.Forbidden("aicc_forbidden", "Only a Super Admin can approve or revoke a licence or consent record.");
        if (kind is not (AiccSp.DocLicensedVoice or AiccSp.DocConsentRecord)) throw ApiException.Validation("aicc_voice_kind_invalid", "That is not a licence or a consent record.");
        if (status is not (AiccSp.StatusApproved or AiccSp.StatusRevoked)) throw ApiException.Validation("aicc_voice_status_invalid", "The status must be approved or revoked.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3) throw ApiException.Validation("aicc_reason_required", "A reason is required.");

        return await tx.RunAsync(async () =>
        {
            var doc = await db.AiccDocuments.FirstOrDefaultAsync(d => d.Id == id && d.Kind == kind, ct)
                      ?? throw ApiException.NotFound("aicc_voice_record_not_found", "That record does not exist.");
            if (doc.Status == AiccSp.StatusRevoked) throw ApiException.Conflict("aicc_voice_record_revoked", "A revoked record cannot be changed. Add a new record instead.");
            if (doc.Status == status) throw ApiException.Conflict("aicc_voice_record_unchanged", $"The record is already {status}.");

            if (status == AiccSp.StatusApproved && kind == AiccSp.DocLicensedVoice)
            {
                using var body = JsonDocument.Parse(doc.BodyJson);
                var licenceClass = AiccSpJson.Str(body.RootElement, "licenceClass");
                if (ConsentLicenceClasses.Contains(licenceClass))
                {
                    var consentId = AiccSpJson.Str(body.RootElement, "consentRecordId");
                    var consent = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == consentId && d.Kind == AiccSp.DocConsentRecord, ct);
                    if (consent is null || !AiccSpVoicePermissions.InForce(consent))
                        throw ApiException.Conflict("aicc_voice_consent_not_in_force", "The linked consent record is not approved, or it has expired. Approve a consent record first.");
                }
            }

            var before = new { status = doc.Status };
            doc.Status = status;
            doc.UpdatedAt = AiccHash.NowMicros();
            await audit.AppendAsync(actor, kind == AiccSp.DocLicensedVoice ? "voice.licence_status_changed" : "voice.consent_status_changed",
                kind == AiccSp.DocLicensedVoice ? "voice_licence" : "voice_consent", doc.Id, before, new { status }, reason, ct);
            await db.SaveChangesAsync(ct);
            return AiccSpDocs.View(doc);
        }, ct);
    }

    // ── Permission checks used by assignment and by the publication gate ──

    public Task<AiccSpPresetPermission> CheckPresetPermittedAsync(string presetId, CancellationToken ct) => AiccSpVoicePermissions.CheckAsync(db, presetId, ct);

    public async Task<AiccSpScenarioVoiceCheck> CheckScenarioAsync(string versionId, CancellationToken ct)
    {
        var (_, _, scenario) = await AiccSpDocs.LoadScenarioAsync(db, versionId, ct);
        var live = AiccSpVoiceMapper.ResolveLiveIdentity(scenario);
        var liveOpenAi = AiccSpVoiceMapper.OpenAi(live.Gender, live.AgeBand);
        var liveGemini = AiccSpVoiceMapper.Gemini(live.Gender, live.AgeBand);
        const string note = "The live patient voice is chosen by the live runtime from the patient's gender and age on the card; nothing here changes the live runtime.";
        if (scenario.VoicePresetId.Length == 0)
            return new AiccSpScenarioVoiceCheck(false, null, null, true, "No voice preset is assigned, so the live runtime chooses by gender and age alone.", null, null,
                live.Gender, live.AgeBand, true, liveOpenAi, liveGemini, null, note);

        var permission = await CheckPresetPermittedAsync(scenario.VoicePresetId, ct);
        string? gender = null;
        string? band = null;
        var preset = await db.AiccDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == scenario.VoicePresetId && d.Kind == AiccSp.DocVoicePreset, ct);
        if (preset is not null)
        {
            using var body = JsonDocument.Parse(preset.BodyJson);
            gender = AiccSpJson.Str(body.RootElement, "gender");
            band = AiccSpJson.Str(body.RootElement, "ageBand");
        }

        var matches = gender is null || (gender == live.Gender && band == live.AgeBand);
        var explanation = matches ? note : $"{note} The preset says {gender}, {band}; the live runtime will resolve this card as {live.Gender}, {live.AgeBand}. Set the patient's age (and a title or role that shows gender) on the candidate card so the two agree.";
        return new AiccSpScenarioVoiceCheck(true, scenario.VoicePresetId, permission.PresetName, permission.Permitted, permission.Reason, gender, band,
            live.Gender, live.AgeBand, matches, liveOpenAi, liveGemini, permission.ElevenLabsVoiceId, explanation);
    }
}
